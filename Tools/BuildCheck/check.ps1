# 离线 C# 编译校验
# 用途：本机 Unity 无 batchmode 许可证、dotnet restore 离线失败时，仍能判定「C# 是否编得过」。
# 原理：绕过 NuGet restore，用 SDK 自带 Roslyn 直接编译，引用集取本机 Unity 安装。
# 源文件按 asmdef 目录归属推导（不依赖 Unity 生成的 csproj，新文件也能纳入）。
#
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File Tools\BuildCheck\check.ps1 [-Mode editor|android] [-Only Game]
# 退出码：0 全通过；非 0 为错误总数。
# 模式说明：
#   editor  （默认）用 csproj 的 DefineConstants（UNITY_EDITOR 生效），只校验编辑器分支。
#   android 用 HybridCLR 热更编译 Game.dll 的宏集合（UNITY_ANDROID 且不带 UNITY_EDITOR），
#           校验 #if UNITY_ANDROID && !UNITY_EDITOR 的机柜代码。Unity 日志 2026-12-15 实测宏集合以此为准。

param(
    [string]$Root = '',
    [string]$UnityManaged = 'D:\Unity Editor\Unity\Editor\Data\Managed',
    [string]$UnityBcl = 'D:\Unity Editor\Unity\Editor\Data\MonoBleedingEdge\lib\mono\4.7.1-api',
    [string]$Csc = 'C:\Program Files\dotnet\sdk\11.0.101\Roslyn\bincore\csc.dll',
    [ValidateSet('editor','android')][string]$Mode = 'editor',
    [string]$Only = '',
    [switch]$RequireHardware,
    [switch]$CommandLab
)

if (-not $Root) { $Root = (Get-Location).Path }
$ErrorActionPreference = 'SilentlyContinue'

foreach ($p in $UnityManaged, $UnityBcl, $Csc) {
    if (-not (Test-Path $p)) { Write-Host "缺少依赖: $p"; exit 1 }
}

# --- 引用集：引擎模块 + Mono BCL + 预编译第三方 + Assets 插件 ---
# 排除项说明：
#   Base/Game/CryPrinter/Assembly-CSharp  —— 本次要编译的产物，不能引用旧版本
#   UnityEngine.dll（老单体）              —— 与模块化 UnityEngine.CoreModule 冲突（CS0433）
#   System.Net.Http.Formatting             —— 自带一份 Newtonsoft，导致 JsonConvert 歧义
$ban = @('Base', 'Game', 'CryPrinter', 'Assembly-CSharp', 'Assembly-CSharp-Editor',
         'System.Net.Http.Formatting')
$legacyUnity = Join-Path $UnityManaged 'UnityEngine.dll'
$legacyEditor = Join-Path $UnityManaged 'UnityEditor.dll'
$cand = @()
$cand += (Get-ChildItem $UnityManaged -Recurse -Filter *.dll -Force |
          Where-Object { $_.FullName -ne $legacyUnity -and $_.FullName -ne $legacyEditor } | ForEach-Object FullName)
$cand += (Get-ChildItem $UnityBcl -Filter *.dll -Force | ForEach-Object FullName)
$cand += (Get-ChildItem (Join-Path $Root 'Library\ScriptAssemblies') -Filter *.dll -Force | ForEach-Object FullName)
$cand += (Get-ChildItem (Join-Path $Root 'Assets') -Recurse -Filter *.dll -Force | ForEach-Object FullName)

$seen = New-Object 'System.Collections.Generic.HashSet[string]'
$refs = New-Object 'System.Collections.Generic.List[string]'
$nativeSkipped = 0
foreach ($p in $cand) {
    if (-not $p) { continue }
    $n = [IO.Path]::GetFileNameWithoutExtension($p)
    if ($ban -contains $n) { continue }
    # 原生 DLL 没有托管元数据，引用会报 CS0009
    try { $null = [System.Reflection.AssemblyName]::GetAssemblyName($p) } catch { $nativeSkipped++; continue }
    if ($seen.Add($n)) { $refs.Add($p) }
}

# --- 源码归属：asmdef 目录，排除嵌套 asmdef 的子目录 ---
$S = Join-Path $Root 'Assets\Scripts'
$nestedUnderBase = @(
    (Join-Path $S 'Base\Net\UnityWebSocket'),
    (Join-Path $S 'Base\Printer\CryPrinter'),
    (Join-Path $S 'Base\Printer\SkiaSharp')
)
function Get-SourceFiles([string]$Dir, [string[]]$Exclude) {
    if (-not (Test-Path $Dir)) { return @() }
    Get-ChildItem $Dir -Recurse -Filter *.cs -Force | Where-Object {
        $p = $_.FullName; $skip = $false
        foreach ($e in $Exclude) {
            if ($p.StartsWith($e, [StringComparison]::OrdinalIgnoreCase)) { $skip = $true; break }
        }
        -not $skip
    } | ForEach-Object FullName
}

