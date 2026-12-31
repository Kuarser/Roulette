# T07/T08 field decoding and calculations against production RouletteBallyFieldSources.cs.
param([string]$Root = (Get-Location).Path)
$ErrorActionPreference = 'Stop'
$work = Join-Path $Root '.tmp/bally-field-source-tests'
New-Item -ItemType Directory -Force $work | Out-Null
$source = Join-Path $Root 'Assets/Scripts/Game/Roulette/RouletteBallyFieldSources.cs'
$driver = @'
using System;
using RouletteDeluxe;
static class Test {
    static void A(bool c,string m){if(!c)throw new Exception(m);}
    static int[] Acct(params int[][] rows){
        var w=new int[65]; w[0]=0;
        for(int i=0;i<rows.Length;i++) Array.Copy(rows[i],0,w,1+i*8,8);
        return w;
    }
    static int[] Meters(){
        var w=new int[84]; w[0]=0; w[1]=unchecked((int)0xFFFFFFFFU); w[2]=0xFF; w[3]=0; return w;
    }
    static void T07(){
        var rows=new int[8][];
        rows[0]=new[]{0,0,0,100000,0,98264,12459,10723};
        for(int i=1;i<8;i++) rows[i]=new[]{i,0,0,0,0,0,0,0};
        var w=Acct(rows); var r=BallyCardFieldSources.DecodeGameAccount(w);
        A(r.StructuralValid && r.Result==0 && r.Players.Count==8,"T07 8 seats");
        var p=r.Players[0];
        A(p.PlayerId==0 && p.ScoreIn==100000 && p.Credit==98264 && p.Bets==12459 && p.Wins==10723,"T07 original player0");
        A(r.TotalBets==12459 && r.TotalWins==10723 && r.TotalCredit==98264 && r.TotalNetRetention==1736,"T07 totals and net 1736");
        double h=r.HoldPercent(r.TotalBets,r.TotalWins).Value, y=r.YieldPercent(r.TotalBets,r.TotalWins).Value;
        A(Math.Round(h,2)==13.93 && Math.Round(y,2)==86.07 && Math.Abs(h+y-100)<1e-9,"T07 Hold 13.93 Yield 86.07");
        rows[2]=new[]{2,1,2,300,4,5000,100,20}; // nonzero second seat and non-default values
        r=BallyCardFieldSources.DecodeGameAccount(Acct(rows)); p=r.Players[2];
        A(p.PlayerId==2 && p.CoinIn==1 && p.Bets==100 && p.Wins==20,"T07 nonzero second seat retained");
        A(r.TotalBets==12559 && r.TotalWins==10743 && r.TotalCredit==103264,"T07 totals include every seat separately");
        rows[3]=new[]{1,0,0,0,0,0,0,0}; // duplicate id
        r=BallyCardFieldSources.DecodeGameAccount(Acct(rows)); A(r.HasDuplicatePlayerIds && r.HasNonContiguousOrOutOfOrderIds,"T07 duplicate/out-of-order flagged, not index-mapped");
        A(r.Players[3].PlayerId==1,"T07 preserves raw PlayerId even when duplicate");
        var bad=new int[64]; A(!BallyCardFieldSources.DecodeGameAccount(bad).StructuralValid,"T07 non-65 format held for protocol review");
        w[0]=-1; A(!BallyCardFieldSources.DecodeGameAccount(w).StructuralValid,"T07 negative result rejected");
        Console.WriteLine("PASS T07_all_seats_ids_totals_hold_yield");
    }
    static void T08(){
        var r=BallyCardFieldSources.DecodeMeters(Meters());
        A(r.BusinessValid && r.Status==0 && r.ValidMaskLow==0xFFFFFFFF && r.ValidMaskHigh==0xFF && r.MaxAgeMs==0,"T08 all40 valid");
        A(r.Slots.Count==40 && r.IsSlotValid(31) && r.IsSlotValid(39) && !r.IsSlotValid(40),"T08 slot count boundaries");
        r.Slots[39].Value.ToString(); // value list is as-readonly; test raw extraction on another buffer
        var w=Meters(); w[4+39*2]=unchecked((int)0x89ABCDEFU); w[5+39*2]=unchecked((int)0x12345678U);
        r=BallyCardFieldSources.DecodeMeters(w);
        A(r.BusinessValid && r.Value(39)==0x1234567889ABCDEFUL,"T08 uint64 high+low no overflow");
        w=Meters(); w[3]=4000; A(BallyCardFieldSources.DecodeMeters(w).BusinessValid,"T08 age 4000 inclusive");
        w[3]=4001; r=BallyCardFieldSources.DecodeMeters(w); A(!r.BusinessValid && r.Error=="StaleAge","T08 age 4001 StaleAge");
        w=Meters(); w[2]=0x1FF; r=BallyCardFieldSources.DecodeMeters(w); A(!r.BusinessValid && r.Error=="BadMask","T08 high 0x1FF BadMask");
        w=Meters(); w[0]=-2; r=BallyCardFieldSources.DecodeMeters(w); A(!r.BusinessValid && r.Error=="NonZeroStatus","T08 status -2 NonZeroStatus");
        w=new int[84]; w[0]=0; w[1]=1; w[2]=0; w[3]=0; r=BallyCardFieldSources.DecodeMeters(w);
        A(r.BusinessValid && r.Value(0)==0 && r.Value(1)==null && !r.Slots[1].Valid,"T08 valid zero distinct from invalid slot");
        w[1]=0; A(BallyCardFieldSources.DecodeMeters(w).Error=="NoValidSlots","T08 zero mask not valid");
        w=new int[84]; w[0]=0; w[1]=1; w[2]=0x100; w[3]=0; A(BallyCardFieldSources.DecodeMeters(w).Error=="BadMask","T08 high reserved bit alone rejected");
        A(BallyCardFieldSources.DecodeMeters(new int[84]).Error=="NoValidSlots","T08 real-device zero mask rejected");
        A(BallyCardFieldSources.DecodeMeters(new int[83]).StructuralError==-1,"T08 short frame rejected");
        Console.WriteLine("PASS T08_masks_age_64bit_valid_zero_no_overflow");
    }
    static void Protocol(){
        var z=new int[10]; var r=BallyCardFieldSources.DecodeProtocol20508(z);
        A(r.StructuralValid && !r.BusinessValid && r.Word10==0 && r.Raw.Length==10,"20508 invalid zeros kept raw");
        var v=new int[10]{1,1,1,0,0,0,0,0,0x20,7}; r=BallyCardFieldSources.DecodeProtocol20508(v);
        A(r.BusinessValid && r.FeatureFlags==0x20 && r.Word10==7 && r.Raw.Length==10,"20508 valid fields and tenth word preserved");
        A(BallyCardFieldSources.DecodeProtocol20508(new int[9]{1,1,0,0,0,0,0,0,1}).Word10==null,"20508 absent tenth word not invented");
        A(!BallyCardFieldSources.DecodeProtocol20508(new int[2]{1,1}).StructuralValid,"20508 short frame rejected");
        Console.WriteLine("PASS 20508_link_validity_raw10");
    }
    static void Main(){T07();T08();Protocol();Console.WriteLine("bally field sources PASS=3 FAIL=0");}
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
$out = Join-Path $work 'fields.dll'
& dotnet "$dotnetDir/sdk/$sdk/Roslyn/bincore/csc.dll" -nologo -nostdlib+ -target:exe "-out:$out" @refs $program $source
if ($LASTEXITCODE) { exit $LASTEXITCODE }
@{runtimeOptions=@{framework=@{name='Microsoft.NETCore.App'; version=$runtime.Name}}} | ConvertTo-Json -Depth 4 | Set-Content "$work/fields.runtimeconfig.json" -Encoding utf8
& dotnet $out
exit $LASTEXITCODE
