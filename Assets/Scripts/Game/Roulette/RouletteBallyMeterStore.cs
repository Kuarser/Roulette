using System;
using System.Collections.Generic;
using System.Globalization;
using Mono.Data.Sqlite;
using UnityEngine;

namespace RouletteDeluxe
{
    /// <summary>
    /// Persistent local cabinet meter/accounting store. It intentionally uses a
    /// dedicated SQLite file so Page and Settings data survive app restarts and
    /// do not depend on the legacy player-record database schema.
    /// </summary>
    public static class BallyMeterStore
    {
        public sealed class BillDenom
        {
            public long denomCents;
            public long totalCount;
            public long periodCount;
        }

        public sealed class BillSummary
        {
            public bool databaseAvailable;
            public string status = "SQLite initializing";
            public long totalCount;
            public long periodCount;
            public long totalCents;
            public long periodCents;
            public readonly List<BillDenom> denoms = new List<BillDenom>();
        }

        public sealed class TransactionRecord
        {
            public long id;
            public string kind;
            public string result;
            public long amountCents;
            public string detail;
            public long utcTicks;
        }

        public sealed class SetupEventRecord
        {
            public long id;
            public string result;
            public string detail;
            public long utcTicks;
        }

        /// <summary>
        /// One field in a versioned baseline batch. Raw values are stored as
        /// canonical unsigned decimal text, never through a signed 64-bit cast.
        /// </summary>
        public sealed class BaselineEntry
        {
            public string source;
            public string field;
            public ulong rawValue;
            public bool valid;

            public BaselineEntry()
            {
                valid = true;
            }

            public BaselineEntry(string source, string field, ulong rawValue, bool valid = true)
            {
                this.source = source;
                this.field = field;
                this.rawValue = rawValue;
                this.valid = valid;
            }
        }

        public sealed class BaselineRecord
        {
            public long version;
            public string batchId;
            public string scope;
            public string source;
            public string field;
            public string rawValue;
            public ulong rawValueU64;
            public bool rawValueParsed;
            public long recordedUtcTicks;
            public bool valid;
        }

        public sealed class BaselineBatch
        {
            public bool found;
            public string scope;
            public string source;
            public string batchId;
            public long version;
            public long recordedUtcTicks;
            public bool valid;
            public string status = "SQLite initializing";
            public readonly List<BaselineRecord> entries = new List<BaselineRecord>();

            public BaselineRecord Find(string source, string field)
            {
                for (int i = 0; i < entries.Count; ++i)
                {
                    BaselineRecord record = entries[i];
                    if (record.source == source && record.field == field) return record;
                }
                return null;
            }
        }

        private sealed class LegacyBaselineRow
        {
            public string source;
            public string field;
            public string rawText;
            public bool valid;
        }

        public const string MachineScope = "machine";
        public const string MeterBaselineSource = "sbox20509";
        public const string AccountBaselineSource = "sbox20016";
        public const string BoardBaselineSource = "board";
        public const string SessionBaselineSource = "session";

        internal const string LegacyBaselineMigrationId = "legacy_playerprefs_baselines_v1";
        internal const string LegacyBaselineBatchId = "legacy-playerprefs-v1";

