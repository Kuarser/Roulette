param(
    [string]$Root = '',
    [string]$Csc = 'C:\Program Files\dotnet\sdk\11.0.101\Roslyn\bincore\csc.dll'
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = (Get-Location).Path }
$work = Join-Path $Root '.tmp\bally-meter-store-tests'
New-Item -ItemType Directory -Force $work | Out-Null

$driver = @'
using System;
using System.Collections.Generic;
using System.Data.Common;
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

        public static void Seed(string key, string value)
        {
            values[key] = value;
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

    private static string SetupDb(string name)
    {
        CloseStore();
        string dir = Path.Combine(workRoot, "data", name);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        UnityEngine.PlayerPrefs.Reset();
        UnityEngine.Application.persistentDataPath = dir.Replace('\\', '/');
        return Path.Combine(dir, "bally_meter.db");
    }

    private static long RawScalar(string dbPath, string sql, params object[] args)
    {
        using (SqliteConnection c = new SqliteConnection("data source=" + dbPath))
        {
            c.Open();
            using (SqliteCommand cmd = c.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; ++i) cmd.Parameters.AddWithValue("@p" + i, args[i]);
                object value = cmd.ExecuteScalar();
                if (value == null || value == DBNull.Value) return -1;
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
        }
    }

    private static void ExecuteRawCommand(SqliteConnection conn, string sql, params object[] args)
    {
        using (SqliteCommand cmd = conn.CreateCommand())
        {
            cmd.CommandText = sql;
            for (int i = 0; i < args.Length; ++i) cmd.Parameters.AddWithValue("@p" + i, args[i]);
            cmd.ExecuteNonQuery();
        }
    }

    private static string DescribeSummary(BallyMeterStore.BillSummary s)
    {
        return "available=" + s.databaseAvailable + ",totalCount=" + s.totalCount +
            ",periodCount=" + s.periodCount + ",totalCents=" + s.totalCents +
            ",periodCents=" + s.periodCents + ",denoms=" + s.denoms.Count +
            ",status=" + s.status;
    }

    private static void CheckBillState(string prefix, BallyMeterStore.BillSummary expected,
        List<BallyMeterStore.TransactionRecord> expectedTransactions)
    {
        BallyMeterStore.BillSummary actual = BallyMeterStore.GetBillSummary();
        Check(prefix + ".available", actual.databaseAvailable, "True", DescribeSummary(actual));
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

    private static void TestRawSqlProbe()
    {
        string db = Path.Combine(workRoot, "sql_probe.db");
        if (File.Exists(db)) File.Delete(db);
        using (SqliteConnection connection = new SqliteConnection("data source=" + db))
        {
            connection.Open();
            ExecuteRawCommand(connection, "CREATE TABLE probe(value INTEGER NOT NULL, label TEXT NOT NULL)");

            ExecuteRawCommand(connection, "BEGIN IMMEDIATE");
            ExecuteRawCommand(connection, "INSERT INTO probe(value,label) VALUES(@p0,@p1)", 11L, "commit");
            ExecuteRawCommand(connection, "COMMIT");
            using (SqliteCommand cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM probe";
                long count = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                CheckEq("P0.raw_begin_immediate_commit_rows", count, 1);
            }

            ExecuteRawCommand(connection, "BEGIN IMMEDIATE");
            ExecuteRawCommand(connection, "INSERT INTO probe(value,label) VALUES(@p0,@p1)", 22L, "rollback");
            ExecuteRawCommand(connection, "ROLLBACK");
            using (SqliteCommand cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM probe";
                long count = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                CheckEq("P0.raw_begin_immediate_rollback_rows", count, 1);
            }

            try
            {
                using (SqliteTransaction tx = connection.BeginTransaction())
                {
                    ExecuteRawCommand(connection, "INSERT INTO probe(value,label) VALUES(@p0,@p1)", 33L, "sqlite-tx");
                    tx.Commit();
                }
                Console.WriteLine("PROBE SqliteTransaction.Commit=SUPPORTED");
            }
            catch (Exception e)
            {
                Console.WriteLine("PROBE SqliteTransaction.Commit=FAILED " + e.GetType().FullName + ": " + e.Message);
            }

            try
            {
                using (DbTransaction tx = connection.BeginTransaction())
                {
                    using (SqliteCommand cmd = connection.CreateCommand())
                    {
                        cmd.Transaction = (SqliteTransaction)tx;
                        cmd.CommandText = "INSERT INTO probe(value,label) VALUES(@p0,@p1)";
                        cmd.Parameters.AddWithValue("@p0", 44L);
                        cmd.Parameters.AddWithValue("@p1", "db-tx");
                        cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                }
                Console.WriteLine("PROBE DbTransaction.Commit=SUPPORTED");
            }
            catch (Exception e)
            {
                Console.WriteLine("PROBE DbTransaction.Commit=FAILED " + e.GetType().FullName + ": " + e.Message);
            }
        }
    }

    private static void TestB2RecordBill()
    {
        SetupDb("B2");
        CheckBool("B2.store_available", BallyMeterStore.Available, true);

        CheckBool("B2.first_record_true", BallyMeterStore.RecordBillAccepted(500L, 3, "batch A"), true);
        CheckBool("B2.denom_x_count_tx_true", BallyMeterStore.RecordBillAccepted(1000L, 2, "batch B"), true);

        BallyMeterStore.BillSummary summary = BallyMeterStore.GetBillSummary();
        CheckBool("B2.summary_available", summary.databaseAvailable, true);
        CheckEq("B2.total_count", summary.totalCount, 5);
        CheckEq("B2.period_count", summary.periodCount, 5);
        CheckEq("B2.total_cents", summary.totalCents, 3500);
        CheckEq("B2.period_cents", summary.periodCents, 3500);
        CheckEq("B2.denom_rows", summary.denoms.Count, 2);
        if (summary.denoms.Count >= 2)
        {
            CheckEq("B2.denom500.cents", summary.denoms[0].denomCents, 500);
            CheckEq("B2.denom500.count", summary.denoms[0].totalCount, 3);
            CheckEq("B2.denom500.period", summary.denoms[0].periodCount, 3);
            CheckEq("B2.denom1000.cents", summary.denoms[1].denomCents, 1000);
            CheckEq("B2.denom1000.count", summary.denoms[1].totalCount, 2);
            CheckEq("B2.denom1000.period", summary.denoms[1].periodCount, 2);
        }
        List<BallyMeterStore.TransactionRecord> rows = BallyMeterStore.ReadTransactions("Bill In");
        CheckEq("B2.tx_rows_per_acceptance", rows.Count, 2);
        if (rows.Count >= 2)
        {
            CheckStr("B2.tx_newest.kind", rows[0].kind, "Bill In");
            CheckStr("B2.tx_newest.result", rows[0].result, "Complete");
            CheckEq("B2.tx_newest.amount", rows[0].amountCents, 2000);
            CheckStr("B2.tx_newest.detail", rows[0].detail, "batch B");
            CheckEq("B2.tx_previous.amount", rows[1].amountCents, 1500);
            CheckEq("B2.tx_previous.amount_denom_times_count", rows[1].amountCents, 500L * 3L);
        }

        BallyMeterStore.BillSummary beforeInvalid = BallyMeterStore.GetBillSummary();
        int txBeforeInvalid = BallyMeterStore.ReadTransactions("Bill In").Count;
        CheckBool("B2.invalid_zero_denom_false", BallyMeterStore.RecordBillAccepted(0L, 1, "bad"), false);
        CheckBool("B2.invalid_zero_count_false", BallyMeterStore.RecordBillAccepted(500L, 0, "bad"), false);
        BallyMeterStore.BillSummary afterInvalid = BallyMeterStore.GetBillSummary();
        CheckEq("B2.invalid_unique_tx_rows", BallyMeterStore.ReadTransactions("Bill In").Count, txBeforeInvalid);
        CheckEq("B2.invalid_total_count_unchanged", afterInvalid.totalCount, beforeInvalid.totalCount);
        CheckEq("B2.invalid_total_cents_unchanged", afterInvalid.totalCents, beforeInvalid.totalCents);
    }

    private static void TestB1RollbackAtEachCheckpoint()
    {
        string[] checkpoints = { "after_totals", "after_denom", "before_commit" };
        for (int i = 0; i < checkpoints.Length; ++i)
        {
            string checkpoint = checkpoints[i];
            SetupDb("B1_" + checkpoint);
            CheckBool("B1." + checkpoint + ".seed_ok", BallyMeterStore.RecordBillAccepted(500L, 2, "seed"), true);
            BallyMeterStore.BillSummary beforeSummary = BallyMeterStore.GetBillSummary();
            List<BallyMeterStore.TransactionRecord> beforeTransactions = BallyMeterStore.ReadTransactions("Bill In");
            CheckEq("B1." + checkpoint + ".before_tx_rows", beforeTransactions.Count, 1);

            BallyMeterStore.TestFaultHook = stage =>
            {
                if (stage == checkpoint) throw new InvalidOperationException("inject:" + checkpoint);
            };
            bool recorded = BallyMeterStore.RecordBillAccepted(1000L, 3, "must rollback");
            string failureStatus = BallyMeterStore.Status;
            BallyMeterStore.TestFaultHook = null;
            CheckBool("B1." + checkpoint + ".returns_false", recorded, false);
            Check("B1." + checkpoint + ".status_has_reason",
                failureStatus != null && failureStatus.IndexOf("inject:" + checkpoint, StringComparison.Ordinal) >= 0,
                "contains inject:" + checkpoint, failureStatus);
            Check("B1." + checkpoint + ".status_identifies_phase",
                failureStatus != null && (failureStatus.IndexOf("transaction error", StringComparison.Ordinal) >= 0 ||
                    failureStatus.IndexOf("commit failed", StringComparison.Ordinal) >= 0),
                "transaction error or commit failed", failureStatus);

            BallyMeterStore.CloseConnectionForTests();
            CheckBool("B1." + checkpoint + ".reopened_available", BallyMeterStore.Available, true);
            CheckBillState("B1." + checkpoint + ".after_reopen", beforeSummary, beforeTransactions);
        }
    }

    private static void TestClearPeriodAndOuterTransaction()
    {
        SetupDb("clear");
        CheckBool("clear.seed1", BallyMeterStore.RecordBillAccepted(500L, 2, "seed1"), true);
        CheckBool("clear.seed2", BallyMeterStore.RecordBillAccepted(1000L, 1, "seed2"), true);

        BallyMeterStore.BillSummary before = BallyMeterStore.GetBillSummary();
        CheckBool("clear.standalone_true", BallyMeterStore.ClearBillPeriod(), true);
        BallyMeterStore.BillSummary after = BallyMeterStore.GetBillSummary();
        CheckEq("clear.master_total_count_retained", after.totalCount, before.totalCount);
        CheckEq("clear.master_total_cents_retained", after.totalCents, before.totalCents);
        CheckEq("clear.period_count_zero", after.periodCount, 0);
        CheckEq("clear.period_cents_zero", after.periodCents, 0);
        for (int i = 0; i < after.denoms.Count; ++i)
            CheckEq("clear.denom[" + i + "].period_zero", after.denoms[i].periodCount, 0);
        for (int i = 0; i < after.denoms.Count; ++i)
            CheckEq("clear.denom[" + i + "].total_retained", after.denoms[i].totalCount, before.denoms[i].totalCount);

        CheckBool("clear.seed_after_clear", BallyMeterStore.RecordBillAccepted(500L, 1, "after"), true);
        BallyMeterStore.BillSummary afterClearNew = BallyMeterStore.GetBillSummary();
        CheckEq("clear.new_period_count", afterClearNew.periodCount, 1);
        CheckEq("clear.new_period_cents", afterClearNew.periodCents, 500);
        CheckEq("clear.new_total_count", afterClearNew.totalCount, 4);
        CheckEq("clear.new_total_cents", afterClearNew.totalCents, 2500);

        CheckBool("clear.scoped_only", BallyMeterStore.ExecuteInTransaction(() =>
            BallyMeterStore.ClearBillPeriodInTransaction("board/other")), true);
        CheckEq("clear.other_does_not_touch_machine", BallyMeterStore.GetBillSummary().periodCount, 1);
        BallyMeterStore.BillSummary beforeOutside = BallyMeterStore.GetBillSummary();
        int txBeforeOutside = BallyMeterStore.ReadTransactions("").Count;
        CheckBool("clear.inner_outside_transaction_false", BallyMeterStore.ClearBillPeriodInTransaction(), false);
        Check("clear.inner_outside_status", BallyMeterStore.Status.IndexOf("no active transaction", StringComparison.Ordinal) >= 0,
            "no active transaction", BallyMeterStore.Status);
        CheckBool("clear.add_tx_outside_transaction_false",
            BallyMeterStore.AddTransactionInTransaction("Clear Period", "Complete", 0L, "bad"), false);
        CheckEq("clear.outside_tx_rows_unchanged", BallyMeterStore.ReadTransactions("").Count, txBeforeOutside);
        BallyMeterStore.BillSummary afterOutside = BallyMeterStore.GetBillSummary();
        CheckEq("clear.outside_period_count_unchanged", afterOutside.periodCount, beforeOutside.periodCount);
        CheckEq("clear.outside_period_cents_unchanged", afterOutside.periodCents, beforeOutside.periodCents);

        string batchId = BallyMeterStore.NewBaselineBatchId();
        List<BallyMeterStore.BaselineEntry> entries = new List<BallyMeterStore.BaselineEntry>
        {
            new BallyMeterStore.BaselineEntry(BallyMeterStore.MeterBaselineSource, "meter.0", ulong.MaxValue, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinIn", 12345678901234567890UL, true)
        };
        long version = 0L;
        bool composed = BallyMeterStore.ExecuteInTransaction(() =>
            BallyMeterStore.SaveBaselineBatchInTransaction(BallyMeterStore.MachineScope, batchId, entries,
                DateTime.UtcNow.Ticks, out version) &&
            BallyMeterStore.ClearBillPeriodInTransaction() &&
            BallyMeterStore.AddTransactionInTransaction("Clear Period", "Complete", 0L, "composed"));
        CheckBool("outer.compose_commit_true", composed, true);
        BallyMeterStore.BillSummary composedSummary = BallyMeterStore.GetBillSummary();
        CheckEq("outer.period_count_zero", composedSummary.periodCount, 0);
        CheckEq("outer.period_cents_zero", composedSummary.periodCents, 0);
        CheckEq("outer.total_count_retained", composedSummary.totalCount, afterClearNew.totalCount);
        CheckEq("outer.total_cents_retained", composedSummary.totalCents, afterClearNew.totalCents);
        BallyMeterStore.BaselineBatch composedBatch = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        CheckBool("outer.baseline_found", composedBatch.found, true);
        CheckStr("outer.baseline_batch_id", composedBatch.batchId, batchId);
        CheckEq("outer.baseline_version", composedBatch.version, version);
        CheckBool("outer.baseline_batch_valid", composedBatch.valid, true);
        BallyMeterStore.BaselineRecord maxRecord = composedBatch.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        Check("outer.baseline_ulong_max_roundtrip",
            maxRecord != null && maxRecord.rawValueParsed && maxRecord.rawValueU64 == ulong.MaxValue && maxRecord.valid,
            ulong.MaxValue.ToString(CultureInfo.InvariantCulture),
            maxRecord == null ? "<missing>" : maxRecord.rawValue);
        List<BallyMeterStore.TransactionRecord> clearRows = BallyMeterStore.ReadTransactions("Clear Period");
        CheckEq("outer.clear_audit_one_row", clearRows.Count, 1);
        if (clearRows.Count > 0) CheckStr("outer.clear_audit_detail", clearRows[0].detail, "composed");

        // Make the period non-zero again, then fail the whole composed operation before commit.
        CheckBool("outer.seed_nonzero_period", BallyMeterStore.RecordBillAccepted(500L, 2, "nonzero period"), true);
        BallyMeterStore.BillSummary beforeRollback = BallyMeterStore.GetBillSummary();
        List<BallyMeterStore.TransactionRecord> txBeforeRollback = BallyMeterStore.ReadTransactions("Bill In");
        int allTxBeforeRollback = BallyMeterStore.ReadTransactions("").Count;
        int historyBeforeRollback = BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count;
        long versionBeforeRollback = composedBatch.version;
        string batch2 = BallyMeterStore.NewBaselineBatchId();
        BallyMeterStore.TestFaultHook = stage =>
        {
            if (stage == "before_commit") throw new InvalidOperationException("inject:before_commit");
        };
        long version2 = 0L;
        bool composedFail = BallyMeterStore.ExecuteInTransaction(() =>
            BallyMeterStore.SaveBaselineBatchInTransaction(BallyMeterStore.MachineScope, batch2, entries,
                DateTime.UtcNow.Ticks, out version2) &&
            BallyMeterStore.ClearBillPeriodInTransaction() &&
            BallyMeterStore.AddTransactionInTransaction("Clear Period", "Complete", 0L, "must rollback"));
        string outerFailStatus = BallyMeterStore.Status;
        BallyMeterStore.TestFaultHook = null;
        CheckBool("outer.failure_returns_false", composedFail, false);
        Check("outer.failure_status_reason", outerFailStatus.IndexOf("inject:before_commit", StringComparison.Ordinal) >= 0,
            "inject:before_commit", outerFailStatus);
        BallyMeterStore.CloseConnectionForTests();
        CheckBool("outer.reopen_available", BallyMeterStore.Available, true);
        CheckBillState("outer.rollback_bills", beforeRollback, txBeforeRollback);
        CheckEq("outer.rollback_all_tx_rows", BallyMeterStore.ReadTransactions("").Count, allTxBeforeRollback);
        CheckEq("outer.rollback_no_extra_clear_audit", BallyMeterStore.ReadTransactions("Clear Period").Count, 1);
        CheckEq("outer.rollback_baseline_history_count",
            BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count, historyBeforeRollback);
        BallyMeterStore.BaselineBatch latestAfterRollback = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        CheckStr("outer.rollback_latest_batch", latestAfterRollback.batchId, batchId);
        CheckEq("outer.rollback_latest_version", latestAfterRollback.version, versionBeforeRollback);

        // Public ClearBillPeriod refuses to nest inside an outer transaction.
        BallyMeterStore.BillSummary beforeNested = BallyMeterStore.GetBillSummary();
        string nestedStatus = "";
        bool nestedOk = BallyMeterStore.ExecuteInTransaction(() =>
        {
            bool nestedResult = BallyMeterStore.ClearBillPeriod();
            nestedStatus = BallyMeterStore.Status;
            if (nestedResult) return true;
            return false;
        });
        CheckBool("nested.public_clear_not_executed", nestedOk, false);
        Check("nested.status_reports_nesting",
            nestedStatus.IndexOf("nested transaction is not allowed", StringComparison.Ordinal) >= 0,
            "nested transaction is not allowed", nestedStatus);
        BallyMeterStore.BillSummary afterNested = BallyMeterStore.GetBillSummary();
        CheckEq("nested.period_count_unchanged", afterNested.periodCount, beforeNested.periodCount);
        CheckEq("nested.period_cents_unchanged", afterNested.periodCents, beforeNested.periodCents);

        // Standalone Clear PeriodBill rollback at both internal update checkpoints and before commit.
        string[] clearCheckpoints = { "clear_after_totals", "clear_after_denom", "before_commit" };
        for (int i = 0; i < clearCheckpoints.Length; ++i)
        {
            string checkpoint = clearCheckpoints[i];
            SetupDb("clear_fail_" + checkpoint);
            CheckBool("clearrollback." + checkpoint + ".seed", BallyMeterStore.RecordBillAccepted(500L, 2, "seed"), true);
            BallyMeterStore.BillSummary expectedSummary = BallyMeterStore.GetBillSummary();
            List<BallyMeterStore.TransactionRecord> expectedTransactions = BallyMeterStore.ReadTransactions("Bill In");
            BallyMeterStore.TestFaultHook = stage =>
            {
                if (stage == checkpoint) throw new InvalidOperationException("inject:" + checkpoint);
            };
            bool cleared = BallyMeterStore.ClearBillPeriod();
            string status = BallyMeterStore.Status;
            BallyMeterStore.TestFaultHook = null;
            CheckBool("clearrollback." + checkpoint + ".false", cleared, false);
            Check("clearrollback." + checkpoint + ".status",
                status.IndexOf("inject:" + checkpoint, StringComparison.Ordinal) >= 0,
                "inject:" + checkpoint, status);
            BallyMeterStore.CloseConnectionForTests();
            CheckBool("clearrollback." + checkpoint + ".reopened", BallyMeterStore.Available, true);
            CheckBillState("clearrollback." + checkpoint + ".after_reopen", expectedSummary, expectedTransactions);
        }
    }

    private static void TestB3Migration()
    {
        string dbPath = SetupDb("B3_main");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.meter.0", "18446744073709551615");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.meter.1", "9223372036854775808");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.meter.5", "42");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.account.coinIn", "100");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.account.coinOut", "80");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.account.bets", "1000");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.board.credit", "123");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.board.rounds", "7");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.session.credit", "100");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.session.wageredCents", "1000");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.session.returnedCents", "800");

        CheckBool("B3.available_after_first_init", BallyMeterStore.Available, true);
        CheckBool("B3.marker_saved", BallyMeterStore.HasMigrationMarker(BallyMeterStore.LegacyBaselineMigrationId), true);
        BallyMeterStore.BaselineBatch meterBatch = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        CheckBool("B3.meter_batch_found", meterBatch.found, true);
        CheckStr("B3.meter_batch_id", meterBatch.batchId, BallyMeterStore.LegacyBaselineBatchId);
        Check("B3.meter_batch_version_positive", meterBatch.version > 0, ">0", meterBatch.version.ToString(CultureInfo.InvariantCulture));
        Check("B3.meter_batch_time_positive", meterBatch.recordedUtcTicks > 0, ">0", meterBatch.recordedUtcTicks.ToString(CultureInfo.InvariantCulture));
        CheckBool("B3.meter_batch_valid", meterBatch.valid, true);
        CheckEq("B3.meter_batch_entries", meterBatch.entries.Count, 11);
        BallyMeterStore.BaselineRecord maxRecord = meterBatch.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        Check("B3.ulong_max_lossless",
            maxRecord != null && maxRecord.valid && maxRecord.rawValueParsed &&
            maxRecord.rawValueU64 == ulong.MaxValue && maxRecord.rawValue == "18446744073709551615",
            "18446744073709551615", maxRecord == null ? "<missing>" : maxRecord.rawValue);
        BallyMeterStore.BaselineRecord highRecord = meterBatch.Find(BallyMeterStore.MeterBaselineSource, "meter.1");
        Check("B3.above_signed_max_lossless",
            highRecord != null && highRecord.valid && highRecord.rawValueParsed &&
            highRecord.rawValueU64 == 9223372036854775808UL && highRecord.rawValue == "9223372036854775808",
            "9223372036854775808", highRecord == null ? "<missing>" : highRecord.rawValue);
        BallyMeterStore.BaselineRecord accountRecord = meterBatch.Find(BallyMeterStore.AccountBaselineSource, "coinIn");
        Check("B3.source_migrated", accountRecord != null && accountRecord.valid && accountRecord.rawValueU64 == 100UL,
            "100", accountRecord == null ? "<missing>" : accountRecord.rawValue);
        CheckEq("B3.meter_history_rows", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count, 3);
        CheckEq("B3.account_history_rows", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.AccountBaselineSource).Count, 3);
        CheckEq("B3.board_history_rows", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.BoardBaselineSource).Count, 2);
        CheckEq("B3.session_history_rows", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.SessionBaselineSource).Count, 3);

        CheckEq("B3.no_prefs_writes", UnityEngine.PlayerPrefs.Writes, 0);
        CheckEq("B3.no_prefs_deletes", UnityEngine.PlayerPrefs.Deletes, 0);
        CheckStr("B3.prefs_original_meter0_retained",
            UnityEngine.PlayerPrefs.GetString("CabinetBally.Base.meter.0", ""), "18446744073709551615");
        CheckStr("B3.prefs_original_meter1_retained",
            UnityEngine.PlayerPrefs.GetString("CabinetBally.Base.meter.1", ""), "9223372036854775808");

        long rowsBeforeRestart = RawScalar(dbPath, "SELECT COUNT(*) FROM bally_meter_baselines");
        long markersBeforeRestart = RawScalar(dbPath, "SELECT COUNT(*) FROM bally_migrations WHERE migration_id=@p0",
            BallyMeterStore.LegacyBaselineMigrationId);
        CheckEq("B3.raw_baseline_rows_first_start", rowsBeforeRestart, 11);
        CheckEq("B3.raw_marker_rows_first_start", markersBeforeRestart, 1);
        long versionBeforeRestart = meterBatch.version;
        BallyMeterStore.CloseConnectionForTests();
        CheckBool("B3.second_start_available", BallyMeterStore.Available, true);
        BallyMeterStore.BaselineBatch meterBatchRestart = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
        CheckEq("B3.restart_version_unchanged", meterBatchRestart.version, versionBeforeRestart);
        CheckEq("B3.restart_history_not_duplicated",
            BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count, 3);
        CheckEq("B3.restart_raw_baseline_rows", RawScalar(dbPath, "SELECT COUNT(*) FROM bally_meter_baselines"), 11);
        CheckEq("B3.restart_raw_marker_rows",
            RawScalar(dbPath, "SELECT COUNT(*) FROM bally_migrations WHERE migration_id=@p0",
            BallyMeterStore.LegacyBaselineMigrationId), 1);
        BallyMeterStore.BaselineRecord maxAfterRestart = meterBatchRestart.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        Check("B3.old_data_readable_after_restart",
            maxAfterRestart != null && maxAfterRestart.rawValueParsed && maxAfterRestart.rawValueU64 == ulong.MaxValue,
            ulong.MaxValue.ToString(CultureInfo.InvariantCulture),
            maxAfterRestart == null ? "<missing>" : maxAfterRestart.rawValue);
        CheckStr("B3.prefs_still_readable_after_restart",
            UnityEngine.PlayerPrefs.GetString("CabinetBally.Base.session.wageredCents", ""), "1000");

        // Once the marker exists, legacy keys are no longer a data source.
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.meter.2", "999");
        BallyMeterStore.CloseConnectionForTests();
        CheckBool("B3.third_start_available", BallyMeterStore.Available, true);
        CheckEq("B3.no_new_import_after_marker",
            BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count, 3);
        Check("B3.post_marker_pref_ignored",
            BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource).Find(
                BallyMeterStore.MeterBaselineSource, "meter.2") == null,
            "missing meter.2", "unexpected migrated meter.2");

        // Malformed legacy text is preserved as an invalid record instead of being overwritten.
        SetupDb("B3_invalid_legacy");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.meter.0", "777");
        UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.board.wager", "not-a-number");
        CheckBool("B3.invalid_legacy_available", BallyMeterStore.Available, true);
        BallyMeterStore.BaselineBatch invalidBatch = BallyMeterStore.GetLatestBaseline(BallyMeterStore.BoardBaselineSource);
        CheckBool("B3.invalid_legacy_batch_found", invalidBatch.found, true);
        BallyMeterStore.BaselineRecord invalidRecord = invalidBatch.Find(BallyMeterStore.BoardBaselineSource, "wager");
        Check("B3.invalid_legacy_raw_preserved",
            invalidRecord != null && !invalidRecord.valid && !invalidRecord.rawValueParsed && invalidRecord.rawValue == "not-a-number",
            "valid=false,raw=not-a-number", invalidRecord == null ? "<missing>" : "valid=" + invalidRecord.valid + ",raw=" + invalidRecord.rawValue);
        CheckBool("B3.invalid_legacy_batch_valid_false", invalidBatch.valid, false);
        BallyMeterStore.BaselineRecord validMeter = invalidBatch.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
        Check("B3.invalid_legacy_other_row_still_valid",
            validMeter != null && validMeter.valid && validMeter.rawValueU64 == 777UL,
            "777", validMeter == null ? "<missing>" : validMeter.rawValue);
        CheckEq("B3.invalid_legacy_no_prefs_writes", UnityEngine.PlayerPrefs.Writes, 0);

        // Failed migration leaves no rows and no marker, and retries on restart.
        string[] migrationCheckpoints = { "after_migration_rows", "before_commit" };
        for (int i = 0; i < migrationCheckpoints.Length; ++i)
        {
            string checkpoint = migrationCheckpoints[i];
            string retryDb = SetupDb("B3_retry_" + checkpoint);
            UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.meter.0", "888");
            UnityEngine.PlayerPrefs.Seed("CabinetBally.Base.session.credit", "123");
            BallyMeterStore.TestFaultHook = stage =>
            {
                if (stage == checkpoint) throw new InvalidOperationException("inject:" + checkpoint);
            };
            bool firstAvailable = BallyMeterStore.Available;
            string failureStatus = BallyMeterStore.Status;
            BallyMeterStore.TestFaultHook = null;
            CheckBool("B3retry." + checkpoint + ".first_start_fails_closed", firstAvailable, false);
            Check("B3retry." + checkpoint + ".status_reason",
                failureStatus.IndexOf("inject:" + checkpoint, StringComparison.Ordinal) >= 0 &&
                failureStatus.IndexOf("migration failed", StringComparison.Ordinal) >= 0,
                "migration failed + inject:" + checkpoint, failureStatus);
            CheckEq("B3retry." + checkpoint + ".no_partial_baseline_rows",
                RawScalar(retryDb, "SELECT COUNT(*) FROM bally_meter_baselines"), 0);
            CheckEq("B3retry." + checkpoint + ".no_marker_rows",
                RawScalar(retryDb, "SELECT COUNT(*) FROM bally_migrations"), 0);
            CheckEq("B3retry." + checkpoint + ".prefs_writes",
                UnityEngine.PlayerPrefs.Writes, 0);
            CheckEq("B3retry." + checkpoint + ".prefs_deletes",
                UnityEngine.PlayerPrefs.Deletes, 0);
            CheckStr("B3retry." + checkpoint + ".prefs_original_kept",
                UnityEngine.PlayerPrefs.GetString("CabinetBally.Base.meter.0", ""), "888");
            CheckBool("B3retry." + checkpoint + ".summary_unavailable",
                BallyMeterStore.GetBillSummary().databaseAvailable, false);

            BallyMeterStore.CloseConnectionForTests();
            CheckBool("B3retry." + checkpoint + ".retry_available", BallyMeterStore.Available, true);
            BallyMeterStore.BaselineBatch retryBatch = BallyMeterStore.GetLatestBaseline(BallyMeterStore.MeterBaselineSource);
            CheckBool("B3retry." + checkpoint + ".retry_baseline_found", retryBatch.found, true);
            BallyMeterStore.BaselineRecord retryRecord = retryBatch.Find(BallyMeterStore.MeterBaselineSource, "meter.0");
            Check("B3retry." + checkpoint + ".retry_value",
                retryRecord != null && retryRecord.rawValueU64 == 888UL, "888",
                retryRecord == null ? "<missing>" : retryRecord.rawValue);
            CheckEq("B3retry." + checkpoint + ".retry_baseline_rows",
                RawScalar(retryDb, "SELECT COUNT(*) FROM bally_meter_baselines"), 2);
            CheckEq("B3retry." + checkpoint + ".retry_marker_rows",
                RawScalar(retryDb, "SELECT COUNT(*) FROM bally_migrations"), 1);
            BallyMeterStore.CloseConnectionForTests();
            CheckBool("B3retry." + checkpoint + ".third_start_available", BallyMeterStore.Available, true);
            CheckEq("B3retry." + checkpoint + ".third_start_rows_unchanged",
                RawScalar(retryDb, "SELECT COUNT(*) FROM bally_meter_baselines"), 2);
            CheckEq("B3retry." + checkpoint + ".third_start_marker_unchanged",
                RawScalar(retryDb, "SELECT COUNT(*) FROM bally_migrations"), 1);
            CheckEq("B3retry." + checkpoint + ".prefs_still_untouched_writes",
                UnityEngine.PlayerPrefs.Writes, 0);
        }
    }

    private static void TestB3VersionedBaselines()
    {
        SetupDb("B3_versions");
        CheckBool("versions.available", BallyMeterStore.Available, true);
        BallyMeterStore.BaselineBatch missing = BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource);
        CheckBool("versions.no_initial_baseline", missing.found, false);
        CheckBool("versions.no_initial_baseline_invalid", missing.valid, false);

        List<BallyMeterStore.BaselineEntry> firstEntries = new List<BallyMeterStore.BaselineEntry>
        {
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinIn", ulong.MaxValue, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinOut", 9223372036854775808UL, true),
            new BallyMeterStore.BaselineEntry(BallyMeterStore.MeterBaselineSource, "meter.0", 18446744073709551614UL, true)
        };
        string batch1;
        long version1;
        CheckBool("versions.save1_true",
            BallyMeterStore.SaveBaselineBatch(firstEntries, out batch1, out version1), true);
        Check("versions.save1_version_positive", version1 > 0, ">0", version1.ToString(CultureInfo.InvariantCulture));
        Check("versions.save1_batch_generated", !string.IsNullOrEmpty(batch1), "non-empty", batch1 ?? "<null>");
        BallyMeterStore.BaselineBatch latest1 = BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource);
        CheckBool("versions.latest1_found", latest1.found, true);
        CheckBool("versions.latest1_valid", latest1.valid, true);
        CheckStr("versions.latest1_batch", latest1.batchId, batch1);
        CheckEq("versions.latest1_version", latest1.version, version1);
        CheckEq("versions.latest1_entries", latest1.entries.Count, 3);
        BallyMeterStore.BaselineRecord firstMax = latest1.Find(BallyMeterStore.AccountBaselineSource, "coinIn");
        Check("versions.latest1_ulong_max",
            firstMax != null && firstMax.valid && firstMax.rawValueParsed && firstMax.rawValueU64 == ulong.MaxValue,
            ulong.MaxValue.ToString(CultureInfo.InvariantCulture),
            firstMax == null ? "<missing>" : firstMax.rawValue);
        BallyMeterStore.BaselineRecord firstHigh = latest1.Find(BallyMeterStore.AccountBaselineSource, "coinOut");
        Check("versions.latest1_above_signed_max",
            firstHigh != null && firstHigh.valid && firstHigh.rawValueParsed && firstHigh.rawValueU64 == 9223372036854775808UL,
            "9223372036854775808", firstHigh == null ? "<missing>" : firstHigh.rawValue);
        CheckEq("versions.account_history2", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.AccountBaselineSource).Count, 2);

        List<BallyMeterStore.BaselineEntry> secondEntries = new List<BallyMeterStore.BaselineEntry>
        {
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinIn", 5UL, false)
        };
        string batch2;
        long version2;
        CheckBool("versions.save2_true",
            BallyMeterStore.SaveBaselineBatch(secondEntries, out batch2, out version2), true);
        Check("versions.save2_version_increases", version2 > version1, ">" + version1,
            version2.ToString(CultureInfo.InvariantCulture));
        BallyMeterStore.BaselineBatch latest2 = BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource);
        CheckBool("versions.latest2_found", latest2.found, true);
        CheckBool("versions.latest2_valid_false", latest2.valid, false);
        CheckStr("versions.latest2_batch", latest2.batchId, batch2);
        BallyMeterStore.BaselineRecord invalidNew = latest2.Find(BallyMeterStore.AccountBaselineSource, "coinIn");
        Check("versions.latest2_does_not_fallback",
            invalidNew != null && !invalidNew.valid && invalidNew.rawValueU64 == 5UL,
            "valid=false,raw=5",
            invalidNew == null ? "<missing>" : "valid=" + invalidNew.valid + ",raw=" + invalidNew.rawValue);
        CheckEq("versions.account_history3", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.AccountBaselineSource).Count, 3);

        List<BallyMeterStore.BaselineEntry> thirdEntries = new List<BallyMeterStore.BaselineEntry>
        {
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinIn", 7UL, true)
        };
        string batch3;
        long version3;
        CheckBool("versions.save3_true",
            BallyMeterStore.SaveBaselineBatch(thirdEntries, out batch3, out version3), true);
        Check("versions.save3_version_increases", version3 > version2, ">" + version2,
            version3.ToString(CultureInfo.InvariantCulture));
        BallyMeterStore.BaselineBatch latest3 = BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource);
        CheckBool("versions.latest3_valid", latest3.valid, true);
        CheckStr("versions.latest3_batch", latest3.batchId, batch3);
        CheckEq("versions.account_history4", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.AccountBaselineSource).Count, 4);
        CheckEq("versions.meter_history1", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.MeterBaselineSource).Count, 1);

        BallyMeterStore.CloseConnectionForTests();
        CheckBool("versions.reopen_available", BallyMeterStore.Available, true);
        BallyMeterStore.BaselineBatch latestAfterRestart = BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource);
        CheckBool("versions.restart_latest_valid", latestAfterRestart.valid, true);
        CheckStr("versions.restart_latest_batch", latestAfterRestart.batchId, batch3);
        CheckEq("versions.restart_history_kept", BallyMeterStore.ReadBaselineHistory(BallyMeterStore.AccountBaselineSource).Count, 4);
        BallyMeterStore.BaselineRecord latestAfterRestartRecord = latestAfterRestart.Find(BallyMeterStore.AccountBaselineSource, "coinIn");
        Check("versions.restart_latest_raw",
            latestAfterRestartRecord != null && latestAfterRestartRecord.rawValueU64 == 7UL,
            "7", latestAfterRestartRecord == null ? "<missing>" : latestAfterRestartRecord.rawValue);

        // A failed baseline batch rolls back both rows and version allocation.
        List<BallyMeterStore.BaselineEntry> failedEntries = new List<BallyMeterStore.BaselineEntry>
        {
            new BallyMeterStore.BaselineEntry(BallyMeterStore.AccountBaselineSource, "coinIn", 99UL, true)
        };
        BallyMeterStore.TestFaultHook = stage =>
        {
            if (stage == "after_baseline_rows") throw new InvalidOperationException("inject:baseline");
        };
        string failedBatch;
        long failedVersion;
        bool failedSave = BallyMeterStore.SaveBaselineBatch(failedEntries, out failedBatch, out failedVersion);
        string failedStatus = BallyMeterStore.Status;
        BallyMeterStore.TestFaultHook = null;
        CheckBool("versions.failed_save_false", failedSave, false);
        CheckStr("versions.failed_save_no_batch_id", failedBatch, "");
        CheckEq("versions.failed_save_no_version", failedVersion, 0);
        Check("versions.failed_save_status", failedStatus.IndexOf("inject:baseline", StringComparison.Ordinal) >= 0,
            "contains inject:baseline", failedStatus);
        BallyMeterStore.CloseConnectionForTests();
        CheckBool("versions.failed_reopen_available", BallyMeterStore.Available, true);
        CheckEq("versions.failed_history_unchanged",
            BallyMeterStore.ReadBaselineHistory(BallyMeterStore.AccountBaselineSource).Count, 4);
        CheckStr("versions.failed_latest_unchanged",
            BallyMeterStore.GetLatestBaseline(BallyMeterStore.AccountBaselineSource).batchId, batch3);
    }

    private static void TestLegacyPublicApi()
    {
        SetupDb("legacy_api");
        CheckBool("legacy.add_transaction_true",
            BallyMeterStore.AddTransaction("Cash Out", "Complete", 123L, "legacy detail"), true);
        List<BallyMeterStore.TransactionRecord> tx = BallyMeterStore.ReadTransactions("Cash Out");
        CheckEq("legacy.read_transactions_count", tx.Count, 1);
        if (tx.Count > 0)
        {
            CheckStr("legacy.tx.kind", tx[0].kind, "Cash Out");
            CheckEq("legacy.tx.amount", tx[0].amountCents, 123);
            CheckStr("legacy.tx.detail", tx[0].detail, "legacy detail");
        }
        CheckBool("legacy.add_setup_event_true", BallyMeterStore.AddSetupEvent("Complete", "setup detail"), true);
        List<BallyMeterStore.SetupEventRecord> events = BallyMeterStore.ReadSetupEvents();
        CheckEq("legacy.setup_event_count", events.Count, 1);
        if (events.Count > 0) CheckStr("legacy.setup_event_detail", events[0].detail, "setup detail");
        CheckBool("legacy.set_setting_true", BallyMeterStore.SetSetting("key", "value"), true);
        CheckStr("legacy.get_setting", BallyMeterStore.GetSetting("key", "fallback"), "value");
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
        }
        catch (Exception e)
        {
            failures++;
            Console.WriteLine("FAIL " + name + " harness exception=" + e.GetType().FullName + ": " + e.Message);
            Console.WriteLine(e.StackTrace);
        }
        finally
        {
            BallyMeterStore.TestFaultHook = null;
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("Usage: bally-meter-store-tests <work-root>");
            return 2;
        }
        workRoot = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(workRoot);
        Run("P0", TestRawSqlProbe);
        Run("B2", TestB2RecordBill);
        Run("B1", TestB1RollbackAtEachCheckpoint);
        Run("ClearPeriod", TestClearPeriodAndOuterTransaction);
        Run("B3Migration", TestB3Migration);
        Run("B3VersionedBaselines", TestB3VersionedBaselines);
        Run("LegacyApi", TestLegacyPublicApi);
        CloseStore();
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
$out = Join-Path $work 'bally-meter-store-tests.dll'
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
