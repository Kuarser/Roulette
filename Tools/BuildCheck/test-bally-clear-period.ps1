param(
    [string]$Root = '',
    [string]$Csc = 'C:\Program Files\dotnet\sdk\11.0.101\Roslyn\bincore\csc.dll'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = (Get-Location).Path }
$work = Join-Path $Root '.tmp\bally-clear-period-tests'
New-Item -ItemType Directory -Force $work | Out-Null

$driver = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Mono.Data.Sqlite;
using RouletteDeluxe;

namespace UnityEngine
{
    public static class Application
    {
        public static string persistentDataPath { get; set; }
    }

    public static class Debug
    {
        public static void LogWarning(object message)
        {
            Console.WriteLine("[UnityEngine.Debug warning] " + message);
        }
    }

    public static class PlayerPrefs
    {
        private static readonly Dictionary<string, string> values =
            new Dictionary<string, string>(StringComparer.Ordinal);
        public static int Writes;
        public static int Deletes;

        public static void Reset()
        {
            values.Clear();
            Writes = 0;
            Deletes = 0;
        }

        public static bool HasKey(string key)
        {
            return values.ContainsKey(key);
        }

        public static string GetString(string key, string fallback = "")
        {
            string value;
            return values.TryGetValue(key, out value) ? value : fallback;
        }

        public static void SetString(string key, string value)
        {
            Writes++;
            values[key] = value;
        }

        public static void DeleteKey(string key)
        {
            Deletes++;
            values.Remove(key);
        }

        public static void Save()
        {
            Writes++;
        }
    }
}

internal static class Program
{
    private static string workRoot;
    private static int failures;
    private static int passes;

    private static void Check(string id, bool ok, string expected, string actual)
    {
        if (ok)
        {
            passes++;
            Console.WriteLine("PASS " + id);
        }
        else
        {
            failures++;
            Console.WriteLine("FAIL " + id + " expected=" + expected + " actual=" + actual);
        }
    }

    private static void CheckEq(string id, long actual, long expected)
    {
        Check(id, actual == expected, expected.ToString(CultureInfo.InvariantCulture),
            actual.ToString(CultureInfo.InvariantCulture));
    }

    private static void CheckStr(string id, string actual, string expected)
    {
        Check(id, actual == expected, expected ?? "<null>", actual ?? "<null>");
    }

    private static void CheckBool(string id, bool actual, bool expected)
    {
        Check(id, actual == expected, expected.ToString(), actual.ToString());
    }

    private static void CloseStore()
    {
        BallyMeterStore.TestFaultHook = null;
        try { BallyMeterStore.CloseConnectionForTests(); } catch { }
    }

    private static void SetupDb(string name)
    {
        CloseStore();
        string dir = Path.Combine(workRoot, "data", name);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        UnityEngine.PlayerPrefs.Reset();
        UnityEngine.Application.persistentDataPath = dir.Replace('\\', '/');
    }

