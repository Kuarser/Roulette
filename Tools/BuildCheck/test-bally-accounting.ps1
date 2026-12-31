param(
    [string]$Root = '',
    [string]$Csc = 'C:\Program Files\dotnet\sdk\11.0.101\Roslyn\bincore\csc.dll'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = (Get-Location).Path }
$work = Join-Path $Root '.tmp\bally-accounting-tests'
New-Item -ItemType Directory -Force $work | Out-Null

$driver = @'
using System;
using RouletteDeluxe;

internal static class Program
{
    private static int failures;

    private static void Check(string id, bool ok, string expected, string actual)
    {
        if (ok) Console.WriteLine("PASS " + id);
        else
        {
            failures++;
            Console.WriteLine("FAIL " + id + " expected=" + expected + " actual=" + actual);
        }
    }

    private static string Describe(BallyMeasuredValue v)
    {
        return v.Available ? "available:" + v.value : "invalid:" + v.state + ":" + v.reason;
    }

    private static void ExpectValue(string id, BallyMeasuredValue v, long expected)
    {
        Check(id, v.Available && v.value == expected, expected.ToString(), Describe(v));
    }

    private static void ExpectInvalid(string id, BallyMeasuredValue v, BallyValueState expected)
    {
        Check(id, !v.Available && v.state == expected, expected.ToString(), Describe(v));
    }

    private static int[] MeterPacket(ulong firstValue, bool allValid = true, int status = 0)
    {
        int[] data = new int[84];
        data[0] = status;
        data[1] = unchecked((int)(allValid ? 0xFFFFFFFFu : 0xFFFFFFFEu));
        data[2] = 0xFF;
        for (int i = 0; i < 40; ++i)
        {
            ulong value = firstValue + (ulong)i;
            data[4 + 2 * i] = unchecked((int)(uint)(value & 0xFFFFFFFFUL));
            data[5 + 2 * i] = unchecked((int)(uint)(value >> 32));
        }
        return data;
    }

    private static int[] AccountPacket(int result = 0)
    {
        int[] data = new int[65];
        data[0] = result;
        for (int p = 0; p < 8; ++p)
        {
            int b = 1 + p * 8;
            data[b + 1] = 100 + p;   // CoinIn
            data[b + 2] = 10 + p;    // CoinOut
            data[b + 3] = 5;         // ScoreIn
            data[b + 4] = 4;         // ScoreOut
            data[b + 5] = 77;        // Credit (not part of baseline fields)
            data[b + 6] = 1000 + p;  // Bets
            data[b + 7] = 500 + p;   // Wins
        }
        return data;
    }

    private sealed class ClearRecorder
    {
        public readonly System.Collections.Generic.List<int> Sends =
            new System.Collections.Generic.List<int>();
        public readonly System.Collections.Generic.List<BallyClearPeriodSnapshot> Commits =
            new System.Collections.Generic.List<BallyClearPeriodSnapshot>();
        public string CommitError = null;
        public bool SendResult = true;

        public BallyClearPeriodController Create(float isolation = 0.25f, float hold = 0.2f,
            float timeout = 5f, float meterAge = 4f, float accountAge = 3f)
        {
            return new BallyClearPeriodController(
                cmd => { Sends.Add(cmd); return SendResult; },
                snapshot => { Commits.Add(snapshot); return CommitError; },
                timeout, isolation, hold, 3.5f, meterAge, accountAge);
        }
    }

