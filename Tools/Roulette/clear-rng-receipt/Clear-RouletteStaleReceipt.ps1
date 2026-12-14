<#
.SYNOPSIS
    清除 PC 存档中"未被消费的 RNG 抽奖 receipt"（未提交的抽奖凭据）。

.DESCRIPTION
    ROULETTE_LIFECYCLE_FAULT: restored ... RNG result receipt: uncommitted draw credit receipt differs
    的根因是：roulette_platform_rng_v1.bin 里带着上一局写出、但从未提交的 receipt，
    而 PlayerPrefs 里的 PcCredit 日志已经与它不匹配（被清空或被改写），
    PcRngStateStore.LoadStrict 仍然把 receipt 交给 PcOutcomeSource，
    SelectPcReceiptProfile -> ValidatePcReceiptCreditBeforeRestore 就会抛异常。

    本脚本只做一件事：把同一份 RNG 种子与词表保留，剥掉 receipt，
    相当于游戏自己 Acknowledge 之后的规范状态（version=2，无 receipt）。

    存档格式来源（Assets/Scripts）：
      PcRngStateStore.SaveEnvelope   : magic(4) version(4) 626*4 words [receipt] sha256(32)
      PcRngDrawReceipt.WriteContext  : schema(4) id(4+bytes) scope(4+bytes) profile(4+bytes) kind(4) contextJson(4+bytes)
      PcRngDrawReceipt.WriteText     : length(4) + UTF8 bytes

.PARAMETER StatePath
    roulette_platform_rng_v1.bin 的完整路径；缺省按 company/product 拼 LocalLow 路径。

.PARAMETER CompanyName
    缺省 Roulette Recovery。

.PARAMETER ProductName
    缺省 Roulette Deluxe SZ PC Recovery。

.PARAMETER BackupDir
    备份目录，缺省为脚本所在目录下的 backup。

.PARAMETER WhatIf
    只报告将做什么，不写盘。
#>
[CmdletBinding()]
param(
    [string]$StatePath,
    [string]$CompanyName = 'Roulette Recovery',
    [string]$ProductName = 'Roulette Deluxe SZ PC Recovery',
    [string]$BackupDir,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'

# 与 OriginalPlatformRngCore.SnapshotWordCount 一致：624 状态字 + seed + index
$SnapshotWordCount = 626
$FileMagic = 0x31474E52   # "RNG1" little-endian
$VersionCanonical = 1     # 单缓冲导出
$VersionPlain = 2         # 无 receipt
$VersionReceipt = 3       # 带 receipt
$DigestLength = 32

function Read-Text([System.IO.BinaryReader]$reader, [int]$maximum) {
    $length = $reader.ReadInt32()
    if ($length -lt 1 -or $length -gt $maximum) {
        throw "RNG text length out of range: $length"
    }
    $bytes = $reader.ReadBytes($length)
    if ($bytes.Length -ne $length) { throw 'RNG text truncated' }
    return [System.Text.Encoding]::UTF8.GetString($bytes)
}

function Write-Text([System.IO.BinaryWriter]$writer, [string]$value) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($value)
    $writer.Write([int]$bytes.Length)
    $writer.Write($bytes)
}

if (-not $StatePath) {
    if (-not $env:USERPROFILE) { throw 'USERPROFILE is missing' }
    $StatePath = Join-Path $env:USERPROFILE "AppData\LocalLow\$CompanyName\$ProductName\roulette_platform_rng_v1.bin"
}
if (-not (Test-Path -LiteralPath $StatePath)) { throw "RNG state not found: $StatePath" }
if (-not $BackupDir) { $BackupDir = Join-Path $PSScriptRoot 'backup' }

$bytes = [System.IO.File]::ReadAllBytes($StatePath)
Write-Host ("state   : {0} ({1} bytes)" -f $StatePath, $bytes.Length)

# 1) 校验 digest，损坏的文件不能悄悄改
$payloadLength = $bytes.Length - $DigestLength
if ($payloadLength -lt 8) { throw 'RNG state is truncated' }
$sha = [System.Security.Cryptography.SHA256]::Create()
try { $digest = $sha.ComputeHash($bytes, 0, $payloadLength) } finally { $sha.Dispose() }
for ($i = 0; $i -lt $DigestLength; ++$i) {
    if ($digest[$i] -ne $bytes[$payloadLength + $i]) { throw 'RNG state checksum failed; refusing to rewrite' }
}

