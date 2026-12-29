using System;
using System.Collections.Generic;
using System.Globalization;
using Mono.Data.Sqlite;
using UnityEngine;

namespace RouletteDeluxe
{
    // Explicitly local test ledger. It uses a separate database and is never
    // read by hardware/production accounting or transaction history.
    internal static class BallyTestBillStore
    {
        private const string Scope = "test";
        private static SqliteConnection connection;
        private static bool initialized;
        private static bool available;
        private static string status = "test SQLite initializing";

        internal static string Status { get { EnsureInitialized(); return status; } }

        private static string ConnectionString()
        {
            string path = System.IO.Path.Combine(Application.persistentDataPath, "bally_meter_test.db");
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
            try
            {
                connection = new SqliteConnection(ConnectionString());
                connection.Open();
                Execute("CREATE TABLE IF NOT EXISTS bally_bill_totals(" +
                    "scope TEXT PRIMARY KEY,total_count INTEGER NOT NULL DEFAULT 0," +
                    "period_count INTEGER NOT NULL DEFAULT 0,total_cents INTEGER NOT NULL DEFAULT 0," +
                    "period_cents INTEGER NOT NULL DEFAULT 0,updated_at INTEGER NOT NULL DEFAULT 0)");
                Execute("CREATE TABLE IF NOT EXISTS bally_bill_denoms(" +
                    "scope TEXT NOT NULL,denom_cents INTEGER NOT NULL," +
                    "total_count INTEGER NOT NULL DEFAULT 0,period_count INTEGER NOT NULL DEFAULT 0," +
                    "PRIMARY KEY(scope,denom_cents))");
                Execute("CREATE TABLE IF NOT EXISTS bally_transactions(" +
                    "id INTEGER PRIMARY KEY AUTOINCREMENT,kind TEXT NOT NULL,result TEXT NOT NULL," +
                    "amount_cents INTEGER NOT NULL DEFAULT 0,detail TEXT NOT NULL DEFAULT '',utc_ticks INTEGER NOT NULL)");
                available = true;
                status = "test SQLite bally_meter_test.db";
            }
            catch (Exception e)
            {
                available = false;
                status = "test SQLite unavailable: " + e.Message;
            }
        }

        private static int Execute(string sql, params object[] args)
        {
            using (SqliteCommand cmd = connection.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; ++i)
                    cmd.Parameters.AddWithValue("@p" + i, args[i] ?? "");
                return cmd.ExecuteNonQuery();
            }
        }

        private static object Scalar(string sql, params object[] args)
        {
            using (SqliteCommand cmd = connection.CreateCommand())
            {
                cmd.CommandText = sql;
                for (int i = 0; i < args.Length; ++i)
                    cmd.Parameters.AddWithValue("@p" + i, args[i] ?? "");
                return cmd.ExecuteScalar();
            }
        }

        internal static BallyMeterStore.BillSummary GetSummary()
        {
            EnsureInitialized();
            var summary = new BallyMeterStore.BillSummary
            {
                databaseAvailable = available,
                status = status
            };
            if (!available) return summary;
            try
            {
                summary.totalCount = Convert.ToInt64(Scalar(
                    "SELECT COALESCE((SELECT total_count FROM bally_bill_totals WHERE scope=@p0),0)", Scope), CultureInfo.InvariantCulture);
                summary.periodCount = Convert.ToInt64(Scalar(
                    "SELECT COALESCE((SELECT period_count FROM bally_bill_totals WHERE scope=@p0),0)", Scope), CultureInfo.InvariantCulture);
                summary.totalCents = Convert.ToInt64(Scalar(
                    "SELECT COALESCE((SELECT total_cents FROM bally_bill_totals WHERE scope=@p0),0)", Scope), CultureInfo.InvariantCulture);
                summary.periodCents = Convert.ToInt64(Scalar(
                    "SELECT COALESCE((SELECT period_cents FROM bally_bill_totals WHERE scope=@p0),0)", Scope), CultureInfo.InvariantCulture);
                using (SqliteCommand cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT denom_cents,total_count,period_count FROM bally_bill_denoms WHERE scope=@p0 ORDER BY denom_cents";
                    cmd.Parameters.AddWithValue("@p0", Scope);
                    using (SqliteDataReader reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                            summary.denoms.Add(new BallyMeterStore.BillDenom
                            {
                                denomCents = reader.GetInt64(0),
                                totalCount = reader.GetInt64(1),
                                periodCount = reader.GetInt64(2)
                            });
                    }
                }
            }
            catch (Exception e)
            {
                status = "test SQLite read error: " + e.Message;
                summary.status = status;
            }
            return summary;
        }

        internal static bool RecordAccepted(long denomCents, int count = 1, string detail = null)
        {
            EnsureInitialized();
            if (!available || denomCents <= 0 || count <= 0) return false;
            long amount;
            try { amount = checked(denomCents * count); }
            catch (OverflowException) { return false; }
            long now = DateTime.UtcNow.Ticks;
            bool began = false;
            try
            {
                Execute("BEGIN IMMEDIATE");
                began = true;
                Execute("INSERT OR IGNORE INTO bally_bill_totals(scope,total_count,period_count,total_cents,period_cents,updated_at) " +
                    "VALUES(@p0,0,0,0,0,0)", Scope);
                Execute("UPDATE bally_bill_totals SET total_count=total_count+@p0,period_count=period_count+@p0," +
                    "total_cents=total_cents+@p1,period_cents=period_cents+@p1,updated_at=@p2 WHERE scope=@p3",
                    count, amount, now, Scope);
                Execute("INSERT OR IGNORE INTO bally_bill_denoms(scope,denom_cents,total_count,period_count) VALUES(@p0,@p1,0,0)",
                    Scope, denomCents);
                Execute("UPDATE bally_bill_denoms SET total_count=total_count+@p0,period_count=period_count+@p0 " +
                    "WHERE scope=@p1 AND denom_cents=@p2", count, Scope, denomCents);
                Execute("INSERT INTO bally_transactions(kind,result,amount_cents,detail,utc_ticks) " +
                    "VALUES('Bill In Test','Complete',@p0,@p1,@p2)", amount,
                    detail ?? ("TEST ONLY · Denomination " + (denomCents / 100L)), now);
                Execute("COMMIT");
                return true;
            }
            catch (Exception e)
            {
                if (began) { try { Execute("ROLLBACK"); } catch { } }
                status = "test SQLite write error: " + e.Message;
                return false;
            }
        }

        internal static bool ClearPeriod()
        {
            EnsureInitialized();
            if (!available) return false;
            bool began = false;
            try
            {
                Execute("BEGIN IMMEDIATE");
                began = true;
                Execute("UPDATE bally_bill_totals SET period_count=0,period_cents=0,updated_at=@p0 WHERE scope=@p1",
                    DateTime.UtcNow.Ticks, Scope);
                Execute("UPDATE bally_bill_denoms SET period_count=0 WHERE scope=@p0", Scope);
                Execute("COMMIT");
                return true;
            }
            catch (Exception e)
            {
                if (began) { try { Execute("ROLLBACK"); } catch { } }
                status = "test SQLite clear error: " + e.Message;
                return false;
            }
        }
    }
}