    private static void RunClearPeriodBehavior()
    {
        // C2: complete configured scope commits once after replies are stable.
        var rec = new ClearRecorder();
        var controller = rec.Create();
        BallyClearPeriodSource all = BallyClearPeriodSource.Session |
            BallyClearPeriodSource.Meter20509 | BallyClearPeriodSource.Account20016;
        Check("C2.begin_true", controller.Begin(all, 1.0f, false, 0f, false, 0f), "true", "false");
        controller.Tick(1.0f);
        Check("C2.isolation_blocks_send", rec.Sends.Count == 0, "0", rec.Sends.Count.ToString());
        controller.Tick(1.25f);
        Check("C2.send_once_each", rec.Sends.Count == 2 && rec.Sends[0] == 20509 && rec.Sends[1] == 20016,
            "20509,20016", string.Join(",", rec.Sends));
        Check("C2.meter_reply_accepted",
            controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.28f, 1.28f), "true", "false");
        Check("C2.waiting_account_no_commit", rec.Commits.Count == 0, "0", rec.Commits.Count.ToString());
        Check("C2.account_reply_accepted",
            controller.NotifyReply(20016, 2, 1, AccountPacket(), 1.30f, 1.30f), "true", "false");
        controller.Tick(1.49f);
        Check("C2.hold_blocks_early_commit", rec.Commits.Count == 0 && controller.Phase == BallyClearPeriodPhase.Holding,
            "Holding/0", controller.Phase + "/" + rec.Commits.Count);
        controller.Tick(1.50f);
        Check("C2.commit_once", controller.Phase == BallyClearPeriodPhase.Succeeded && rec.Commits.Count == 1,
            "Succeeded/1", controller.Phase + "/" + rec.Commits.Count);
        ulong[] parsedMeter;
        Check("C2.meter_values_parsed", BallyClearPeriodRules.TryParseMeterValues(rec.Commits[0].meterData, out parsedMeter) &&
            parsedMeter[0] == 12000UL && parsedMeter[39] == 12039UL, "12000..12039", parsedMeter == null ? "<none>" : parsedMeter[0].ToString());
        ulong[] parsedAccount;
        Check("C2.account_totals_parsed", BallyClearPeriodRules.TryParseAccountTotals(rec.Commits[0].accountData, out parsedAccount) &&
            parsedAccount[0] == 828UL && parsedAccount[1] == 108UL && parsedAccount[2] == 40UL &&
            parsedAccount[3] == 32UL && parsedAccount[4] == 8028UL && parsedAccount[5] == 4028UL,
            "828,108,40,32,8028,4028", parsedAccount == null ? "<none>" : string.Join(",", parsedAccount));
        int sendsAfterSuccess = rec.Sends.Count;
        Check("C2.second_begin_after_success_rejected", !controller.Begin(all, 2.0f, false, 0f, false, 0f), "false", "true");
        Check("C2.second_begin_no_extra_send", rec.Sends.Count == sendsAfterSuccess, sendsAfterSuccess.ToString(), rec.Sends.Count.ToString());

        // C1: 20509 status -2 fails and never commits; later a valid baseline calculates the restored delta.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        int[] failedMeter = MeterPacket(12000UL, true, -2);
        Check("C1.status_minus2_rejected",
            !controller.NotifyReply(20509, 2, 1, failedMeter, 1.28f, 1.28f) && controller.Phase == BallyClearPeriodPhase.Failed,
            "Failed", controller.Phase.ToString());
        Check("C1.status_minus2_no_commit", rec.Commits.Count == 0 && controller.Message.IndexOf("20509 status=-2") >= 0,
            "no commit + status=-2", controller.Message);
        controller.Tick(2.0f);
        Check("C1.failed_no_late_commit", rec.Commits.Count == 0, "0", rec.Commits.Count.ToString());
        ExpectValue("C1.restored_12500_period_2500", BallyAccountingRules.Period(12500, 10000, true, true, true), 2500);

        // C1: 20016 timeout with valid 20509 fails without commit.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.28f, 1.28f);
        controller.Tick(6.01f);
        Check("C1.account_timeout_fails", controller.Phase == BallyClearPeriodPhase.Failed &&
            controller.Message.IndexOf("timed out", StringComparison.Ordinal) >= 0 && rec.Commits.Count == 0,
            "Failed timeout/no commit", controller.Phase + " " + controller.Message);

