# 重新编译 roulette-displays.jar —— 机柜三屏原生输出桥
#
# 作用：把 tools/Android/roulette-displays-src 下的 Java 编成 jar，
#       Unity 通过 AndroidJavaClass("local.roulette.cabinet.RouletteDisplays") 调用。
#
# 依赖：
#   - JDK 8（javac/jar）
#   - Android SDK 的 android.jar（只作 -bootclasspath，不进包）
#   - Unity 安装目录里的 classes.jar（提供 com.unity3d.player.UnityPlayer）
#   - Assets/Plugins/Android/cabinet-multiscreen.jar（提供 CabinetMonitor）
#
# 产物：Tools/Android/build/roulette-displays.jar
# 说明：本脚本不写 Assets/。若 shell 沙箱不允许写 Assets，请手动把产物复制到
#       Assets/Plugins/Android/roulette-displays.jar。
#
# 注意：本工程 Java 源码里**不允许出现 lambda 或方法引用**。
#       -bootclasspath 指向 android.jar 后把 JDK 引导类顶掉，LambdaMetafactory 不可见，
#       javac 会报「找不到符号 metafactory」。需要回调时用匿名内部类。

$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$jdk   = 'C:\Program Files\Java\jdk-1.8\bin'
$sdk   = 'C:\Users\user\AppData\Local\Android\Sdk'
$unity = 'D:\Unity Editor\Unity\Editor\Data'

$aj = Get-ChildItem (Join-Path $sdk 'platforms') -Directory |
    Sort-Object { [int]($_.Name -replace '\D', '') } -Descending |
    ForEach-Object { Join-Path $_.FullName 'android.jar' } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
$classes = Get-ChildItem (Join-Path $unity 'PlaybackEngines\AndroidPlayer') -Recurse -Filter 'classes.jar' |
    Where-Object { $_.FullName -match 'il2cpp\\Release' } | Select-Object -First 1 -ExpandProperty FullName
if (-not $classes) {
    $classes = Get-ChildItem (Join-Path $unity 'PlaybackEngines\AndroidPlayer') -Recurse -Filter 'classes.jar' |
        Select-Object -First 1 -ExpandProperty FullName
}
$multi = Join-Path $root 'Assets\Plugins\Android\cabinet-multiscreen.jar'
$src   = Join-Path $PSScriptRoot 'roulette-displays-src'
$build = Join-Path $PSScriptRoot 'build'
$out   = Join-Path $build 'displays-out'

foreach ($p in @($aj, $classes, $multi)) {
    if (-not $p -or -not (Test-Path $p)) { throw "缺少依赖: $p" }
}

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null

$sources = Get-ChildItem -Recurse -Filter *.java $src | ForEach-Object FullName

# -encoding UTF-8：本机默认 GBK，源码含中文注释时不加会失败
# -bootclasspath：Android 作为引导类库，避免 JDK 独有类被静默编译通过
& "$jdk\javac.exe" -encoding UTF-8 -source 8 -target 8 -Xlint:all `
    -bootclasspath $aj -cp "$multi;$classes" -d $out $sources

if ($LASTEXITCODE -ne 0) { throw "javac 失败: $LASTEXITCODE" }

$jar = Join-Path $build 'roulette-displays.jar'
if (Test-Path $jar) { Remove-Item $jar -Force }
& "$jdk\jar.exe" cf $jar -C $out .
if ($LASTEXITCODE -ne 0) { throw "jar 失败: $LASTEXITCODE" }

Write-Host "构建成功: $jar ($((Get-Item $jar).Length) bytes)"
& "$jdk\jar.exe" tf $jar
Write-Host "部署：把该 jar 复制到 Assets/Plugins/Android/roulette-displays.jar（需同时存在同名 .meta）"