# 2) 解析头与快照
$stream = New-Object System.IO.MemoryStream(, $bytes)
$reader = New-Object System.IO.BinaryReader($stream)
try {
    $magic = $reader.ReadUInt32()
    if ($magic -ne $FileMagic) { throw 'RNG state magic is invalid' }
    $version = $reader.ReadUInt32()
    if ($version -ne $VersionCanonical -and $version -ne $VersionPlain -and $version -ne $VersionReceipt) {
        throw "Unsupported RNG state version: $version"
    }
    $words = New-Object 'uint32[]' $SnapshotWordCount
    for ($i = 0; $i -lt $SnapshotWordCount; ++$i) { $words[$i] = $reader.ReadUInt32() }

    $receipt = $null
    if ($version -eq $VersionReceipt) {
        $present = $reader.ReadUInt32()
        if ($present -gt 1) { throw 'RNG receipt marker is invalid' }
        if ($present -eq 1) {
            $receipt = [ordered]@{
                schema        = $reader.ReadInt32()
                operationId   = Read-Text $reader 32
                scope         = Read-Text $reader 512
                profile       = Read-Text $reader 128
                kind          = $reader.ReadInt32()
                contextJson   = Read-Text $reader (1024 * 1024)
                contextSha256 = Read-Text $reader 64
                rawResult     = $reader.ReadInt32()
                effectiveResult = $reader.ReadInt32()
            }
        }
    }
} finally { $reader.Dispose(); $stream.Dispose() }

Write-Host ("version : {0}" -f $version)
Write-Host ("seed    : {0}  index: {1}" -f $words[0], $words[1])

if ($null -eq $receipt) {
    Write-Host 'receipt : none (already canonical; nothing to clear)'
    return
}

Write-Host 'receipt : present (uncommitted draw)'
Write-Host ("  operationId={0} kind={1} effectiveResult={2} scope={3}" -f `
        $receipt.operationId, $receipt.kind, $receipt.effectiveResult, $receipt.scope)

if ($WhatIf) {
    Write-Host 'WhatIf  : will drop the receipt and rewrite as version 2'
    return
}

# 3) 备份，保留可回溯的原始字节
if (-not (Test-Path -LiteralPath $BackupDir)) {
    New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null
}
$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$backup = Join-Path $BackupDir ("roulette_platform_rng_v1.{0}.{1}.bin" -f $stamp, $receipt.operationId)
Copy-Item -LiteralPath $StatePath -Destination $backup -Force
Write-Host ("backup  : {0}" -f $backup)

# 4) 以 version 2（无 receipt）重新打包，等价于 PcRngStateStore.Save
$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($out)
try {
    $writer.Write([uint32]$FileMagic)
    $writer.Write([uint32]$VersionPlain)
    foreach ($word in $words) { $writer.Write([uint32]$word) }
} finally { $writer.Flush() }
$newPayload = $out.ToArray()
$writer.Dispose()

$sha = [System.Security.Cryptography.SHA256]::Create()
try { $newDigest = $sha.ComputeHash($newPayload) } finally { $sha.Dispose() }
$newBytes = New-Object byte[] ($newPayload.Length + $DigestLength)
[Array]::Copy($newPayload, 0, $newBytes, 0, $newPayload.Length)
[Array]::Copy($newDigest, 0, $newBytes, $newPayload.Length, $DigestLength)

# 先写到 .new 再替换，与游戏自身的写入顺序一致
$pending = "$StatePath.new"
[System.IO.File]::WriteAllBytes($pending, $newBytes)
if (Test-Path -LiteralPath $StatePath) {
    [System.IO.File]::Replace($pending, $StatePath, $null)
} else {
    [System.IO.File]::Move($pending, $StatePath)
}

# 5) 读回比对：必须已经是无 receipt 的 version 2
$verify = [System.IO.File]::ReadAllBytes($StatePath)
$verifyPayload = $verify.Length - $DigestLength
$sha = [System.Security.Cryptography.SHA256]::Create()
try { $verifyDigest = $sha.ComputeHash($verify, 0, $verifyPayload) } finally { $sha.Dispose() }
for ($i = 0; $i -lt $DigestLength; ++$i) {
    if ($verifyDigest[$i] -ne $verify[$verifyPayload + $i]) { throw 'Rewritten RNG state checksum failed' }
}
$verifyVersion = [BitConverter]::ToUInt32($verify, 4)
if ($verifyVersion -ne $VersionPlain) { throw "Rewritten RNG state version is $verifyVersion" }
Write-Host ("cleared : version={0} bytes={1} (receipt removed, seed/words preserved)" -f `
        $verifyVersion, $verify.Length)