        // C3: partial valid mask is rejected as a whole.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        Check("C3.partial_slots_rejected",
            !controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL, false), 1.28f, 1.28f) &&
            controller.Phase == BallyClearPeriodPhase.Failed && rec.Commits.Count == 0,
            "Failed/no commit", controller.Phase + " " + controller.Message);

        // C3: double-click while waiting does not start another operation or send again.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        Check("C3.double_click_isolating_rejected", !controller.Begin(all, 1.01f, false, 0f, false, 0f),
            "false", "true");
        controller.Tick(1.25f);
        Check("C3.double_click_awaiting_rejected", !controller.Begin(all, 1.26f, false, 0f, false, 0f),
            "false", "true");
        Check("C3.double_click_single_read_each", rec.Sends.Count == 2, "2", rec.Sends.Count.ToString());

        // C3: late reply during isolation aborts before sending this operation's queries.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.0f);
        Check("C3.late_reply_isolation_rejected",
            !controller.NotifyReply(20509, 2, 1, MeterPacket(1UL), 1.10f, 1.10f) &&
            controller.Phase == BallyClearPeriodPhase.Failed, "Failed", controller.Phase.ToString());
        controller.Tick(1.30f);
        Check("C3.late_reply_no_send_no_commit", rec.Sends.Count == 0 && rec.Commits.Count == 0,
            "0/0", rec.Sends.Count + "/" + rec.Commits.Count);

        // C3: duplicate/ambiguous reply in hold window aborts without commit.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.28f, 1.28f);
        controller.NotifyReply(20016, 2, 1, AccountPacket(), 1.30f, 1.30f);
        Check("C3.duplicate_in_hold_rejected",
            !controller.NotifyReply(20509, 2, 1, MeterPacket(12001UL), 1.35f, 1.35f) &&
            controller.Phase == BallyClearPeriodPhase.Failed && rec.Commits.Count == 0,
            "Failed/no commit", controller.Phase + " " + rec.Commits.Count);
        controller.Tick(1.60f);
        Check("C3.ambiguous_no_commit_after_hold", rec.Commits.Count == 0, "0", rec.Commits.Count.ToString());

        // C3: leaving the page cancels; late replies cannot commit.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        Check("C3.leave_cancel_true", controller.Cancel("left page"), "true", "false");
        Check("C3.leave_cancel_phase", controller.Phase == BallyClearPeriodPhase.Cancelled &&
            !controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.28f, 1.28f) && rec.Commits.Count == 0,
            "Cancelled/no commit", controller.Phase + " " + rec.Commits.Count);
        controller.Tick(3.0f);
        Check("C3.leave_cancel_no_commit", rec.Commits.Count == 0, "0", rec.Commits.Count.ToString());

        // C3: DB/commit failure rolls back to Failed and reports the reason.
        rec = new ClearRecorder { CommitError = "db write failed" };
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.28f, 1.28f);
        controller.NotifyReply(20016, 2, 1, AccountPacket(), 1.30f, 1.30f);
        controller.Tick(1.50f);
        Check("C3.commit_failure_phase", controller.Phase == BallyClearPeriodPhase.Failed &&
            controller.Message.IndexOf("db write failed", StringComparison.Ordinal) >= 0,
            "Failed/db write failed", controller.Phase + " " + controller.Message);

        // C3: an existing in-flight request is drained, then isolation window elapses before this request.
        rec = new ClearRecorder();
        controller = rec.Create(0.25f, 0.2f);
        controller.Begin(all, 1.0f, true, 0.80f, false, 0f);
        Check("C3.drain_phase", controller.Phase == BallyClearPeriodPhase.Draining, "Draining", controller.Phase.ToString());
        controller.Tick(1.02f);
        Check("C3.drain_no_send", rec.Sends.Count == 0, "0", rec.Sends.Count.ToString());
        Check("C3.drain_old_reply_consumed",
            controller.NotifyReply(20509, 2, 1, failedMeter, 1.05f, 1.05f), "true", "false");
        controller.Tick(1.28f);
        Check("C3.drain_isolation_no_send", rec.Sends.Count == 0, "0", rec.Sends.Count.ToString());
        controller.Tick(1.30f);
        Check("C3.drain_then_send", rec.Sends.Count == 2, "2", rec.Sends.Count.ToString());
        Check("C3.drain_success_path",
            controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.34f, 1.34f) &&
            controller.NotifyReply(20016, 2, 1, AccountPacket(), 1.35f, 1.35f), "true", "false");
        controller.Tick(1.56f);
        Check("C3.drain_commits_once", controller.Phase == BallyClearPeriodPhase.Succeeded && rec.Commits.Count == 1,
            "Succeeded/1", controller.Phase + "/" + rec.Commits.Count);

        // C3: stale legacy request cannot be isolated safely.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 5.0f, true, 0.10f, false, 0f);
        controller.Tick(5.0f);
        Check("C3.stale_inflight_rejected", controller.Phase == BallyClearPeriodPhase.Failed && rec.Sends.Count == 0,
            "Failed/0", controller.Phase + "/" + rec.Sends.Count);

        // C3: source, target, length, result code and receive time are validated.
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        int[] shortMeter = new int[83];
        Check("C3.meter_length_rejected",
            !controller.NotifyReply(20509, 2, 1, shortMeter, 1.28f, 1.28f) &&
            controller.Phase == BallyClearPeriodPhase.Failed, "Failed", controller.Phase.ToString());
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        Check("C3.meter_source_rejected",
            !controller.NotifyReply(20509, 1, 1, MeterPacket(12000UL), 1.28f, 1.28f) &&
            controller.Phase == BallyClearPeriodPhase.Failed, "Failed", controller.Phase.ToString());
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        Check("C3.meter_receive_time_rejected",
            !controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 0.5f, 1.28f) &&
            controller.Phase == BallyClearPeriodPhase.Failed, "Failed", controller.Phase.ToString());
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        Check("C3.account_result_rejected",
            !controller.NotifyReply(20016, 2, 1, AccountPacket(-2), 1.28f, 1.28f) &&
            controller.Phase == BallyClearPeriodPhase.Failed, "Failed", controller.Phase.ToString());
        rec = new ClearRecorder();
        controller = rec.Create();
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.25f);
        Check("C3.account_target_rejected",
            !controller.NotifyReply(20016, 2, 2, AccountPacket(), 1.28f, 1.28f) &&
            controller.Phase == BallyClearPeriodPhase.Failed, "Failed", controller.Phase.ToString());

        // C3: device snapshot age at commit is bounded.
        rec = new ClearRecorder();
        controller = rec.Create(0.0f, 0.2f, 5f, 4f, 0.1f);
        controller.Begin(all, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.0f);
        controller.NotifyReply(20509, 2, 1, MeterPacket(12000UL), 1.0f, 1.0f);
        controller.NotifyReply(20016, 2, 1, AccountPacket(), 1.0f, 1.0f);
        controller.Tick(1.25f);
        Check("C3.account_age_at_commit_rejected",
            controller.Phase == BallyClearPeriodPhase.Failed &&
            controller.Message.IndexOf("data age", StringComparison.Ordinal) >= 0 && rec.Commits.Count == 0,
            "Failed age/no commit", controller.Phase + " " + controller.Message);

        // C3: local-only configured scope commits without device writes.
        rec = new ClearRecorder();
        controller = rec.Create(0f, 0f);
        controller.Begin(BallyClearPeriodSource.Session, 1.0f, false, 0f, false, 0f);
        controller.Tick(1.0f);
        Check("C2.local_scope_commits_without_device", controller.Phase == BallyClearPeriodPhase.Succeeded &&
            rec.Commits.Count == 1 && rec.Sends.Count == 0, "Succeeded/1/0",
            controller.Phase + "/" + rec.Commits.Count + "/" + rec.Sends.Count);
        Check("C2.scope_description",
            BallyClearPeriodRules.DescribeSources(all).IndexOf("20509", StringComparison.Ordinal) >= 0 &&
            BallyClearPeriodRules.DescribeSources(all).IndexOf("20016", StringComparison.Ordinal) >= 0 &&
            BallyClearPeriodRules.DescribeSources(all).IndexOf("local session", StringComparison.Ordinal) >= 0,
            "local session; 20509 meter snapshot; 20016 card account snapshot",
            BallyClearPeriodRules.DescribeSources(all));
    }

    public static int Main()
    {
        // A1: distinct cash-flow, wager and return measures.
        var inflow = BallyAccountingRules.TotalIn(true, 100);
        var outflow = BallyAccountingRules.TotalOut(true, 80);
        var wager = BallyAccountingRules.Master(1000, true);
        var paid = BallyAccountingRules.Master(980, true);
        ExpectValue("A1.total_in", inflow, 100);
        ExpectValue("A1.total_out", outflow, 80);
        ExpectValue("A1.wager", wager, 1000);
        ExpectValue("A1.returned", paid, 980);
        ExpectInvalid("A1.total_in_missing", BallyAccountingRules.TotalIn(false, 100), BallyValueState.MissingSource);
        ExpectInvalid("A1.total_out_missing", BallyAccountingRules.TotalOut(false, 80), BallyValueState.MissingSource);
        ExpectValue("A1.net_return_wager", BallyAccountingRules.Net(paid, wager), -20);
        ExpectValue("A1.yield_basis_points", BallyAccountingRules.Rate(paid, wager), 98);
        Check("A1.hold", BallyAccountingRules.Hold(1000,980) == "2.00 %","2.00 %", BallyAccountingRules.Hold(1000,980));
        Check("A1.device", BallyAccountingRules.Hold(19334,17104) == "11.53 %","11.53 %", BallyAccountingRules.Hold(19334,17104));
        Check("A1.negative", BallyAccountingRules.Hold(100,120) == "-20.00 %","-20.00 %", BallyAccountingRules.Hold(100,120));
        Check("A1.even", BallyAccountingRules.Hold(100,100) == "0.00 %","0.00 %", BallyAccountingRules.Hold(100,100));
        Check("A1.invalid", BallyAccountingRules.Hold(0,10) == "—" && BallyAccountingRules.Hold(null,1) == "—","—","zero or absent");
        var meters = new BallyMachineMeters {
            CoinIn = BallyAccountingRules.Meter(1010,true,10), CoinOut = BallyAccountingRules.Meter(980,true,0),
            Games = BallyAccountingRules.Meter(100,true,null), Bills = BallyAccountingRules.Meter(0,false,null)
        };
        Check("A1.independent", meters.Games == null && meters.Bills == 0 && meters.Hold == "2.00 %" &&
            meters.Yield == "98.00 %" && meters.Net == "-20", "2.00 %", meters.Hold);
        Check("A1.units", BallyAccountingRules.MeterText(123,true) == "123" &&
            BallyAccountingRules.MeterText(meters.Bills) == "0 SAS units", "123", BallyAccountingRules.MeterText(123,true));
        meters.CoinIn = BallyAccountingRules.Meter(1,true,2);
        Check("A1.rollback", meters.Hold == "—" && meters.Yield == "—" && meters.Net == "—" &&
            BallyAccountingRules.Meter(null,false,null) == null, "—", meters.Hold);
        Check("A1.uint64", BallyAccountingRules.Meter(ulong.MaxValue,true,1) == ulong.MaxValue-1, "full width", "ulong");

        // A3 / C1: period requires a valid same-source baseline and never falls back.
        ExpectValue("C1.period_old_baseline", BallyAccountingRules.Period(12000, 10000, true, true, true), 2000);
        ExpectValue("C1.period_after_restore", BallyAccountingRules.Period(12500, 12000, true, true, true), 500);
        ExpectInvalid("A3.no_baseline", BallyAccountingRules.Period(100, 50, false, true, true), BallyValueState.MissingBaseline);
        ExpectInvalid("A3.corrupt_baseline", BallyAccountingRules.Period(100, 50, true, false, true), BallyValueState.CorruptBaseline);
        ExpectInvalid("A3.source_changed", BallyAccountingRules.Period(100, 50, true, true, false), BallyValueState.SourceChanged);
        ExpectInvalid("A3.counter_rollback", BallyAccountingRules.Period(40, 50, true, true, true), BallyValueState.CounterRollback);
        ExpectInvalid("A3.zero_wager_rate", BallyAccountingRules.Rate(BallyAccountingRules.Master(0, true), BallyAccountingRules.Master(0, true)), BallyValueState.InvalidDenominator);
        ExpectInvalid("A3.invalid_net_input", BallyAccountingRules.Net(BallyAccountingRules.TotalOut(false, 80), inflow), BallyValueState.MissingSource);
        Check("A3.invalid_format", BallyAccountingRules.Format(BallyAccountingRules.Period(100, 50, false, true, true)) == "\u2014", "\u2014", BallyAccountingRules.Format(BallyAccountingRules.Period(100, 50, false, true, true)));
        ExpectValue("C2.master_unchanged", BallyAccountingRules.Master(12500, true), 12500);
        ExpectValue("C2.period_zero_after_clear", BallyAccountingRules.Period(12500, 12500, true, true, true), 0);
        ExpectValue("C2.new_period_delta", BallyAccountingRules.Period(12800, 12500, true, true, true), 300);
        RunClearPeriodBehavior();

        Console.WriteLine(failures == 0 ? "== Bally accounting behavior failures: 0 ==" : "== Bally accounting behavior failures: " + failures + " ==");
        return failures == 0 ? 0 : 1;
    }
}
'@

