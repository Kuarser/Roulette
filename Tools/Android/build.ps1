# 重新编译 cabinet-bridge.jar（P1 阶段产物）
#
# 依赖：
#   - JDK 8（javac/jar），路径见下
#   - Android SDK 的 android.jar（只用于 -bootclasspath，不参与打包）
#   - Assets/Plugins/Android/SystemHelperPlugins-release.aar（提供 UnityHelper）
#   - Assets/Plugins/Android/cabinet-multiscreen.jar（提供 CabinetMonitor / ScreenRoles）
#
# 产物：Tools/Android/build/cabinet-bridge.jar
# 注意：本脚本不会自动写入 Assets/ —— 若当前会话的 shell 沙箱不允许写 Assets，
#       请手动把产物复制到 Assets/Plugins/Android/cabinet-bridge.jar。

$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$jdk   = 'C:\Program Files\Java\jdk-1.8\bin'
$sdk   = 'C:\Users\user\AppData\Local\Android\Sdk'
$aj    = Join-Path $sdk 'platforms\android-30\android.jar'
$aar   = Join-Path $root 'Assets\Plugins\Android\SystemHelperPlugins-release.aar'
$lib   = Join-Path $root 'Assets\Plugins\Android\cabinet-multiscreen.jar'
$src   = Join-Path $PSScriptRoot 'cabinet-bridge-src'
$build = Join-Path $PSScriptRoot 'build'
$out   = Join-Path $build 'out'
$shJar = Join-Path $build 'systemhelper-classes.jar'

foreach ($p in @($aj, $aar, $lib)) {
    if (-not (Test-Path $p)) { throw "缺少依赖: $p" }
}

# 从 AAR 解出 classes.jar（UnityHelper 在这里）
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($aar)
$entry = $zip.Entries | Where-Object { $_.FullName -eq 'classes.jar' }
[System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $shJar, $true)
$zip.Dispose()

$sources = Get-ChildItem -Recurse -Filter *.java $src | ForEach-Object FullName

# -encoding UTF-8：本机默认 GBK，源码含中文注释时不加会失败
# -bootclasspath：把 Android 作为引导类库，避免 JDK 独有类（如 java.awt）被静默编译通过
& "$jdk\javac.exe" -encoding UTF-8 -source 8 -target 8 -Xlint:all `
    -bootclasspath $aj -cp "$shJar;$lib" -d $out $sources

if ($LASTEXITCODE -ne 0) { throw "javac 失败: $LASTEXITCODE" }

$jar = Join-Path $build 'cabinet-bridge.jar'
& "$jdk\jar.exe" cf $jar -C $out .

Write-Host "构建成功: $jar ($((Get-Item $jar).Length) bytes)"
& "$jdk\jar.exe" tf $jar
