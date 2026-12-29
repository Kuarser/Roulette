# Exercise the production coroutine with a deterministic transport and event loop.
param([string]$Root = (Get-Location).Path)
$ErrorActionPreference = 'Stop'
$work = Join-Path $Root '.tmp/sbox-startup-tests'
New-Item -ItemType Directory -Force $work | Out-Null
$source = Join-Path $Root 'Assets/Scripts/Base/UnitySBox/SBoxInit.cs'
if ((Get-Content $source -Raw) -match 'SBoxIdea\.Reset\s*\(|SBOX_RESET\b') {throw 'Obsolete IDEA reset dependency'}
$driver = @'
using System;
using System.Collections;
using UnityEngine;
using SBoxApi;

namespace UnityEngine.Events { public delegate void UnityAction(); }
namespace UnityEngine {
    public static class Time { public static float realtimeSinceStartup; }
    public struct Rect { public Rect(float x,float y,float w,float h) {} }
    public static class Screen { public static int width; }
    public static class GUI { public static void Box(Rect rect,string text) {} }
    public static class Debug {
        public static void Log(string s) {}
        public static void LogError(string s) { Test.Error = s; }
    }
}
public class MonoSingleton<T> {
    public MonoSingleton<T> transform => this;
    public MonoSingleton<T> gameObject => this;
    public bool TryGetComponent<U>(out U c) { c=default(U);return false; }
    public void AddComponent<U>() {}
    public IEnumerator Runner;
    protected void StartCoroutine(IEnumerator r) {Runner=r;r.MoveNext();}
    protected virtual void OnDestroy() {}
}
class MatchDebugManager {
    public static MatchDebugManager Instance=new MatchDebugManager();
    public void InitUdpNet(string ip) {}
}
class SBoxModel {
    public static SBoxModel Instance=new SBoxModel();
    public int macId;
    public bool isSboxReady=true, isSboxSandboxReady=true;
}
class SBoxSandboxListener {
    public static SBoxSandboxListener Instance = new SBoxSandboxListener();
    public void Init(){Test.Listeners++;}
}
class EventCenter {
    public static EventCenter Instance=new EventCenter();
    public Action<int> Reply;
    public void AddEventListener<T>(string name,Action<T> a){Reply+=(Action<int>)(object)a;}
    public void RemoveEventListener<T>(string name,Action<T> a){Reply-=(Action<int>)(object)a;}
}
namespace SBoxApi {
    class SBoxEventHandle { public const string SBOX_SADNBOX_RESET="40000"; }
    class SBox { public static bool Initialized; public static void Init(){} }
    static class SBoxIdea {
        public static bool Connected;
        public static bool Ready()=>Connected;
        public static float LastStatusTime;
    }
    static class SBoxSandbox {
        public static bool Connected, CanWrite;
        public static bool Ready()=>Connected;
        public static float LastStatusTime;
        public static bool TryStartupReset(){ Test.Writes++;return CanWrite; }
    }
}
class Test {
    public static string Error;
    public static int Writes, Completed, Listeners;
    static void Run(string scenario) {
        Writes=Completed=Listeners=0; Error=null;
        Time.realtimeSinceStartup=0;
        SBox.Initialized=scenario!="init";
        SBoxSandbox.CanWrite=scenario!="write";
        SBoxIdea.LastStatusTime=SBoxSandbox.LastStatusTime=0;
        SBoxIdea.Connected=scenario!="sandboxFirst" && scenario!="ideaMissing";
        SBoxSandbox.Connected=scenario!="ideaFirst" && scenario!="sandboxMissing";
        if(scenario=="stale") SBoxIdea.LastStatusTime=-4;
        var boot = new SBoxInit();
        boot.Init("",()=>Completed++);
        boot.Init("",()=>Completed++);
        if (Completed!=0 || SBoxModel.Instance.isSboxReady) throw new Exception("premature ready");
        if (scenario=="sandboxFirst" || scenario=="ideaFirst") {
            if(Writes!=0) throw new Exception("early reset");
            SBoxIdea.Connected=SBoxSandbox.Connected=true;
            boot.Runner.MoveNext();
        }
        if(scenario=="disconnect") SBoxIdea.Connected=false;
        if(scenario!="timeout") {
            EventCenter.Instance.Reply?.Invoke(scenario=="error"?1:0);
            EventCenter.Instance.Reply?.Invoke(0);
        }
        if (scenario=="timeout" || Writes==0) Time.realtimeSinceStartup=11;
        if(boot.Runner!=null && boot.Runner.MoveNext()) throw new Exception("still waiting: "+scenario);
        EventCenter.Instance.Reply?.Invoke(0);
        bool ok=scenario=="ok" || scenario=="sandboxFirst" || scenario=="ideaFirst";
        int wantedWrites=scenario=="stale" || scenario=="init" || scenario.EndsWith("Missing") ? 0 : 1;
        if (Writes!=wantedWrites || Completed!=(ok?1:0) || Listeners!=Completed ||
            EventCenter.Instance.Reply!=null || (Error==null)!=ok ||
            SBoxModel.Instance.isSboxReady!=ok || SBoxModel.Instance.isSboxSandboxReady!=ok)
            throw new Exception("failed "+scenario+" "+Error);
        Console.WriteLine("PASS "+scenario);
    }
    static void Main() {
        foreach(var s in new[]{"ok","sandboxFirst","ideaFirst","init","ideaMissing","sandboxMissing",
                              "stale","write","timeout","error","disconnect"}) Run(s);
    }
}
'@
$program = Join-Path $work 'Program.cs'
Set-Content $program $driver -Encoding utf8
$dotnet = Split-Path (Get-Command dotnet).Source
$sdk = (& dotnet --version).Trim()
$runtime = Get-ChildItem "$dotnet/shared/Microsoft.NETCore.App" -Directory |
    Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$refs = foreach ($file in Get-ChildItem $runtime.FullName -Filter '*.dll') {
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($file.FullName) } catch { continue }
    "-r:$($file.FullName)"
}
$out = Join-Path $work 'startup.dll'
& dotnet "$dotnet/sdk/$sdk/Roslyn/bincore/csc.dll" -nologo -nostdlib+ -target:exe "-out:$out" @refs $program $source
if ($LASTEXITCODE) { exit $LASTEXITCODE }
@{runtimeOptions=@{framework=@{name='Microsoft.NETCore.App'; version=$runtime.Name}}} |
    ConvertTo-Json -Depth 4 | Set-Content "$work/startup.runtimeconfig.json" -Encoding utf8
& dotnet $out
exit $LASTEXITCODE