$sets = @{
    'Base'         = Get-SourceFiles (Join-Path $S 'Base') $nestedUnderBase
    'CryPrinter'   = Get-SourceFiles (Join-Path $S 'Base\Printer\CryPrinter') @()
    'Game'         = Get-SourceFiles (Join-Path $S 'Game') @()
    'Assembly-CSharp' = Get-SourceFiles $S @((Join-Path $S 'Base'), (Join-Path $S 'Game'))
}

# --- Android 宏集合：照抄 2026-12-15 HybridCLR 热更编译 Game.dll 的 /define 列表 ---
# Unity 编辑器编译 Game.csproj 时同样包含 UNITY_ANDROID 和 UNITY_EDITOR（编辑器目标），
# 因此 #if UNITY_ANDROID && !UNITY_EDITOR 分支在 editor 模式被跳过；
# 而 HybridCLR 的 Player 热更编译只有 UNITY_ANDROID，没有 UNITY_EDITOR。新增文件或条件编译改动后两种模式都要跑。
$androidDefs = 'UNITY_2020_3_17;UNITY_2020_3;UNITY_2020;UNITY_5_3_OR_NEWER;UNITY_5_4_OR_NEWER;UNITY_5_5_OR_NEWER;UNITY_5_6_OR_NEWER;UNITY_2017_1_OR_NEWER;UNITY_2017_2_OR_NEWER;UNITY_2017_3_OR_NEWER;UNITY_2017_4_OR_NEWER;UNITY_2018_1_OR_NEWER;UNITY_2018_2_OR_NEWER;UNITY_2018_3_OR_NEWER;UNITY_2018_4_OR_NEWER;UNITY_2019_1_OR_NEWER;UNITY_2019_2_OR_NEWER;UNITY_2019_3_OR_NEWER;UNITY_2019_4_OR_NEWER;UNITY_2020_1_OR_NEWER;UNITY_2020_2_OR_NEWER;UNITY_2020_3_OR_NEWER;UNITY_INCLUDE_TESTS;USE_SEARCH_ENGINE_API;SCENE_TEMPLATE_MODULE;ENABLE_AR;ENABLE_AUDIO;ENABLE_CACHING;ENABLE_CLOTH;ENABLE_EVENT_QUEUE;ENABLE_MICROPHONE;ENABLE_MULTIPLE_DISPLAYS;ENABLE_PHYSICS;ENABLE_TEXTURE_STREAMING;ENABLE_UNET;ENABLE_LZMA;ENABLE_UNITYEVENTS;ENABLE_VR;ENABLE_WEBCAM;ENABLE_UNITYWEBREQUEST;ENABLE_WWW;ENABLE_CLOUD_SERVICES;ENABLE_CLOUD_SERVICES_COLLAB;ENABLE_CLOUD_SERVICES_COLLAB_SOFTLOCKS;ENABLE_CLOUD_SERVICES_ADS;ENABLE_CLOUD_SERVICES_USE_WEBREQUEST;ENABLE_CLOUD_SERVICES_CRASH_REPORTING;ENABLE_CLOUD_SERVICES_NATIVE_CRASH_REPORTING;ENABLE_CLOUD_SERVICES_PURCHASING;ENABLE_CLOUD_SERVICES_ANALYTICS;ENABLE_CLOUD_SERVICES_UNET;ENABLE_CLOUD_SERVICES_BUILD;ENABLE_CLOUD_LICENSE;ENABLE_EDITOR_HUB_LICENSE;ENABLE_WEBSOCKET_CLIENT;ENABLE_DIRECTOR_AUDIO;ENABLE_DIRECTOR_TEXTURE;ENABLE_MANAGED_JOBS;ENABLE_MANAGED_TRANSFORM_JOBS;ENABLE_MANAGED_ANIMATION_JOBS;ENABLE_MANAGED_AUDIO_JOBS;ENABLE_RUNTIME_PERMISSIONS;ENABLE_ENGINE_CODE_STRIPPING;ENABLE_ONSCREEN_KEYBOARD;INCLUDE_DYNAMIC_GI;ENABLE_MONO_BDWGC;ENABLE_SCRIPTING_GC_WBARRIERS;PLATFORM_SUPPORTS_MONO;ENABLE_VIDEO;PLATFORM_ANDROID;UNITY_ANDROID;UNITY_ANDROID_API;ENABLE_EGL;ENABLE_NETWORK;ENABLE_RUNTIME_GI;ENABLE_CRUNCH_TEXTURE_COMPRESSION;UNITY_CAN_SHOW_SPLASH_SCREEN;UNITY_HAS_GOOGLEVR;UNITY_HAS_TANGO;ENABLE_SPATIALTRACKING;ENABLE_IL2CPP;PLATFORM_EXTENDS_VULKAN_DEVICE;PLATFORM_HAS_MULTIPLE_SWAPCHAINS;UNITY_ANDROID_SUPPORTS_SHADOWFILES;ENABLE_UNITYADS_RUNTIME;UNITY_UNITYADS_API;ENABLE_MONO;NET_4_6;ENABLE_PROFILER;DEBUG;TRACE;UNITY_ASSERTIONS;ENABLE_UNITY_COLLECTIONS_CHECKS;ENABLE_BURST_AOT;UNITY_TEAM_LICENSE;ENABLE_CUSTOM_RENDER_TEXTURE;ENABLE_DIRECTOR;ENABLE_LOCALIZATION;ENABLE_SPRITES;ENABLE_TERRAIN;ENABLE_TILEMAP;ENABLE_TIMELINE;ENABLE_LEGACY_INPUT_MANAGER;ScoreUp;CSHARP_7_OR_LATER;CSHARP_7_3_OR_NEWER'

