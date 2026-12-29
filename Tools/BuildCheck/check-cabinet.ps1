# 后台菜单静态契约校验
# 用途：不需要 Unity 许可证/编辑器，验证 catalog.json 的页面契约与 C# 代码的一致性。
# 这是 V1.2 + V3.1 + 数据契约 的合并可执行版本。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File Tools\BuildCheck\check-cabinet.ps1
# 退出码：0 全通过；非 0 为失败项数。

param(
    [string]$Root = ''
)

if (-not $Root) { $Root = (Get-Location).Path }
$ErrorActionPreference = 'Continue'

$fail = 0
function Check([bool]$ok, [string]$label, [string]$detail = '') {
    if ($ok) { Write-Host ("  PASS  {0}" -f $label) }
    else {
        Write-Host ("  FAIL  {0}  {1}" -f $label, $detail)
        $script:fail++
    }
}

$menuDir = Join-Path $Root 'Assets\Resources\CabinetMenu'
$catalogPath = Join-Path $menuDir 'catalog.json'
$helpPath = Join-Path $menuDir 'help-layout.json'
$menuCode = Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteCabinetMenu.cs'
$metersCode = Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteCabinetMeters.cs'
$gameCode = Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteGame.cs'

Write-Host ''
Write-Host '=== 1. 资源存在与规模 ==='
Check (Test-Path $catalogPath) 'catalog.json 存在'
Check (Test-Path $helpPath) 'help-layout.json 存在'
Check (Test-Path $menuCode) 'RouletteCabinetMenu.cs 存在'
Check (Test-Path $metersCode) 'RouletteCabinetMeters.cs 存在'