        private const string BillScope = MachineScope;
        private static readonly string[] SchemaStatements =
        {
            "CREATE TABLE IF NOT EXISTS bally_bill_totals(" +
                "scope TEXT PRIMARY KEY,total_count INTEGER NOT NULL DEFAULT 0," +
                "period_count INTEGER NOT NULL DEFAULT 0,total_cents INTEGER NOT NULL DEFAULT 0," +
                "period_cents INTEGER NOT NULL DEFAULT 0,updated_at INTEGER NOT NULL DEFAULT 0)",
            "CREATE TABLE IF NOT EXISTS bally_bill_denoms(" +
                "scope TEXT NOT NULL,denom_cents INTEGER NOT NULL," +
                "total_count INTEGER NOT NULL DEFAULT 0,period_count INTEGER NOT NULL DEFAULT 0," +
                "PRIMARY KEY(scope,denom_cents))",
            "CREATE TABLE IF NOT EXISTS bally_transactions(" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT,kind TEXT NOT NULL,result TEXT NOT NULL," +
                "amount_cents INTEGER NOT NULL DEFAULT 0,detail TEXT NOT NULL DEFAULT '',utc_ticks INTEGER NOT NULL)",
            "CREATE TABLE IF NOT EXISTS bally_setup_events(" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT,result TEXT NOT NULL," +
                "detail TEXT NOT NULL DEFAULT '',utc_ticks INTEGER NOT NULL)",
            "CREATE TABLE IF NOT EXISTS bally_settings(" +
                "key TEXT PRIMARY KEY,value TEXT NOT NULL,updated_at INTEGER NOT NULL)",
            "CREATE TABLE IF NOT EXISTS bally_meter_baselines(" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT,batch_id TEXT NOT NULL," +
                "scope TEXT NOT NULL DEFAULT 'machine',source TEXT NOT NULL,field TEXT NOT NULL," +
                "raw_value TEXT NOT NULL,recorded_utc_ticks INTEGER NOT NULL," +
                "valid INTEGER NOT NULL DEFAULT 1 CHECK(valid IN (0,1))," +
                "UNIQUE(scope,batch_id,source,field))",
            "CREATE TABLE IF NOT EXISTS bally_migrations(" +
                "migration_id TEXT PRIMARY KEY,applied_utc_ticks INTEGER NOT NULL," +
                "detail TEXT NOT NULL DEFAULT '')"
        };

        private static SqliteConnection connection;
        private static bool initialized;
        private static bool available;
        private static string status = "SQLite initializing";
        private static bool transactionActive;
#if BALLY_METER_TEST_HOOKS
        internal static Action<string> TestFaultHook;
#endif

        public static bool Available
        {
            get { EnsureInitialized(); return available; }
        }

        public static string Status
        {
            get { EnsureInitialized(); return status; }
        }

        private static void InvokeFault(string checkpoint)
        {
#if BALLY_METER_TEST_HOOKS
            Action<string> hook = TestFaultHook;
            if (hook != null) hook(checkpoint);
#endif
        }

        private static string ConnectionString()
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, "bally_meter.db");
#if UNITY_EDITOR
            return "data source=" + path;
#else
            return "URI=file:" + path;
#endif
        }

        private static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            transactionActive = false;
            try
            {
                connection = new SqliteConnection(ConnectionString());
                connection.Open();
                for (int i = 0; i < SchemaStatements.Length; ++i)
                    ExecuteStatement(SchemaStatements[i]);
                string migrationError;
                if (!TryMigrateLegacyBaselines(out migrationError))
                {
                    available = false;
                    status = "SQLite unavailable: baseline migration failed: " + migrationError;
                    Debug.LogWarning("[BallyMeterStore] " + status);
                    return;
                }
                available = true;
                status = "SQLite bally_meter.db";
            }
            catch (Exception e)
            {
                available = false;
                status = "SQLite unavailable: " + e.Message;
                Debug.LogWarning("[BallyMeterStore] " + status);
            }
        }

        private static void CloseConnection()
        {
            try { if (connection != null) connection.Close(); } catch { }
            try { if (connection != null) connection.Dispose(); } catch { }
            connection = null;
            transactionActive = false;
            initialized = false;
        }

#if BALLY_METER_TEST_HOOKS
        internal static void CloseConnectionForTests()
        {
            CloseConnection();
        }