    private static void CheckBillState(string prefix, BallyMeterStore.BillSummary expected,
        List<BallyMeterStore.TransactionRecord> expectedTransactions)
    {
        BallyMeterStore.BillSummary actual = BallyMeterStore.GetBillSummary();
        CheckBool(prefix + ".available", actual.databaseAvailable, true);
        CheckEq(prefix + ".totalCount", actual.totalCount, expected.totalCount);
        CheckEq(prefix + ".periodCount", actual.periodCount, expected.periodCount);
        CheckEq(prefix + ".totalCents", actual.totalCents, expected.totalCents);
        CheckEq(prefix + ".periodCents", actual.periodCents, expected.periodCents);
        CheckEq(prefix + ".denomCount", actual.denoms.Count, expected.denoms.Count);
        for (int i = 0; i < Math.Min(actual.denoms.Count, expected.denoms.Count); ++i)
        {
            BallyMeterStore.BillDenom a = actual.denoms[i];
            BallyMeterStore.BillDenom e = expected.denoms[i];
            CheckEq(prefix + ".denom[" + i + "].cents", a.denomCents, e.denomCents);
            CheckEq(prefix + ".denom[" + i + "].total", a.totalCount, e.totalCount);
            CheckEq(prefix + ".denom[" + i + "].period", a.periodCount, e.periodCount);
        }
        List<BallyMeterStore.TransactionRecord> actualTransactions = BallyMeterStore.ReadTransactions("Bill In");
        CheckEq(prefix + ".transactionRows", actualTransactions.Count, expectedTransactions.Count);
        for (int i = 0; i < Math.Min(actualTransactions.Count, expectedTransactions.Count); ++i)
        {
            BallyMeterStore.TransactionRecord a = actualTransactions[i];
            BallyMeterStore.TransactionRecord e = expectedTransactions[i];
            CheckEq(prefix + ".tx[" + i + "].id", a.id, e.id);
            CheckStr(prefix + ".tx[" + i + "].kind", a.kind, e.kind);
            CheckStr(prefix + ".tx[" + i + "].result", a.result, e.result);
            CheckEq(prefix + ".tx[" + i + "].amount", a.amountCents, e.amountCents);
            CheckStr(prefix + ".tx[" + i + "].detail", a.detail, e.detail);
            CheckEq(prefix + ".tx[" + i + "].utcTicks", a.utcTicks, e.utcTicks);
        }
    }

    private static int[] ClearMeterPacket(ulong firstValue)
    {
        int[] data = new int[84];
        data[0] = 0;
        data[1] = unchecked((int)0xFFFFFFFFu);
        data[2] = 0xFF;
        for (int i = 0; i < 40; ++i)
        {
            ulong value = firstValue + (ulong)i;
            data[4 + 2 * i] = unchecked((int)(uint)(value & 0xFFFFFFFFUL));
            data[5 + 2 * i] = unchecked((int)(uint)(value >> 32));
        }
        return data;
    }

    private static int[] ClearAccountPacket()
    {
        int[] data = new int[65];
        data[0] = 0;
        for (int p = 0; p < 8; ++p)
        {
            int b = 1 + p * 8;
            data[b + 1] = 100 + p;
            data[b + 2] = 10 + p;
            data[b + 3] = 5;
            data[b + 4] = 4;
            data[b + 5] = 77;
            data[b + 6] = 1000 + p;
            data[b + 7] = 500 + p;
        }
        return data;
    }