# --- 编译宏沿用 csproj 的 DefineConstants ---
$defs = @{}
foreach ($proj in 'Base.csproj', 'CryPrinter.csproj', 'Game.csproj', 'Assembly-CSharp.csproj') {
    $path = Join-Path $Root $proj
    if (-not (Test-Path $path)) { continue }
    [xml]$x = Get-Content $path -Encoding UTF8
    foreach ($pg in $x.Project.PropertyGroup) {
        if ($pg -and $pg.DefineConstants) { $defs[$proj.Replace('.csproj', '')] = $pg.DefineConstants; break }
    }
}

$outDir = Join-Path $Root ('.tmp\build-check-' + $Mode)
New-Item -ItemType Directory -Force $outDir | Out-Null

function Build-One([string]$Name, [string[]]$Extra) {
    $fs = $sets[$Name]
    if (-not $fs -or $fs.Count -eq 0) { Write-Host "[$Name] 无源文件，跳过"; return 0 }
    if ($Only -and $Only -ne $Name) { return 0 }
    $def = if ($Mode -eq 'android') { $androidDefs } else { $defs[$Name] }
    if ($RequireHardware) { $def += ';SBOX_REQUIRE_HARDWARE' }
    if ($CommandLab) { $def += ';SBOX_COMMAND_LAB' }
    $outDll = Join-Path $outDir "$Name.dll"
    $rsp = Join-Path $outDir "$Name.rsp"
    Remove-Item $outDll -ErrorAction SilentlyContinue

    $r = @(); if ($Extra) { $r = $Extra }; $r = $r + $refs.ToArray()
    $L = @('-nologo', '-target:library', '-nostdlib+', '-langversion:8.0',
           '-nowarn:0169,0649,0414,0067,0108,0114,0162,0219,1591')
    $L += ('-out:"' + $outDll + '"')
    if ($def) { $L += ('-define:' + $def) }
    foreach ($x2 in $r) { $L += ('-r:"' + $x2 + '"') }
    foreach ($f in ($fs | Select-Object -Unique)) { $L += ('"' + $f + '"') }
    [IO.File]::WriteAllLines($rsp, $L, (New-Object System.Text.UTF8Encoding($false)))

    $o = & dotnet $Csc "@$rsp" 2>&1 | Out-String
    $e = @($o -split "`r?`n" | Where-Object { $_ -match 'error CS' })
    $sz = if (Test-Path $outDll) { (Get-Item $outDll).Length } else { 0 }

    Write-Host ("[{0}:{1}] 源{2} 错误{3} 产物{4:N0}B" -f $Name, $Mode, $fs.Count, $e.Count, $sz)
    if ($e.Count -gt 0) { $e | Select-Object -First 25 | ForEach-Object { Write-Host ("   " + $_) } }
    # 有错误却无错误行（命令行/引用级失败）也要暴露
    if ($e.Count -eq 0 -and $sz -eq 0) {
        Write-Host "   !! 无错误行但无产物，csc 输出："
        ($o -split "`r?`n") | Select-Object -First 8 | ForEach-Object { Write-Host ("   " + $_) }
        return 1
    }
    return $e.Count
}

Write-Host ("模式={0} 引用 {1} 个（跳过原生 DLL {2} 个）" -f $Mode, $refs.Count, $nativeSkipped)
$total = 0
$total += Build-One 'Base' @()
$total += Build-One 'CryPrinter' @((Join-Path $outDir 'Base.dll'))
$total += Build-One 'Game' @((Join-Path $outDir 'Base.dll'), (Join-Path $outDir 'CryPrinter.dll'))
$total += Build-One 'Assembly-CSharp' @((Join-Path $outDir 'Base.dll'), (Join-Path $outDir 'Game.dll'),
                                        (Join-Path $outDir 'CryPrinter.dll'))

Write-Host ("== 错误合计 {0}" -f $total)
exit $total