$runtime = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not (Test-Path $Csc)) { Write-Host "Missing csc: $Csc"; exit 1 }

$program = Join-Path $work 'Program.cs'
[IO.File]::WriteAllText($program, $driver, [Text.UTF8Encoding]::new($false))
$out = Join-Path $work 'bally-accounting-tests.dll'
$argsList = @('-nologo', '-target:exe', '-nostdlib+', '-langversion:8.0', ('-out:"' + $out + '"'))
$refs = @()
foreach ($candidate in (Get-ChildItem $runtime.FullName -Filter '*.dll' | ForEach-Object FullName))
{
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($candidate) } catch { continue }
    $refs += $candidate
}
foreach ($r in $refs) { $argsList += ('-r:"' + $r + '"') }
$argsList += @(
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyAccountingRules.cs'),
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyCardRules.cs'),
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyClearPeriodRules.cs'),
    $program)
$compile = & dotnet $Csc @argsList 2>&1 | Out-String
if ($compile -match 'error CS' -or -not (Test-Path $out))
{
    Write-Host $compile
    exit 1
}
$runtimeConfig = @{
    runtimeOptions = @{
        tfm = 'net10.0'
        framework = @{ name = 'Microsoft.NETCore.App'; version = $runtime.Name }
    }
} | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText(($out -replace '\.dll$','') + '.runtimeconfig.json', $runtimeConfig, [Text.UTF8Encoding]::new($false))
& dotnet $out
exit $LASTEXITCODE