    private static List<BallyMeterStore.BaselineEntry> BuildClearEntries(BallyClearPeriodSnapshot snapshot)
    {
        var entries = new List<BallyMeterStore.BaselineEntry>();
        if ((snapshot.required & BallyClearPeriodSource.Session) != 0)
        {
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "credit", 12500UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "rounds", 200UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "wins", 150UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "wagered", 12500UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "returned", 12000UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "wageredCents", 1250000UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "returnedCents", 1200000UL, true));
            entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "doubleRounds", 3UL, true));
        }
        ulong[] meterValues;
        if ((snapshot.required & BallyClearPeriodSource.Meter20509) != 0 &&
            BallyClearPeriodRules.TryParseMeterValues(snapshot.meterData, out meterValues))
        {
            for (int i = 0; i < meterValues.Length; ++i)
                entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.MeterBaselineSource,
                    "meter." + i, meterValues[i], true));
        }
        ulong[] totals;
        if ((snapshot.required & BallyClearPeriodSource.Account20016) != 0 &&
            BallyClearPeriodRules.TryParseAccountTotals(snapshot.accountData, out totals))
        {
            string[] fields = { "coinIn", "coinOut", "scoreIn", "scoreOut", "bets", "wins" };
            for (int i = 0; i < fields.Length; ++i)
                entries.Add(new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource,
                    fields[i], totals[i], true));
        }
        return entries;
    }

    // Mirrors the production commit composition against the real MeterStore API:
    // baseline batch + PeriodBill clear + audit row must share one transaction.
    private static string CommitClearSnapshot(BallyClearPeriodSnapshot snapshot, out string batchId,
        out long version)
    {
        batchId = BallyMeterStore.NewBaselineBatchId();
        version = 0L;
        string generatedBatch = batchId;
        List<BallyMeterStore.BaselineEntry> entries = BuildClearEntries(snapshot);
        if (entries.Count == 0) return "no baseline entries";
        long savedVersion = 0L;
        long now = DateTime.UtcNow.Ticks;
        bool ok = BallyMeterStore.ExecuteInTransaction(() =>
        {
            long saved;
            if (!BallyMeterStore.SaveBaselineBatchInTransaction(BallyMeterStore.MachineScope,
                generatedBatch, entries, now, out saved)) return false;
            if (!BallyMeterStore.ClearBillPeriodInTransaction()) return false;
            string detail = "scope=" + BallyMeterStore.MachineScope +
                ";sources=" + BallyClearPeriodRules.DescribeSources(snapshot.required) +
                ";batch=" + generatedBatch + ";version=" + saved;
            if (!BallyMeterStore.AddTransactionInTransaction("Clear Period", "Complete", 0L, detail))
                return false;
            savedVersion = saved;
            return true;
        });
        if (!ok) return "commit failed: " + BallyMeterStore.Status;
        version = savedVersion;
        return null;
    }

    private static void TestClearPeriodStoreBehavior()
    {
        SetupDb("clear_period_behavior");
        CheckBool("clear.db_available", BallyMeterStore.Available, true);
        var oldEntries = new List<BallyMeterStore.BaselineEntry>
        {
            new BallyMeterStore.BaselineEntry(BallyMeterStore.MeterBaselineSource, "meter.0", 10000UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.MeterBaselineSource, "meter.1", 10010UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinIn", 700UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinOut", 600UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "scoreIn", 30UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "scoreOut", 20UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "bets", 7000UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "wins", 3500UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.SessionBaselineSource, "wagered", 10000UL, true)
        };
        string oldBatch;
        long oldVersion;
        CheckBool("C1.seed_old_baseline", BallyMeterStore.SaveBaselineBatch(oldEntries, out oldBatch, out oldVersion), true);
        CheckBool("C1.seed_bill", BallyMeterStore.RecordBillAccepted(500L, 2, "seed period"), true);
        BallyMeterStore.BillSummary seededBill = BallyMeterStore.GetBillSummary();
        List<BallyMeterStore.TransactionRecord> billInBefore = BallyMeterStore.ReadTransactions("Bill In");
        int txBefore = BallyMeterStore.ReadTransactions("").Count;
        BallyClearPeriodSource all = BallyClearPeriodSource.Session |
            BallyClearPeriodSource.Meter20509 | BallyClearPeriodSource.Account20016;

        // C1: 20509 status -2 aborts; old baseline and paper period stay intact.
        int sendCalls = 0;
        string commitBatch = null;
        long commitVersion = 0L;
        var c1 = new BallyClearPeriodController(
            cmd => { sendCalls++; return true; },
            snapshot => CommitClearSnapshot(snapshot, out commitBatch, out commitVersion));
        c1.Begin(all, 1.0f, false, 0f, false, 0f);
        c1.Tick(1.25f);
        int[] failedMeter = ClearMeterPacket(12000UL);
        failedMeter[0] = -2;
        CheckBool("C1.status_minus2_reply_false",
            c1.NotifyReply(20509, 2, 1, failedMeter, 1.28f, 1.28f), false);
        CheckBool("C1.status_minus2_failed", c1.Phase == BallyClearPeriodPhase.Failed, true);
        BallyMeterStore.BaselineBatch keptMeter = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        BallyMeterStore.BaselineRecord keptMeter0 = keptMeter.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        CheckStr("C1.status_minus2_old_batch_kept", keptMeter.batchId, oldBatch);
        Check("C1.status_minus2_old_meter_kept",
            keptMeter0 != null && keptMeter0.rawValueU64 == 10000UL, "10000",
            keptMeter0 == null ? "<missing>" : keptMeter0.rawValue);
        CheckBillState("C1.status_minus2_bill_kept", seededBill, billInBefore);
        CheckEq("C1.status_minus2_no_clear_audit", BallyMeterStore.ReadTransactions("Clear Period").Count, 0);
        Check("C1.restored_12500_period_2500",
            BallyAccountingRules.Period(12500, keptMeter0 == null ? 0 : (long)keptMeter0.rawValueU64, true, true, true).Available &&
            BallyAccountingRules.Period(12500, keptMeter0 == null ? 0 : (long)keptMeter0.rawValueU64, true, true, true).value == 2500,
            "2500", keptMeter0 == null ? "<missing>" : "missing");

        // C1: 20016 timeout with valid 20509 reply fails without any DB write.
        var c1Timeout = new BallyClearPeriodController(
            cmd => true,
            snapshot => CommitClearSnapshot(snapshot, out commitBatch, out commitVersion));
        c1Timeout.Begin(all, 2.0f, false, 0f, false, 0f);
        c1Timeout.Tick(2.25f);
        CheckBool("C1.timeout_meter_reply",
            c1Timeout.NotifyReply(20509, 2, 1, ClearMeterPacket(12000UL), 2.30f, 2.30f), true);
        c1Timeout.Tick(7.01f);
        CheckBool("C1.account_timeout_failed", c1Timeout.Phase == BallyClearPeriodPhase.Failed, true);
        CheckStr("C1.timeout_old_batch_kept",
            BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource).batchId, oldBatch);
        CheckBillState("C1.timeout_bill_kept", seededBill, billInBefore);
        CheckEq("C1.timeout_no_clear_audit", BallyMeterStore.ReadTransactions("Clear Period").Count, 0);

        int[] invalidMeter = ClearMeterPacket(12000UL);
        string meterError;
        invalidMeter[3] = 4001;
        CheckBool("C3.device_age_rejected", BallyClearPeriodRules.TryValidateMeterReply(
            2, 1, invalidMeter, out meterError), false);
        invalidMeter[3] = 0;
        invalidMeter[2] = 0x1ff;
        CheckBool("C3.reserved_bits_rejected", BallyClearPeriodRules.TryValidateMeterReply(
            2, 1, invalidMeter, out meterError), false);

        // C3: partial valid mask cannot commit even though every other reply field is valid.
        var c3Partial = new BallyClearPeriodController(
            cmd => true,
            snapshot => CommitClearSnapshot(snapshot, out commitBatch, out commitVersion));
        c3Partial.Begin(all, 8.0f, false, 0f, false, 0f);
        c3Partial.Tick(8.25f);
        int[] partialMeter = ClearMeterPacket(12000UL);
        partialMeter[2] = 0x7F;
        CheckBool("C3.partial_reply_false",
            c3Partial.NotifyReply(20509, 2, 1, partialMeter, 8.30f, 8.30f), false);
        CheckBool("C3.partial_phase_failed", c3Partial.Phase == BallyClearPeriodPhase.Failed, true);
        CheckStr("C3.partial_batch_kept",
            BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource).batchId, oldBatch);
        CheckBillState("C3.partial_bill_kept", seededBill, billInBefore);

        // C2: complete snapshot commits baseline, PeriodBill clear and audit in one transaction.
        string newBatch = null;
        long newVersion = 0L;
        var c2 = new BallyClearPeriodController(
            cmd => true,
            snapshot => CommitClearSnapshot(snapshot, out newBatch, out newVersion));
        c2.Begin(all, 10.0f, false, 0f, false, 0f);
        c2.Tick(10.25f);
        CheckBool("C3.double_click_rejected", c2.Begin(all, 10.26f, false, 0f, false, 0f), false);
        CheckBool("C2.meter_reply", c2.NotifyReply(20509, 2, 1, ClearMeterPacket(12500UL), 10.30f, 10.30f), true);
        CheckBool("C2.account_reply", c2.NotifyReply(20016, 2, 1, ClearAccountPacket(), 10.31f, 10.31f), true);
        c2.Tick(10.50f);
        CheckBool("C2.hold_waits", c2.Phase == BallyClearPeriodPhase.Holding && c2.CommitCalls == 0, true);
        c2.Tick(10.52f);
        CheckBool("C2.commit_succeeded",
            c2.Phase == BallyClearPeriodPhase.Succeeded && c2.CommitCalls == 1, true);
        BallyMeterStore.BaselineBatch latestMeter = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        BallyMeterStore.BaselineRecord newMeter0 = latestMeter.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        CheckStr("C2.new_meter_batch", latestMeter.batchId, newBatch);
        Check("C2.new_baseline_version_increases", c2.CommitCalls == 1 && newVersion > oldVersion,
            ">" + oldVersion, newVersion.ToString(CultureInfo.InvariantCulture));
        Check("C2.new_meter_baseline_12500",
            latestMeter.valid && newMeter0 != null && newMeter0.rawValueU64 == 12500UL && latestMeter.entries.Count == 54,
            "valid/12500/54", latestMeter.valid + "/" + (newMeter0 == null ? "missing" : newMeter0.rawValue) + "/" + latestMeter.entries.Count);
        BallyMeterStore.BaselineBatch latestAccount = BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource);
        BallyMeterStore.BaselineRecord accountCoinIn = latestAccount.Find(BallyMeterStore.AccountBaselineSource, "coinIn");
        BallyMeterStore.BaselineRecord accountBets = latestAccount.Find(BallyMeterStore.AccountBaselineSource, "bets");
        Check("C2.new_account_baseline_totals",
            latestAccount.valid && accountCoinIn != null && accountCoinIn.rawValueU64 == 828UL &&
            accountBets != null && accountBets.rawValueU64 == 8028UL,
            "828/8028", (accountCoinIn == null ? "missing" : accountCoinIn.rawValue) + "/" +
            (accountBets == null ? "missing" : accountBets.rawValue));
        BallyMeterStore.BaselineBatch latestSession = BallyMeterStore.GetLatestBaseline(BallyMeterStore.SessionBaselineSource);
        BallyMeterStore.BaselineRecord sessionWagered = latestSession.Find(BallyMeterStore.SessionBaselineSource, "wagered");
        Check("C2.new_session_baseline",
            sessionWagered != null && sessionWagered.rawValueU64 == 12500UL &&
            latestSession.batchId == newBatch, "12500/new batch",
            (sessionWagered == null ? "missing" : sessionWagered.rawValue) + "/" + latestSession.batchId);
        BallyMeterStore.BillSummary afterClear = BallyMeterStore.GetBillSummary();
        Check("C2.master_bill_total_retained",
            afterClear.databaseAvailable && afterClear.totalCount == seededBill.totalCount &&
            afterClear.totalCents == seededBill.totalCents, seededBill.totalCount + "/" + seededBill.totalCents,
            afterClear.totalCount + "/" + afterClear.totalCents);
        CheckEq("C2.period_count_zero", afterClear.periodCount, 0);
        CheckEq("C2.period_cents_zero", afterClear.periodCents, 0);
        List<BallyMeterStore.TransactionRecord> clearRows = BallyMeterStore.ReadTransactions("Clear Period");
        CheckEq("C2.clear_audit_one_row", clearRows.Count, 1);
        Check("C2.clear_audit_detail",
            clearRows.Count == 1 && clearRows[0].result == "Complete" &&
            clearRows[0].detail.IndexOf(newBatch, StringComparison.Ordinal) >= 0 &&
            clearRows[0].detail.IndexOf("20509", StringComparison.Ordinal) >= 0 &&
            clearRows[0].detail.IndexOf("20016", StringComparison.Ordinal) >= 0,
            "Complete + batch + 20509 + 20016", clearRows.Count == 0 ? "<missing>" : clearRows[0].detail);
        CheckEq("C2.only_one_new_audit_row", BallyMeterStore.ReadTransactions("").Count, txBefore + 1);
        Check("C2.period_delta_zero_after_clear",
            BallyAccountingRules.Period(12500, 12500, true, true, true).value == 0, "0", "not zero");
        CheckEq("clear.no_prefs_writes", UnityEngine.PlayerPrefs.Writes, 0);
        CheckEq("clear.no_prefs_deletes", UnityEngine.PlayerPrefs.Deletes, 0);

        // C2: restart keeps the new baseline and PeriodBill zero; +300 becomes the new period delta.
        BallyMeterStore.CloseConnectionForTests();
        CheckBool("C2.reopen_available", BallyMeterStore.Available, true);
        BallyMeterStore.BaselineBatch restartedMeter = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        BallyMeterStore.BaselineRecord restartedMeter0 = restartedMeter.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        CheckStr("C2.restart_new_batch", restartedMeter.batchId, newBatch);
        Check("C2.restart_meter_baseline_12500",
            restartedMeter0 != null && restartedMeter0.rawValueU64 == 12500UL, "12500",
            restartedMeter0 == null ? "<missing>" : restartedMeter0.rawValue);
        BallyMeterStore.BillSummary restartedBill = BallyMeterStore.GetBillSummary();
        Check("C2.restart_master_and_period",
            restartedBill.totalCount == seededBill.totalCount && restartedBill.periodCount == 0 &&
            restartedBill.periodCents == 0, "master kept/period 0",
            restartedBill.totalCount + "/" + restartedBill.periodCount + "/" + restartedBill.periodCents);
        BallyMeasuredValue afterRestart = BallyAccountingRules.Period(12800,
            restartedMeter0 == null ? 0 : (long)restartedMeter0.rawValueU64, true, true, true);
        Check("C2.after_restart_plus_300",
            afterRestart.Available && afterRestart.value == 300, "300",
            afterRestart.Available ? afterRestart.value.ToString(CultureInfo.InvariantCulture) : afterRestart.reason);

        // C3: database failure in the shared transaction rolls back baseline, PeriodBill and audit.
        CheckBool("C3.seed_nonzero_period_again",
            BallyMeterStore.RecordBillAccepted(1000L, 1, "period again"), true);
        BallyMeterStore.BillSummary beforeFailure = BallyMeterStore.GetBillSummary();
        List<BallyMeterStore.TransactionRecord> billInBeforeFailure = BallyMeterStore.ReadTransactions("Bill In");
        List<BallyMeterStore.TransactionRecord> txBeforeFailure = BallyMeterStore.ReadTransactions("");
        int meterHistoryBefore = BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count;
        BallyMeterStore.TestFaultHook = stage =>
        {
            if (stage == "before_commit") throw new InvalidOperationException("inject:clearperiod_commit");
        };
        var c3Fail = new BallyClearPeriodController(
            cmd => true,
            snapshot => CommitClearSnapshot(snapshot, out commitBatch, out commitVersion));
        c3Fail.Begin(all, 20.0f, false, 0f, false, 0f);
        c3Fail.Tick(20.25f);
        CheckBool("C3.fail_meter_reply",
            c3Fail.NotifyReply(20509, 2, 1, ClearMeterPacket(13000UL), 20.30f, 20.30f), true);
        CheckBool("C3.fail_account_reply",
            c3Fail.NotifyReply(20016, 2, 1, ClearAccountPacket(), 20.31f, 20.31f), true);
        c3Fail.Tick(20.52f);
        string failureStatus = BallyMeterStore.Status;
        BallyMeterStore.TestFaultHook = null;
        CheckBool("C3.commit_failure_phase",
            c3Fail.Phase == BallyClearPeriodPhase.Failed && c3Fail.Message.IndexOf("inject:clearperiod_commit", StringComparison.Ordinal) >= 0,
            true);
        CheckStr("C3.failure_old_batch_kept",
            BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource).batchId, newBatch);
        CheckBool("C3.failure_status_reason",
            !string.IsNullOrEmpty(failureStatus) &&
            failureStatus.IndexOf("inject:clearperiod_commit", StringComparison.Ordinal) >= 0, true);
        BallyMeterStore.CloseConnectionForTests();
        CheckBool("C3.failure_reopen_available", BallyMeterStore.Available, true);
        CheckStr("C3.failure_latest_batch_unchanged",
            BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource).batchId, newBatch);
        CheckEq("C3.failure_meter_history_unchanged",
            BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count, meterHistoryBefore);
        CheckBillState("C3.failure_bill_kept", beforeFailure, billInBeforeFailure);
        CheckEq("C3.failure_tx_count_unchanged", BallyMeterStore.ReadTransactions("").Count, txBeforeFailure.Count);
        CheckEq("clear.final_no_prefs_writes", UnityEngine.PlayerPrefs.Writes, 0);
        CheckEq("clear.final_no_prefs_deletes", UnityEngine.PlayerPrefs.Deletes, 0);
    }

    public static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("Usage: bally-clear-period-tests <work-root>");
            return 2;
        }
        workRoot = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(workRoot);
        try
        {
            TestClearPeriodStoreBehavior();
        }
        catch (Exception e)
        {
            failures++;
            Console.WriteLine("FAIL harness exception=" + e.GetType().FullName + ": " + e.Message);
            Console.WriteLine(e.StackTrace);
        }
        finally
        {
            CloseStore();
        }
        Console.WriteLine("PASS count=" + passes + " FAIL count=" + failures);
        return failures == 0 ? 0 : 1;
    }
}
'@

