# Compile the actual SDK with an in-memory transport. No ADB, Unity runtime or device writes.
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$work = Join-Path $root ('.tmp/board-replay/' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$source = @("$root/Assets/Scripts/Base/SBox/SBoxRouletteSession.cs","$root/Assets/Scripts/Base/SBox/SBoxIdeaRoulette.cs")
$driver = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SBoxApi;
using Hal;
namespace Hal {
    public class SBoxPacket {
        public int cmd, source, target;
        public int[] data;
        public SBoxPacket(int c,int s,int t,int n) {cmd=c;source=s;target=t;data=new int[n];}
    }
    public static class SBoxIOStream {
        public static readonly List<SBoxPacket> Sent = new List<SBoxPacket>();
        public static bool Write(SBoxPacket packet) {Sent.Add(packet);return true;}
    }
    public static class SBoxIOEvent {
        static Dictionary<int, Action<SBoxPacket>> routes = new Dictionary<int,Action<SBoxPacket>>();
        public static bool TryAddListener(int cmd,Action<SBoxPacket> cb) => routes.TryAdd(cmd,cb);
        public static void AddListener(int cmd,Action<SBoxPacket> cb) => TryAddListener(cmd,cb);
        public static void RemoveListener(int cmd,Action<SBoxPacket> cb) {if(routes[cmd]==cb) routes.Remove(cmd);}
        public static void Reply(int cmd,int[] data) => routes[cmd](new SBoxPacket(cmd,2,1,0){data=data});
    }
}
class Replay {
    static void Check(bool ok,string test) {
        if(!ok) throw new Exception(test);
        Console.WriteLine("PASS "+test);
    }
    static int[] State(int id,int rev,int phase,int credit,int bet=0) {
        int[] w=new int[bet==0?32:34];
        w[0]=SBoxRouletteSession.Magic; w[1]=2; w[3]=id; w[5]=rev; w[7]=phase; w[8]=89;
        w[9]=credit; w[11]=-1; w[12]=-1; w[30]=1;
        if(bet>0) {w[26]=1;w[27]=bet;w[32]=106;w[33]=bet;}
        return w;
    }
    static void Main(string[] args) {
        var path=Path.Combine(args[0],"offline.pending");
        int hello=0;
        SBoxIdea.RouletteHelloReceived += h=>{if(h.BusinessSessionReady) hello++;};
        int req=(int)SBoxIdea.RouletteGetHello(89);
        int[] h={0,1,req+1,0,1,89,1,0,1,500,100,200,157,1};
        SBoxIOEvent.Reply(20100,h);
        Check(hello==0,"ignore wrong hello id");
        h[2]=req; SBoxIOEvent.Reply(20100,h);
        Check(hello==1,"20100 ready");
        var writes=SBoxIOStream.Sent;
        int[] spin;
        using(var game=new SBoxRouletteSession(new SBoxRouletteFileStore(path))) {
            Check(!game.CanSend && game.Refresh(),"wait for 20105");
            SBoxIOEvent.Reply(20105,State(2,40,0,500));
            Check(game.State==null,"ignore unmatched snapshot");
            SBoxIOEvent.Reply(20105,State(1,40,0,500));
            Check(game.PlaceBet(106,5) && !game.Spin() && writes.Last().cmd==20101,"one action in flight");
            SBoxIOEvent.Reply(20101,State(41,41,0,500,5));
            Check(game.State.Bets[106]==5 && game.State.Bets.IsReadOnly,"confirmed wager");
            Check(game.Spin() && writes.Last().cmd==20102,"request board spin");
            spin=writes.Last().data;
            Check(game.State.Phase==SBoxRoulettePhase.Betting && game.Busy,"no client draw");
        }
        using(var game=new SBoxRouletteSession(new SBoxRouletteFileStore(path))) {
            Check(game.Busy && !game.CanSend && game.Refresh(),"restart retains pending");
            int count=writes.Count;
            SBoxIOEvent.Reply(20105,State(1,45,1,495));
            Check(game.Busy && writes.Count==count,"unknown revision stays blocked");
            game.Refresh();
            SBoxIOEvent.Reply(20105,State(2,42,1,495));
            Check(writes.Count==count+2 && writes.Last().cmd==20102 && writes.Last().data.SequenceEqual(spin),"recover same id and payload");
            int receipts=0;
            game.Completed+=(cmd,s)=>receipts++;
            var result=State(42,42,1,495,5);
            result[10]=33; result[11]=6; result[13]=1; result[15]=5; result[16]=33;
            SBoxIOEvent.Reply(20102,result);
            SBoxIOEvent.Reply(20102,result);
            Check(!game.Busy && receipts==1 && game.State.Pocket==6 && game.State.UnpaidWin==33,"single result from board");
            Check(game.Collect() && writes.Last().data[6]==11,"request settlement");
            var settled=State(43,43,5,528);
            settled[21]=3<<24;
            SBoxIOEvent.Reply(20102,settled);
            Check(game.State.Credit==528 && game.State.AvailableCredits==105 && receipts==2,"board credit and denomination");
            game.Refresh(); SBoxIOEvent.Reply(20105,State(3,42,1,495));
            Check(game.State.Revision==43,"reject stale snapshot");
        }
        Check(new SBoxRouletteFileStore(path).Load()==null,"durable completion");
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
$out = Join-Path $work 'board.dll'
& dotnet "$dotnet/sdk/$sdk/Roslyn/bincore/csc.dll" -nologo -nostdlib+ -target:exe "-out:$out" @refs $program @source
if ($LASTEXITCODE) { exit $LASTEXITCODE }
@{runtimeOptions=@{framework=@{name='Microsoft.NETCore.App'; version=$runtime.Name}}} |
    ConvertTo-Json -Depth 4 | Set-Content "$work/board.runtimeconfig.json" -Encoding utf8
& dotnet $out $work
exit $LASTEXITCODE
