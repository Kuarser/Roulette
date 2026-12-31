# Deterministic offline harness compiling the production batch state machine directly.
param([string]$Root = (Get-Location).Path)
$ErrorActionPreference = 'Stop'
$work = Join-Path $Root '.tmp/bally-page-batch-tests'
New-Item -ItemType Directory -Force $work | Out-Null
$source = Join-Path $Root 'Assets/Scripts/Game/Roulette/RouletteBallyPageBatch.cs'
$dependencySource = Join-Path $Root 'Assets/Scripts/Game/Roulette/RouletteBallyPageDependencies.cs'
$driver = @'
using System;
using System.Collections.Generic;
using RouletteDeluxe;
static class Test {
    static void A(bool c,string m){if(!c)throw new Exception(m);}
    static BallyDependencyDefinition D(string id,int cmd,BallyDependencyKind k,int min=1,long life=long.MaxValue){
        return new BallyDependencyDefinition{Id=id,Command=cmd,Kind=k,ExpectedSource=k==BallyDependencyKind.Push||k==BallyDependencyKind.Static?4:2,ExpectedTarget=1,MinLength=min,MaxLength=min,LifetimeMs=life};
    }
    static BallyBatchReply R(string id,int cmd,int[] d,long ms,long seq,int src=2,int tgt=1){return new BallyBatchReply{DependencyId=id,Command=cmd,Source=src,Target=tgt,Data=d,ReceivedMs=ms,ReceiveSequence=seq};}
    static void T01(){
        var b=new BallyPageBatch("c1","p1","/Game/GameMaster",1,0,8000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery,3),D("b",20105,BallyDependencyKind.ActiveQuery,3)});
        string why;
        A(b.Submit(R("a",20016,new[]{12345,1,2},100,1),100,out why)==BallySubmitResult.Accepted,"T01 a accepted");
        A(b.Snapshot==null && b.PublishedCount==0 && b.ReceivedCount==1,"T01 no partial rows");
        A(b.Submit(R("b",20105,new[]{12345,3,4},200,2),200,out why)==BallySubmitResult.Published,"T01 publish");
        A(b.Snapshot!=null && b.PublishedCount==1 && b.Snapshot.PublishedMs==200 && b.Snapshot.Entries.Count==2,"T01 one snapshot");
        A(b.Snapshot.Find("a").Data[0]==12345 && b.Snapshot.Find("b").Data[0]==12345,"T01 same batch values");
        bool readOnlyView=false;
        try { ((IList<int>)b.Snapshot.Find("a").Data)[0]=999; } catch(NotSupportedException) { readOnlyView=true; }
        A(readOnlyView && b.Snapshot.Find("a").Data[0]==12345,"T01 published snapshot data cannot be mutated by UI/caller");
        Console.WriteLine("PASS T01_late_last_dependency_no_partial_publication");
    }
    static void T02(){
        var b=new BallyPageBatch("c1","p2","/Game/GamePeriod",2,0,8000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery),D("b",20105,BallyDependencyKind.Session)});
        string why;
        A(b.Submit(R("b",20105,new[]{9},100,1),100,out why)==BallySubmitResult.Accepted,"b first accepted");
        A(b.Submit(R("b",20105,new[]{9},150,2),150,out why)==BallySubmitResult.Duplicate,"same duplicate no publish");
        A(b.Submit(R("a",20016,new[]{9},160,3),160,out why)==BallySubmitResult.Published,"rest out of order publishes");
        A(b.Submit(R("a",20016,new[]{9},170,4),170,out why)==BallySubmitResult.Duplicate,"duplicate after publish ignored");
        var c=new BallyPageBatch("c1","p3","/Game/GameMaster",1,0,8000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery)});
        A(c.Submit(R("a",20016,new[]{9},100,1,2,9),100,out why)==BallySubmitResult.WrongEndpoint,"wrong target");
        A(c.Submit(R("a",20016,new int[0],100,1,2),100,out why)==BallySubmitResult.Malformed,"short payload");
        A(c.Submit(null,100,out why)==BallySubmitResult.Malformed,"null malformed");
        Console.WriteLine("PASS T02_out_of_order_duplicate_endpoint_length");
    }
    static void T03(){
        string why; var b=new BallyPageBatch("c1","p1","/Game/GameMaster",1,0,1000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery),D("b",20105,BallyDependencyKind.ActiveQuery)});
        A(b.Submit(R("a",20016,new[]{1},100,1),100,out why)==BallySubmitResult.Accepted,"a");
        A(b.Tick(1000) && b.State==BallyBatchState.Failed && b.Snapshot==null && b.FailureReason=="timeout","deadline failure no rows");
        A(b.Submit(R("b",20105,new[]{1},1001,2),1001,out why)==BallySubmitResult.Late,"late old batch");
        var n=new BallyPageBatch("c1","p1","/Game/GameMaster",2,1050,1000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery),D("b",20105,BallyDependencyKind.ActiveQuery)});
        A(n.Submit(R("b",20105,new[]{1},900,3),1100,out why)==BallySubmitResult.Late,"old response rejected in new batch");
        A(n.Submit(R("a",20016,new[]{1},1080,4),1100,out why)==BallySubmitResult.Accepted,"new a");
        A(n.Submit(R("b",20105,new[]{1},1090,5),1100,out why)==BallySubmitResult.Published,"new b");
        Console.WriteLine("PASS T03_timeout_late_retry_isolated_batch");
    }
    static void T04(){
        string why; var a=new BallyPageBatch("c1","instA","/Accounting/A",1,0,8000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery)});
        A(a.Cancel(100,"left page") && a.Snapshot==null,"cancel hides rows");
        A(a.Submit(R("a",20016,new[]{1},120,1),120,out why)==BallySubmitResult.Late,"old page reply rejected");
        var b=new BallyPageBatch("c1","instB","/Accounting/B",1,130,8000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery)});
        A(b.Submit(R("a",20016,new[]{1},140,2),140,out why)==BallySubmitResult.Published,"new page accepts new reply");
        A(a.Snapshot==null && b.Snapshot!=null && a.BatchId!=b.BatchId,"pages isolated");
        Console.WriteLine("PASS T04_cancel_and_reenter_page_isolation");
    }
    static void T05(){
        string why;
        var md=D("m",20509,BallyDependencyKind.ActiveQuery,4); md.MaxLength=84;
        var pd=D("p",20508,BallyDependencyKind.ActiveQuery,2); pd.MaxLength=10;
        var b=new BallyPageBatch("c1","p","/Machine/MachineMaster",1,0,8000,new[]{md,pd});
        int[] m=new int[84]; m[0]=-2; int[] p=new int[10];
        A(b.Submit(R("m",20509,m,100,1),100,out why)==BallySubmitResult.Accepted,"valid -2 reply");
        A(b.Snapshot==null,"20509 -2 must not publish early");
        A(b.Submit(R("p",20508,p,200,2),200,out why)==BallySubmitResult.Published,"publish only after both");
        A(!b.Snapshot.Find("m").BusinessValid && b.Snapshot.Find("m").BusinessUnavailableReason=="meters-invalid","invalid meter marked reason");
        A(!b.Snapshot.Find("p").BusinessValid && b.Snapshot.Find("p").BusinessUnavailableReason=="protocol-not-linked-or-invalid","invalid protocol marked");
        Console.WriteLine("PASS T05_business_invalid_waits_for_all_then_exposes_reason_only");
    }
    static void T06(){
        string why; var b=new BallyPageBatch("c1","p","/Game/Diagnostics",1,1000,8000,new[]{D("push",40001,BallyDependencyKind.Push,1,500),D("q",20105,BallyDependencyKind.ActiveQuery,1,100000)});
        A(b.Submit(R("push",40001,new[]{1},1100,1,4),1100,out why)==BallySubmitResult.Accepted,"push accepted");
        A(b.Submit(R("q",20105,new[]{2},1150,2),1150,out why)==BallySubmitResult.Published,"last dependency publishes with fresh push");
        A(b.State==BallyBatchState.Ready,"publish fresh push+q");
        A(b.Tick(1600) && b.Snapshot==null && b.State==BallyBatchState.Failed,"expired push removes whole snapshot");
        A(b.Submit(R("q",20105,new[]{2},1650,3),1650,out why)!=BallySubmitResult.Published,"old batch cannot republish");
        var c=new BallyPageBatch("c1","p2","/Game/GameMaster",1,1000,8000,new[]{D("push",40001,BallyDependencyKind.Push,1,500),D("q",20105,BallyDependencyKind.ActiveQuery,1,100000)});
        A(c.Submit(R("push",40001,new[]{1},1100,1,4),1100,out why)==BallySubmitResult.Accepted,"fresh push");
        A(c.Tick(1650) && c.State==BallyBatchState.Loading && c.Snapshot==null,"expired during wait removes slot");
        A(c.Submit(R("q",20105,new[]{2},1700,2),1700,out why)==BallySubmitResult.Accepted,"q arrives while push missing");
        A(c.Snapshot==null && c.PendingIds.Count==1 && c.PendingIds[0]=="push","no stale mix");
        A(c.Submit(R("push",40001,new[]{1},1710,3,4),1710,out why)==BallySubmitResult.Published,"fresh re-obtain publishes once");
        A(c.Snapshot.Find("push").ReceivedMs==1710 && c.PublishedCount==1,"new push timestamp");
        var va=D("a",20016,BallyDependencyKind.ActiveQuery,2); va.VersionGroup="game"; va.VersionWord=1;
        var vb=D("b",20105,BallyDependencyKind.ActiveQuery,2); vb.VersionGroup="game"; vb.VersionWord=1;
        var versions=new BallyPageBatch("c1","pv","/Game/GameMaster",1,0,8000,new[]{va,vb});
        A(versions.Submit(R("a",20016,new[]{1,5},100,1),100,out why)==BallySubmitResult.Accepted,"version batch first slot");
        A(versions.Submit(R("b",20105,new[]{1,6},110,2),110,out why)==BallySubmitResult.VersionConflict,"version change detected");
        A(versions.State==BallyBatchState.Failed && versions.FailureReason=="version-conflict" && versions.Snapshot==null && versions.PublishedCount==0,"version conflict discards whole snapshot");
        A(versions.ConflictExistingData[0]==5 && versions.ConflictIncomingData[0]==6,"version conflict evidence retained");
        var align=new BallyPageBatch("c1","pv2","/Game/GameMaster",2,0,8000,new[]{D("a",20016,BallyDependencyKind.ActiveQuery,2),D("b",20105,BallyDependencyKind.ActiveQuery,2)});
        A(align.Submit(R("a",20016,new[]{1,6},120,3),120,out why)==BallySubmitResult.Accepted,"realigned new batch first");
        A(align.Submit(R("b",20105,new[]{1,6},121,4),121,out why)==BallySubmitResult.Published,"realigned matching version publishes");
        Console.WriteLine("PASS T06_freshness_reacquire_no_mixed_batch");
    }
    static void T10(){
        string why; var b=new BallyPageBatch("c1","p","/Game/GameMaster",1,0,8000,new[]{D("main",20016,BallyDependencyKind.ActiveQuery),D("verify",20105,BallyDependencyKind.ActiveQuery)});
        A(b.Submit(R("main",20016,new[]{7},100,1),100,out why)==BallySubmitResult.Accepted,"main");
        A(b.Submit(R("verify",20105,new[]{7},101,2),101,out why)==BallySubmitResult.Published,"verify");
        A(b.ReceivedCount==2 && b.Snapshot.Entries.Count==2,"redundant not summed");
        var c=new BallyPageBatch("c1","p","/Game/GameMaster",2,200,8000,new[]{D("main",20016,BallyDependencyKind.ActiveQuery),D("verify",20105,BallyDependencyKind.ActiveQuery)});
        A(c.Submit(R("verify",20105,new[]{7},210,3),210,out why)==BallySubmitResult.Accepted,"only verify");
        A(c.Snapshot==null && c.PendingIds.Count==1 && c.PendingIds[0]=="main","verify-only no publish");
        var dm=D("main",20016,BallyDependencyKind.ActiveQuery); dm.RedundancyGroup="credit";
        var dv=D("verify",20105,BallyDependencyKind.ActiveQuery); dv.RedundancyGroup="credit";
        var conflict=new BallyPageBatch("c1","p","/Game/GameMaster",3,0,8000,new[]{dm,dv});
        A(conflict.Submit(R("main",20016,new[]{700},100,1),100,out why)==BallySubmitResult.Accepted,"conflict main accepted first");
        A(conflict.Submit(R("verify",20105,new[]{800},101,2),101,out why)==BallySubmitResult.Rejected,"same group differing normalized value rejected");
        A(conflict.State==BallyBatchState.Failed && conflict.FailureReason=="source-conflict" && conflict.Snapshot==null && conflict.PublishedCount==0,"conflict never publishes");
        A(conflict.ConflictExistingId=="main" && conflict.ConflictExistingData[0]==700 && conflict.ConflictIncomingData[0]==800,"both conflict evidences retained");
        var nu=D("main",20016,BallyDependencyKind.ActiveQuery); nu.RedundancyGroup="credit"; nu.ComparisonProjection=d=>new[]{d[0]*100};
        var nv=D("verify",20105,BallyDependencyKind.ActiveQuery); nv.RedundancyGroup="credit";
        var normalized=new BallyPageBatch("c1","p","/Game/GameMaster",4,0,8000,new[]{nu,nv});
        A(normalized.Submit(R("main",20016,new[]{700},100,1),100,out why)==BallySubmitResult.Accepted,"normalized main");
        A(normalized.Submit(R("verify",20105,new[]{70000},101,2),101,out why)==BallySubmitResult.Published,"explained unit conversion publishes once");
        A(normalized.Snapshot.Find("main").Data[0]==700 && normalized.Snapshot.Find("verify").Data[0]==70000,"raw units preserved, not summed");
        Console.WriteLine("PASS T10_redundant_same_value_not_summed_and_never_substituted");
    }
    static void Catalog(){
        var rows=BallyCardPageDependencyCatalog.All();
        A(rows.Count==31,"31 target page rows");
        var seen=new HashSet<string>(); var allowed=new HashSet<int>{54,20100,20105,20001,40001,20002,20016,20509,20508,20503,20502};
        foreach(var row in rows){
            A(!string.IsNullOrEmpty(row.PageKey) && seen.Add(row.PageKey),"unique page key");
            A(row.TargetPages.Length>0 && row.UnresolvedRequirements.Length>0,"targets and unresolved evidence notes");
            foreach(int cmd in row.CardCommands) A(allowed.Contains(cmd),"only confirmed read-only command in executable dependency "+cmd);
            var defs=BallyCardPageDependencyCatalog.CreateBatchDefinitions(row.PageKey);
            A(defs.Count==row.CardCommands.Length,"definition count");
            foreach(var d in defs) A(!string.IsNullOrEmpty(d.Id) && d.ExpectedSource==(d.Command==40001?4:2) && d.ExpectedTarget==1,"endpoint frozen");
        }
        var clear=BallyCardPageDependencyCatalog.CreateBatchDefinitions("ClearPeriod");
        bool has20509=false,has20105=false,has20016=false; foreach(var d in clear){if(d.Command==20509)has20509=true;if(d.Command==20105)has20105=true;if(d.Command==20016)has20016=true;}
        A(has20509&&has20105&&has20016,"clear period requires meter/session/account sources");
        A(BallyCardPageDependencyCatalog.Find("NotAPage")==null,"unknown page rejected");
        Console.WriteLine("PASS Catalog_31_pages_only_readonly_unresolved_explicit");
    }
    static void EveryLastSource(){
        int runs=0;
        foreach(var row in BallyCardPageDependencyCatalog.All()){
            var defs=BallyCardPageDependencyCatalog.CreateBatchDefinitions(row.PageKey);
            foreach(var last in defs){
                var b=new BallyPageBatch("device","view",row.PageKey,++runs,0,8000,defs);
                string why;
                long seq=0;
                Action<BallyDependencyDefinition> put=d=>{
                    int[] payload=new int[d.MinLength];
                    if(d.Command==20105)payload[30]=1;
                    if(d.Command==20509)payload[0]=-2;
                    var r=R(d.Id,d.Command,payload,100,++seq,d.ExpectedSource);
                    b.Submit(r,100,out why);
                };
                foreach(var d in defs)if(d!=last)put(d);
                A(b.Snapshot==null && b.PublishedCount==0,"premature "+row.PageKey+" "+last.Id);
                put(last);
                A(b.Snapshot!=null && b.PublishedCount==1,"missing "+row.PageKey+" "+last.Id);
                put(last);
                A(b.PublishedCount==1,"republish "+row.PageKey+" "+last.Id);
            }
        }
        Console.WriteLine("PASS delay each catalog dependency cases="+runs);
    }
    static void Boundaries(){
        string why;
        var meter=D("m",20509,BallyDependencyKind.ActiveQuery,84,4001);
        var b=new BallyPageBatch("device","view","machine",1,0,8000,new[]{meter,D("a",20016,BallyDependencyKind.ActiveQuery)});
        meter.MinLength=99;
        int[] m=new int[84];m[1]=1;m[3]=3999;
        b.Submit(R("m",20509,m,100,1),100,out why);
        A(b.ReceivedCount==1,"definition frozen");
        b.Submit(R("a",20016,new[]{0},102,2),102,out why);
        A(b.Snapshot==null && b.PendingIds.Contains("m"),"meter expired before publish without Tick");
        var defs=BallyCardPageDependencyCatalog.CreateBatchDefinitions("GameMaster");
        foreach(var d in defs)if(d.Command==20105){
            foreach(int n in new[]{0,1,62,157}){
                int[] w=new int[32+2*n];w[26]=n;w[30]=1;
                A(d.Validate(w),"variable bets");
                w[26]++;A(!d.Validate(w),"truncated bets");
            }
        }
        Console.WriteLine("PASS meter age, frozen inputs, variable session length");
    }
    static void Main(){
        EveryLastSource();Boundaries();
        T01();T02();T03();T04();T05();T06();T10();Catalog();
        Console.WriteLine("bally page batch PASS=12 FAIL=0");
    }
}
'@
$program = Join-Path $work 'Program.cs'
Set-Content $program $driver -Encoding utf8
$dotnetDir = Split-Path (Get-Command dotnet).Source
$sdk = (& dotnet --version).Trim()
$runtime = Get-ChildItem "$dotnetDir/shared/Microsoft.NETCore.App" -Directory | Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$refs = foreach ($file in Get-ChildItem $runtime.FullName -Filter '*.dll') {
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($file.FullName) } catch { continue }
    "-r:$($file.FullName)"
}
$out = Join-Path $work 'batch.dll'
& dotnet "$dotnetDir/sdk/$sdk/Roslyn/bincore/csc.dll" -nologo -nostdlib+ -target:exe "-out:$out" @refs $program $source $dependencySource
if ($LASTEXITCODE) { exit $LASTEXITCODE }
@{runtimeOptions=@{framework=@{name='Microsoft.NETCore.App'; version=$runtime.Name}}} | ConvertTo-Json -Depth 4 | Set-Content "$work/batch.runtimeconfig.json" -Encoding utf8
& dotnet $out
exit $LASTEXITCODE