#endif

        private static void Reopen(string preservedStatus)
        {
            CloseConnection();
            EnsureInitialized();
            if (!string.IsNullOrEmpty(preservedStatus)) status = preservedStatus;
        }

        private static long NowTicks()
        {
            try { return DateTime.UtcNow.Ticks; }
            catch { return 0L; }
        }

        private static SqliteCommand CreateCommand(string sql, params object[] args)
        {
            if (connection == null) throw new InvalidOperationException("SQLite connection is not open");
            SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            if (args != null)
            {
                for (int i = 0; i < args.Length; ++i)
                    cmd.Parameters.AddWithValue("@p" + i, args[i] ?? "");
            }
            return cmd;
        }

        // Low-level helpers deliberately throw. Transaction wrappers translate
        // exceptions into rollback plus a preserved failure reason.
        private static int ExecuteStatement(string sql, params object[] args)
        {
            using (SqliteCommand cmd = CreateCommand(sql, args))
                return cmd.ExecuteNonQuery();
        }

        private static object ExecuteScalarCore(string sql, params object[] args)
        {
            using (SqliteCommand cmd = CreateCommand(sql, args))
                return cmd.ExecuteScalar();
        }

        internal static bool ExecuteInTransaction(Func<bool> work)
        {
            EnsureInitialized();
            if (!available || connection == null) return false;
            return ExecuteInTransactionCore(work);
        }

        private static bool ExecuteInTransactionCore(Func<bool> work)
        {
            if (connection == null)
            {
                status = "SQLite transaction begin error: connection unavailable";
                return false;
            }
            if (transactionActive)
            {
                status = "SQLite transaction error: nested transaction is not allowed";
                return false;
            }
            if (work == null)
            {
                status = "SQLite transaction error: operation is required";
                return false;
            }
            try
            {
                // Raw SQL keeps the old Android hot-update path off the managed
                // DbTransaction.Commit implementation. All commands share one
                // connection and BEGIN IMMEDIATE acquires the write lock up front.
                ExecuteStatement("BEGIN IMMEDIATE");
                transactionActive = true;
            }
            catch (Exception e)
            {
                status = "SQLite transaction begin error: " + e.Message;
                return false;
            }

            bool bodyOk;
            try
            {
                bodyOk = work();
            }
            catch (Exception e)
            {
                RollbackAfterException(e.Message);
                return false;
            }

            if (!bodyOk)
            {
                string preserved = status;
                string rollbackError = RollbackQuietly();
                if (string.IsNullOrEmpty(preserved) || preserved == "SQLite bally_meter.db" || preserved == "SQLite initializing")
                    preserved = "SQLite transaction aborted";
                status = preserved + (rollbackError == null ? "" : "; rollback failed: " + rollbackError);
                return false;
            }

            try
            {
                InvokeFault("before_commit");
                ExecuteStatement("COMMIT");
                transactionActive = false;
                return true;
            }
            catch (Exception e)
            {
                string rollbackError = RollbackQuietly();
                status = "SQLite commit failed: " + e.Message +
                    (rollbackError == null ? "" : "; rollback failed: " + rollbackError);
                return false;
            }
        }

        private static void RollbackAfterException(string message)
        {
            string rollbackError = RollbackQuietly();
            status = "SQLite transaction error: " + message +
                (rollbackError == null ? "" : "; rollback failed: " + rollbackError);
        }

        private static string RollbackQuietly()
        {
            try
            {
                if (connection != null && transactionActive) ExecuteStatement("ROLLBACK");
                transactionActive = false;
                return null;
            }
            catch (Exception e)
            {
                transactionActive = false;
                return e.Message;
            }
        }

        private static object Scalar(string sql, params object[] args)
        {
            if (!available || connection == null) return null;
            try
            {
                using (SqliteCommand cmd = connection.CreateCommand())
                {
                    cmd.CommandText = sql;
                    for (int i = 0; i < args.Length; ++i)
                        cmd.Parameters.AddWithValue("@p" + i, args[i] ?? "");
                    return cmd.ExecuteScalar();
                }
            }
            catch (Exception e)
            {
                string error = "SQLite read error: " + e.Message;
                status = error;
                Reopen(error);
                return null;
            }
        }

        private static int NonQuery(string sql, params object[] args)
        {
            if (!available || connection == null) return 0;
            try
            {
                return ExecuteStatement(sql, args);
            }
            catch (Exception e)
            {
                string error = "SQLite write error: " + e.Message;
                status = error;
                Reopen(error);
                return 0;
            }
        }

        private static long ToLong(object value, long fallback = 0L)
        {
            if (value == null || value == DBNull.Value) return fallback;
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private static bool TryParseUnsigned(string raw, out ulong value)
        {
            value = 0UL;
            if (string.IsNullOrEmpty(raw)) return false;
            return ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static string FormatUnsigned(ulong value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static BillSummary GetBillSummary()
        {
            EnsureInitialized();
            BillSummary summary = new BillSummary();
            summary.databaseAvailable = available;
            summary.status = status;
            if (!available) return summary;
            summary.totalCount = ToLong(Scalar(
                "SELECT total_count FROM bally_bill_totals WHERE scope=@p0", BillScope));
            summary.periodCount = ToLong(Scalar(
                "SELECT period_count FROM bally_bill_totals WHERE scope=@p0", BillScope));
            summary.totalCents = ToLong(Scalar(
                "SELECT total_cents FROM bally_bill_totals WHERE scope=@p0", BillScope));
            summary.periodCents = ToLong(Scalar(
                "SELECT period_cents FROM bally_bill_totals WHERE scope=@p0", BillScope));
            try
            {
                using (SqliteCommand cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT denom_cents,total_count,period_count FROM bally_bill_denoms " +
                        "WHERE scope=@p0 ORDER BY denom_cents";
                    cmd.Parameters.AddWithValue("@p0", BillScope);
                    using (SqliteDataReader reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            summary.denoms.Add(new BillDenom
                            {
                                denomCents = reader.GetInt64(0),
                                totalCount = reader.GetInt64(1),
                                periodCount = reader.GetInt64(2)
                            });
                        }
                    }
                }
            }
            catch (Exception e)
            {
                status = "SQLite bill read error: " + e.Message;
            }
            summary.status = status;
            return summary;
        }

        /// <summary>
        /// Record a confirmed local bill acceptance. Hardware bill-validator callbacks
        /// should call this exactly once per physically accepted bill; the Bill
        /// Accounting GUI test trigger calls it only as an explicitly labelled local test.
        /// Totals, denomination counts and the Bill In transaction row commit together;
        /// a failed commit returns false and leaves Status holding the error reason.
        /// </summary>
        public static bool RecordBillAccepted(long denomCents, int count = 1, string detail = null)
        {
            EnsureInitialized();
            if (!available || denomCents <= 0 || count <= 0)
            {
                status = "SQLite bill write error: denomination and count must be positive";
                return false;
            }
            long amount;
            try { amount = checked(denomCents * (long)count); }
            catch (OverflowException)
            {
                status = "SQLite bill write error: bill amount overflow";
                return false;
            }
            long now = NowTicks();
            string detailText = detail ?? ("Denomination " + (denomCents / 100L));
            return ExecuteInTransactionCore(() =>
                RecordBillAcceptedInTransaction(denomCents, count, amount, detailText, now));
        }

        private static bool RecordBillAcceptedInTransaction(long denomCents, int count, long amount,
            string detail, long now)
        {
            ExecuteStatement(
                "INSERT OR IGNORE INTO bally_bill_totals(scope,total_count,period_count,total_cents,period_cents,updated_at) " +
                "VALUES(@p0,0,0,0,0,0)", BillScope);
            int totals = ExecuteStatement(
                "UPDATE bally_bill_totals SET total_count=total_count+@p1,period_count=period_count+@p1," +
                "total_cents=total_cents+@p2,period_cents=period_cents+@p2,updated_at=@p3 WHERE scope=@p0",
                BillScope, count, amount, now);
            if (totals != 1) throw new InvalidOperationException("bill totals update affected " + totals + " rows");
            InvokeFault("after_totals");

            ExecuteStatement(
                "INSERT OR IGNORE INTO bally_bill_denoms(scope,denom_cents,total_count,period_count) " +
                "VALUES(@p0,@p1,0,0)", BillScope, denomCents);
            int denoms = ExecuteStatement(
                "UPDATE bally_bill_denoms SET total_count=total_count+@p2,period_count=period_count+@p2 " +
                "WHERE scope=@p0 AND denom_cents=@p1", BillScope, denomCents, count);
            if (denoms != 1) throw new InvalidOperationException("bill denomination update affected " + denoms + " rows");
            InvokeFault("after_denom");

            int transaction = ExecuteStatement(
                "INSERT INTO bally_transactions(kind,result,amount_cents,detail,utc_ticks) " +
                "VALUES(@p0,@p1,@p2,@p3,@p4)", "Bill In", "Complete", amount, detail, now);
            if (transaction != 1) throw new InvalidOperationException("bill transaction insert affected " + transaction + " rows");
            InvokeFault("after_transaction");
            return true;
        }

        /// <summary>
        /// Standalone Clear PeriodBill operation. It owns one transaction and is
        /// kept for existing callers. Code that must also save baselines or clear
        /// results atomically should use ExecuteInTransaction together with
        /// ClearBillPeriodInTransaction instead.
        /// </summary>
        public static bool ClearBillPeriod()
        {
            EnsureInitialized();
            if (!available) return false;
            return ExecuteInTransactionCore(ClearBillPeriodInTransaction);
        }

        /// <summary>
        /// Clear the paper-bill period counters inside the caller's outer
        /// transaction. It never starts a nested transaction. Open the outer
        /// transaction with ExecuteInTransaction and compose baseline/audit writes
        /// in the same callback so everything commits or rolls back together.
        /// </summary>
        internal static bool ClearBillPeriodInTransaction()
        {
            return ClearBillPeriodInTransaction(BillScope);
        }

        internal static bool ClearBillPeriodInTransaction(string scope)
        {
            if (!transactionActive || connection == null || string.IsNullOrEmpty(scope))
            {
                status = "SQLite period clear error: no active transaction";
                return false;
            }
            long now = NowTicks();
            ExecuteStatement(
                "UPDATE bally_bill_totals SET period_count=0,period_cents=0,updated_at=@p0 WHERE scope=@p1",
                now, scope);
            InvokeFault("clear_after_totals");
            ExecuteStatement(
                "UPDATE bally_bill_denoms SET period_count=0 WHERE scope=@p0", scope);
            InvokeFault("clear_after_denom");
            return true;
        }

        private static bool AddTransactionInTransactionCore(string kind, string result, long amountCents,
            string detail, long now)
        {
            int inserted = ExecuteStatement(
                "INSERT INTO bally_transactions(kind,result,amount_cents,detail,utc_ticks) " +
                "VALUES(@p0,@p1,@p2,@p3,@p4)", kind, result, amountCents, detail, now);
            if (inserted != 1) throw new InvalidOperationException("transaction insert affected " + inserted + " rows");
            return true;
        }

        internal static bool AddTransactionInTransaction(string kind, string result, long amountCents, string detail)
        {
            if (!transactionActive || connection == null)
            {
                status = "SQLite transaction error: no active transaction";
                return false;
            }
            if (string.IsNullOrEmpty(kind))
            {
                status = "SQLite write error: transaction kind is required";
                return false;
            }
            return AddTransactionInTransactionCore(kind, result ?? "Complete", amountCents, detail ?? "", NowTicks());
        }

        public static bool AddTransaction(string kind, string result, long amountCents, string detail)
        {
            EnsureInitialized();
            if (!available || string.IsNullOrEmpty(kind)) return false;
            return ExecuteInTransactionCore(() =>
                AddTransactionInTransactionCore(kind, result ?? "Complete", amountCents, detail ?? "", NowTicks()));
        }

        public static List<TransactionRecord> ReadTransactions(string kind, int maxRows = 100)
        {
            EnsureInitialized();
            List<TransactionRecord> rows = new List<TransactionRecord>();
            if (!available) return rows;
            try
            {
                using (SqliteCommand cmd = connection.CreateCommand())
                {
                    cmd.CommandText = string.IsNullOrEmpty(kind)
                        ? "SELECT id,kind,result,amount_cents,detail,utc_ticks FROM bally_transactions ORDER BY id DESC LIMIT @p0"
                        : "SELECT id,kind,result,amount_cents,detail,utc_ticks FROM bally_transactions WHERE kind=@p0 ORDER BY id DESC LIMIT @p1";
                    if (string.IsNullOrEmpty(kind)) cmd.Parameters.AddWithValue("@p0", maxRows);
                    else
                    {
                        cmd.Parameters.AddWithValue("@p0", kind);
                        cmd.Parameters.AddWithValue("@p1", maxRows);
                    }
                    using (SqliteDataReader reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            rows.Add(new TransactionRecord
                            {
                                id = reader.GetInt64(0), kind = reader.GetString(1), result = reader.GetString(2),
                                amountCents = reader.GetInt64(3), detail = reader.GetString(4), utcTicks = reader.GetInt64(5)
                            });
                        }
                    }
                }
            }
            catch (Exception e) { status = "SQLite transaction read error: " + e.Message; }
            return rows;
        }

        public static bool AddSetupEvent(string result, string detail)
        {
            EnsureInitialized();
            if (!available) return false;
            return NonQuery("INSERT INTO bally_setup_events(result,detail,utc_ticks) VALUES(@p0,@p1,@p2)",
                result ?? "Game Setup Not Completed", detail ?? "", NowTicks()) > 0;
        }

        public static List<SetupEventRecord> ReadSetupEvents(int maxRows = 100)
        {
            EnsureInitialized();
            List<SetupEventRecord> rows = new List<SetupEventRecord>();
            if (!available) return rows;
            try
            {
                using (SqliteCommand cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT id,result,detail,utc_ticks FROM bally_setup_events ORDER BY id DESC LIMIT @p0";
                    cmd.Parameters.AddWithValue("@p0", maxRows);
                    using (SqliteDataReader reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                            rows.Add(new SetupEventRecord { id = reader.GetInt64(0), result = reader.GetString(1), detail = reader.GetString(2), utcTicks = reader.GetInt64(3) });
                    }
                }
            }
            catch (Exception e) { status = "SQLite setup audit read error: " + e.Message; }
            return rows;
        }

        public static string GetSetting(string key, string fallback = "")
        {
            EnsureInitialized();
            if (!available || string.IsNullOrEmpty(key)) return fallback;
            object value = Scalar("SELECT value FROM bally_settings WHERE key=@p0", key);
            if (value == null || value == DBNull.Value) return fallback;
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? fallback;
        }

        public static bool SetSetting(string key, string value)
        {
            EnsureInitialized();
            if (!available || string.IsNullOrEmpty(key)) return false;
            return NonQuery("INSERT OR REPLACE INTO bally_settings(key,value,updated_at) VALUES(@p0,@p1,@p2)",
                key, value ?? "", NowTicks()) > 0;
        }

        internal static string NewBaselineBatchId()
        {
            return Guid.NewGuid().ToString("N");
        }

        /// <summary>
        /// Save a new versioned baseline batch atomically in its own transaction.
        /// Values are raw unsigned 64-bit counters persisted as decimal text, so
        /// values above long.MaxValue survive restart without overflow.
        /// </summary>
        public static bool SaveBaselineBatch(IList<BaselineEntry> entries, out string batchId, out long version)
        {
            EnsureInitialized();
            batchId = NewBaselineBatchId();
            version = 0L;
            if (!available)
            {
                batchId = "";
                return false;
            }
            long savedVersion = 0L;
            string generatedBatch = batchId;
            bool ok = ExecuteInTransactionCore(() =>
                SaveBaselineBatchInTransaction(BillScope, generatedBatch, entries, NowTicks(), out savedVersion));
            if (ok)
            {
                version = savedVersion;
                return true;
            }
            batchId = "";
            return false;
        }

        /// <summary>
        /// Save baseline rows inside an outer transaction owned by the caller.
        /// The caller must supply a non-empty batch id and check the return value
        /// before composing any other writes in the same transaction.
        /// </summary>
        internal static bool SaveBaselineBatchInTransaction(string scope, string batchId,
            IList<BaselineEntry> entries, long now, out long version)
        {
            version = 0L;
            if (!transactionActive || connection == null)
            {
                status = "SQLite baseline save error: no active transaction";
                return false;
            }
            if (string.IsNullOrEmpty(scope) || string.IsNullOrEmpty(batchId))
            {
                status = "SQLite baseline save error: scope and batch id are required";
                return false;
            }
            if (entries == null || entries.Count == 0)
            {
                status = "SQLite baseline save error: entries are required";
                return false;
            }
            HashSet<string> unique = new HashSet<string>();
            for (int i = 0; i < entries.Count; ++i)
            {
                BaselineEntry entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.source) || string.IsNullOrEmpty(entry.field))
                {
                    status = "SQLite baseline save error: source and field are required";
                    return false;
                }
                if (!unique.Add(entry.source + "\u001f" + entry.field))
                {
                    status = "SQLite baseline save error: duplicate source/field " + entry.source + "/" + entry.field;
                    return false;
                }
            }

            long maxVersion = 0L;
            for (int i = 0; i < entries.Count; ++i)
            {
                BaselineEntry entry = entries[i];
                int inserted = ExecuteStatement(
                    "INSERT INTO bally_meter_baselines(batch_id,scope,source,field,raw_value,recorded_utc_ticks,valid) " +
                    "VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                    batchId, scope, entry.source, entry.field, FormatUnsigned(entry.rawValue),
                    now, entry.valid ? 1 : 0);
                if (inserted != 1) throw new InvalidOperationException("baseline insert affected " + inserted + " rows");
                long rowVersion = ToLong(ExecuteScalarCore("SELECT last_insert_rowid()"));
                if (rowVersion > maxVersion) maxVersion = rowVersion;
            }
            InvokeFault("after_baseline_rows");
            version = maxVersion;
            return true;
        }

        /// <summary>
        /// Read the newest baseline batch containing the requested source. Missing
        /// or invalid newer batches never fall back to older valid versions; the
        /// returned batch carries the validity flag and the reason in Status.
        /// </summary>
        public static BaselineBatch GetLatestBaseline(string source, string scope = MachineScope)
        {
            EnsureInitialized();
            BaselineBatch batch = new BaselineBatch { scope = scope, source = source };
            if (!available || connection == null || string.IsNullOrEmpty(source))
            {
                batch.status = status;
                return batch;
            }
            try
            {
                object latest = ExecuteScalarCore(
                    "SELECT batch_id FROM bally_meter_baselines WHERE scope=@p0 AND source=@p1 ORDER BY id DESC LIMIT 1",
                    scope, source);
                if (latest == null || latest == DBNull.Value)
                {
                    batch.status = "no baseline";
                    return batch;
                }
                batch.found = true;
                batch.batchId = Convert.ToString(latest, CultureInfo.InvariantCulture);
                bool allValid = true;
                using (SqliteCommand cmd = CreateCommand(
                    "SELECT id,batch_id,scope,source,field,raw_value,recorded_utc_ticks,valid FROM bally_meter_baselines " +
                    "WHERE scope=@p0 AND batch_id=@p1 ORDER BY id", scope, batch.batchId))
                using (SqliteDataReader reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        BaselineRecord record = ReadBaselineRecord(reader);
                        if (record.version > batch.version) batch.version = record.version;
                        if (record.recordedUtcTicks > batch.recordedUtcTicks) batch.recordedUtcTicks = record.recordedUtcTicks;
                        if (!record.valid || !record.rawValueParsed) allValid = false;
                        batch.entries.Add(record);
                    }
                }
                batch.valid = allValid && batch.entries.Count > 0;
                batch.status = status;
                return batch;
            }
            catch (Exception e)
            {
                batch.found = false;
                batch.valid = false;
                batch.status = "SQLite baseline read error: " + e.Message;
                status = batch.status;
                return batch;
            }
        }

        public static List<BaselineRecord> ReadBaselineHistory(string source, string scope = MachineScope)
        {
            EnsureInitialized();
            List<BaselineRecord> rows = new List<BaselineRecord>();
            if (!available || connection == null || string.IsNullOrEmpty(source)) return rows;
            try
            {
                using (SqliteCommand cmd = CreateCommand(
                    "SELECT id,batch_id,scope,source,field,raw_value,recorded_utc_ticks,valid FROM bally_meter_baselines " +
                    "WHERE scope=@p0 AND source=@p1 ORDER BY id", scope, source))
                using (SqliteDataReader reader = cmd.ExecuteReader())
                {
                    while (reader.Read()) rows.Add(ReadBaselineRecord(reader));
                }
            }
            catch (Exception e) { status = "SQLite baseline history read error: " + e.Message; }
            return rows;
        }

        private static BaselineRecord ReadBaselineRecord(SqliteDataReader reader)
        {
            BaselineRecord record = new BaselineRecord
            {
                version = reader.GetInt64(0),
                batchId = reader.GetString(1),
                scope = reader.GetString(2),
                source = reader.GetString(3),
                field = reader.GetString(4),
                rawValue = reader.GetString(5),
                recordedUtcTicks = reader.GetInt64(6),
                valid = reader.GetInt64(7) != 0
            };
            ulong parsed;
            record.rawValueParsed = TryParseUnsigned(record.rawValue, out parsed);
            record.rawValueU64 = record.rawValueParsed ? parsed : 0UL;
            return record;
        }

        internal static bool HasMigrationMarker(string migrationId)
        {
            EnsureInitialized();
            if (!available || connection == null) return false;
            try
            {
                object value = ExecuteScalarCore(
                    "SELECT 1 FROM bally_migrations WHERE migration_id=@p0 LIMIT 1", migrationId);
                return value != null && value != DBNull.Value;
            }
            catch (Exception e)
            {
                status = "SQLite migration read error: " + e.Message;
                return false;
            }
        }

        private static bool TryMigrateLegacyBaselines(out string error)
        {
            error = null;
            object marker;
            try
            {
                marker = ExecuteScalarCore(
                    "SELECT 1 FROM bally_migrations WHERE migration_id=@p0 LIMIT 1", LegacyBaselineMigrationId);
            }
            catch (Exception e)
            {
                error = "migration marker read error: " + e.Message;
                return false;
            }
            if (marker != null && marker != DBNull.Value) return true;

            List<LegacyBaselineRow> rows;
            try { rows = ReadLegacyBaselineRows(); }
            catch (Exception e)
            {
                error = "legacy baseline read error: " + e.Message;
                return false;
            }
            long now = NowTicks();
            bool ok = ExecuteInTransactionCore(() =>
            {
                int invalid = 0;
                for (int i = 0; i < rows.Count; ++i)
                {
                    LegacyBaselineRow row = rows[i];
                    int inserted = ExecuteStatement(
                        "INSERT INTO bally_meter_baselines(batch_id,scope,source,field,raw_value,recorded_utc_ticks,valid) " +
                        "VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                        LegacyBaselineBatchId, BillScope, row.source, row.field, row.rawText,
                        now, row.valid ? 1 : 0);
                    if (inserted != 1) throw new InvalidOperationException("legacy baseline insert affected " + inserted + " rows");
                    if (!row.valid) invalid++;
                }
                InvokeFault("after_migration_rows");
                int saved = ExecuteStatement(
                    "INSERT INTO bally_migrations(migration_id,applied_utc_ticks,detail) VALUES(@p0,@p1,@p2)",
                    LegacyBaselineMigrationId, now, "rows=" + rows.Count + ";invalid=" + invalid);
                if (saved != 1) throw new InvalidOperationException("migration marker insert affected " + saved + " rows");
                return true;
            });
            if (!ok)
            {
                error = status;
                return false;
            }
            return true;
        }

        private static List<LegacyBaselineRow> ReadLegacyBaselineRows()
        {
            List<LegacyBaselineRow> rows = new List<LegacyBaselineRow>();
            for (int i = 0; i < 40; ++i)
                AddLegacyBaseline(rows, MeterBaselineSource, "meter." + i, "CabinetBally.Base.meter." + i);

            string[] accountFields = { "coinIn", "coinOut", "scoreIn", "scoreOut", "bets", "wins" };
            for (int i = 0; i < accountFields.Length; ++i)
                AddLegacyBaseline(rows, AccountBaselineSource, accountFields[i], "CabinetBally.Base.account." + accountFields[i]);

            string[] boardFields =
            {
                "credit", "rounds", "winningRounds", "wager",
                "baseReturn", "unpaidWin", "finalReturn", "doubleRounds"
            };
            for (int i = 0; i < boardFields.Length; ++i)
                AddLegacyBaseline(rows, BoardBaselineSource, boardFields[i], "CabinetBally.Base.board." + boardFields[i]);

            string[] sessionFields =
            {
                "credit", "rounds", "wins", "wagered", "returned",
                "wageredCents", "returnedCents", "doubleRounds"
            };
            for (int i = 0; i < sessionFields.Length; ++i)
                AddLegacyBaseline(rows, SessionBaselineSource, sessionFields[i], "CabinetBally.Base.session." + sessionFields[i]);
            return rows;
        }

        private static void AddLegacyBaseline(List<LegacyBaselineRow> rows, string source, string field, string key)
        {
            if (!PlayerPrefs.HasKey(key)) return;
            string raw = PlayerPrefs.GetString(key, "");
            ulong parsed;
            bool valid = TryParseUnsigned(raw, out parsed);
            rows.Add(new LegacyBaselineRow
            {
                source = source,
                field = field,
                rawText = valid ? FormatUnsigned(parsed) : (raw ?? ""),
                valid = valid
            });
        }
    }
}