$runtime = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (-not (Test-Path $Csc)) { Write-Host "Missing csc: $Csc"; exit 1 }
if (-not $runtime) { Write-Host 'Missing dotnet runtime'; exit 1 }

$program = Join-Path $work 'Program.cs'
[IO.File]::WriteAllText($program, $driver, [Text.UTF8Encoding]::new($false))
$out = Join-Path $work 'bally-clear-period-tests.dll'
$argsList = @('-nologo', '-target:exe', '-nostdlib+', '-langversion:8.0', '-define:BALLY_METER_TEST_HOOKS', ('-out:"' + $out + '"'))
$refs = @()
foreach ($candidate in (Get-ChildItem $runtime.FullName -Filter '*.dll' | ForEach-Object FullName))
{
    try { $null = [Reflection.AssemblyName]::GetAssemblyName($candidate) } catch { continue }
    $refs += $candidate
}
foreach ($r in $refs) { $argsList += ('-r:"' + $r + '"') }
$argsList += ('-r:"' + (Join-Path $Root 'Assets\Plugins\Mono.Data.Sqlite.dll') + '"')
$argsList += @(
    (Join-Path $Root 'Assets\Scripts\Game\Roulette\RouletteBallyMeterStore.cs'),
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
Copy-Item (Join-Path $Root 'Assets\Plugins\Mono.Data.Sqlite.dll') $work -Force
Copy-Item (Join-Path $Root 'Assets\Plugins\sqlite3.dll') $work -Force
$tfm = 'net' + ([version]$runtime.Name).Major + '.0'
$runtimeConfig = @{
    runtimeOptions = @{
        tfm = $tfm
        framework = @{ name = 'Microsoft.NETCore.App'; version = $runtime.Name }
    }
} | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText(($out -replace '\.dll$', '') + '.runtimeconfig.json', $runtimeConfig, [Text.UTF8Encoding]::new($false))
& dotnet $out (Join-Path $work 'data')
exit $LASTEXITCODE