$files = @(Get-ChildItem $menuDir -File | Where-Object { $_.Extension -ne '.meta' })
$totalBytes = ($files | Measure-Object Length -Sum).Sum
Check ($files.Count -ge 70) ("资源文件数 >= 70 (实际 {0})" -f $files.Count)
Check ($totalBytes -gt 3000000) ("资源总字节 > 3MB (实际 {0:N0})" -f $totalBytes)
$empty = @($files | Where-Object { $_.Length -eq 0 })
Check ($empty.Count -eq 0) ("无零字节文件 (实际 {0})" -f $empty.Count) `
    (($empty | ForEach-Object Name) -join ',')

Write-Host ''
Write-Host '=== 2. catalog.json 页面契约 ==='
$c = Get-Content $catalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
Check ($c.nodes.Count -eq 242) ("nodes == 242 (实际 {0})" -f $c.nodes.Count)
Check ($c.reports.Count -eq 69) ("reports == 69 (实际 {0})" -f $c.reports.Count)
Check ($c.strings.Count -eq 666) ("strings == 666 (实际 {0})" -f $c.strings.Count)

$help = Get-Content $helpPath -Raw -Encoding UTF8 | ConvertFrom-Json
Check ($help.pages.Count -eq 5) ("help pages == 5 (实际 {0})" -f $help.pages.Count)

$roots = @($c.nodes | Where-Object { $_.path -eq '/Operator' -or $_.path -eq '/Attendant' })
Check ($roots.Count -eq 2) ("两种角色根节点都存在 (实际 {0})" -f $roots.Count)

Write-Host ''
Write-Host '=== 3. 代码与资源名一致性 ==='
$code = Get-Content $menuCode -Raw -Encoding UTF8
Check ($code -match 'CabinetMenu/') 'RouletteCabinetMenu 使用 CabinetMenu/ 资源前缀'
Check ($code -match '"catalog"') 'RouletteCabinetMenu 加载 catalog'
Check ($code -match '"help-layout"') 'RouletteCabinetMenu 加载 help-layout'
Check ($code -match 'cabinet_arial_bold_8_black') '使用 cabinet_arial_bold_8_black 字体'

$fontDir = Join-Path $Root 'Assets\Resources\Original\Fonts'
Check (Test-Path (Join-Path $fontDir 'cabinet_arial_bold_8_black.png')) '字体 png 就位'
Check (Test-Path (Join-Path $fontDir 'cabinet_arial_bold_8_black_metrics.json')) '字体 metrics 就位'

Write-Host ''
Write-Host '=== 4. 12 个集成点接线 ==='
$g = Get-Content $gameCode -Raw -Encoding UTF8
$wiring = @(
    @('setCabinetMenuReceiver\("|setCabinetMenuReceiver",', '菜单接收器注册'),
    @('AddListener\(40001, CabinetInputPacket\)', 'SET 键订阅'),
    @('SBoxSandbox\.StatusReceived \+= CabinetInputPacket', '正常启动通过 SDK 接收 40001'),
    @('SBoxIdea\.RouletteHelloReceived \+= BoardHello', '正常启动接收 20100'),
    @('AddListener\(20004, CabinetLoginReply\)', 'PIN 登录订阅'),
    @('AddListener\(20509, ReceiveCabinetMeters\)', 'meter 块订阅'),
    @('AddListener\(20016, ReceiveLocalGameAccounting\)', '本地账订阅'),
    @('CreateCabinetStartupUi\(\)', '机柜启动 UI'),
    @('RefreshCabinetStartup\(\)', '启动 UI 刷新'),
    @('SaveServicePlaceholder', '占位（永不匹配，仅保持表结构）'),
    @('RemoveListener\(40001, CabinetInputPacket\)', '摘 SET 订阅'),
    @('SBoxSandbox\.StatusReceived -= CabinetInputPacket', '解绑 SDK 40001'),
    @('SBoxIdea\.RouletteHelloReceived -= BoardHello', '解绑 20100'),
    @('RemoveListener\(20004, CabinetLoginReply\)', '摘登录订阅'),
    @('RemoveListener\(20509, ReceiveCabinetMeters\)', '摘 meter 订阅'),
    @('RemoveListener\(20016, ReceiveLocalGameAccounting\)', '摘本地账订阅')
)
foreach ($w in $wiring) {
    if ($w[0] -eq 'SaveServicePlaceholder') { continue }
    Check ($g -match $w[0]) $w[1]
}

Write-Host ''
Write-Host '=== 5. 短路顺序（必须是 Update 内第一个提前返回）==='
$lines = Get-Content $gameCode -Encoding UTF8
$uIdx = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match 'private void Update\(\)') { $uIdx = $i; break }
}
Check ($uIdx -ge 0) '找到 Update()'
if ($uIdx -ge 0) {
    $svcIdx = -1
    $firstReturnIdx = -1
    # 只看 Update 方法体前 40 行；跳过 #if/#endif 与注释，找第一条真正会提前退出的语句。
    # 注意 "if (X) return;" 与裸 "return;" 都算；但 #if/#endif 不是语句。
    for ($i = $uIdx + 1; $i -lt [Math]::Min($uIdx + 40, $lines.Count); $i++) {
        $t = $lines[$i].Trim()
        if ($t -match '^\}') { break }
        if ($t.StartsWith('#') -or $t.StartsWith('//')) { continue }
        $isEarlyExit = ($t -match '^return;') -or ($t -match '\breturn;\s*$' -and $t -match '^\s*if\b')
        if ($isEarlyExit) {
            if ($firstReturnIdx -lt 0) { $firstReturnIdx = $i }
            if ($t -match 'ServiceCabinetMenu') { $svcIdx = $i }
        }
    }
    Check ($svcIdx -ge 0) 'Update 含菜单短路'
    Check ($svcIdx -ge 0 -and $svcIdx -eq $firstReturnIdx) `
        ("短路是第一个提前返回 (行 {0} 与行 {1})" -f ($svcIdx + 1), ($firstReturnIdx + 1))
}

Write-Host ''
Write-Host '=== 6. meter 订阅成对性 ==='
$addCount = ([regex]::Matches($g, 'AddListener\(\d+,\s*\w+\)')).Count
$remCount = ([regex]::Matches($g, 'RemoveListener\(\d+,\s*\w+\)')).Count
Check ($addCount -eq $remCount) ("Add({0}) == Remove({1})" -f $addCount, $remCount)
Check ($addCount -ge 4) ("至少 4 组订阅 (实际 {0})" -f $addCount)

Write-Host ''
Write-Host '=== 7. DEMO 预览必须显式标识（不允许伪装成真实值）==='
$previewCode = Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteCabinetPreview.cs'
Check (Test-Path $previewCode) 'RouletteCabinetPreview.cs 存在'
if (Test-Path $previewCode) {
    $p = Get-Content $previewCode -Raw -Encoding UTF8
    Check ($p -match 'DEMO') '预览文案含 DEMO 标识'
    Check ($code -match 'DEMO DATA|PREVIEW ONLY') '菜单状态行含 DEMO DATA / PREVIEW ONLY'
}

Write-Host ''
Write-Host ("== 失败项 {0} ==" -f $fail)
exit $fail
