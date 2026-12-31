#if SBOX_COMMAND_LAB
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RouletteDeluxe
{
    // Test-build-only raw SBox command lab, armed by both compile define and marker file.
    public sealed partial class RouletteGame
    {
        private bool sboxLabObserverAttached;
        private bool sboxLabInFlight;
        private string sboxLabInflightId = "";
        private int sboxLabInflightCmd;
        private int sboxLabTimeoutMs;
        private long sboxLabStartTimestamp;
        private int sboxLabRxCount;
        private int sboxLabMatchCount;
        private long sboxLabRxSeq;
        private readonly List<Hal.SBoxPacket> sboxLabRxQueue = new List<Hal.SBoxPacket>();
        private readonly object sboxLabRxLock = new object();

        private void TickSboxCommandLab()
        {
            string dir = Application.persistentDataPath;
            string marker = Path.Combine(dir, "sbox-command-lab.enable");
            bool active = File.Exists(marker);
            if (active && !sboxLabObserverAttached)
            {
                Hal.SBoxIOEvent.PacketObserver = SboxLabOnPacket;
                sboxLabObserverAttached = true;
                SboxLabLog("LAB_ARMED packages=" + Application.identifier);
            }
            else if (!active && sboxLabObserverAttached)
            {
                Hal.SBoxIOEvent.PacketObserver = null;
                sboxLabObserverAttached = false;
                sboxLabInFlight = false;
                lock (sboxLabRxLock) sboxLabRxQueue.Clear();
                SboxLabLog("LAB_DISARMED");
            }
            if (!active) return;

            long now = Stopwatch.GetTimestamp();
            if (sboxLabInFlight)
            {
                SboxLabDrainRx(now);
                if ((now - sboxLabStartTimestamp) * 1000.0 / Stopwatch.Frequency >= sboxLabTimeoutMs)
                {
                    SboxLabLog("LAB_WINDOW_DONE id=" + sboxLabInflightId +
                        " cmd=" + sboxLabInflightCmd +
                        " rxCount=" + sboxLabRxCount +
                        " matchCount=" + sboxLabMatchCount);
                    sboxLabInFlight = false;
                }
            }
            if (sboxLabInFlight) return;

            string requestPath = Path.Combine(dir, "sbox-command-lab-request.txt");
            if (!File.Exists(requestPath)) return;
            string text;
            try
            {
                text = File.ReadAllText(requestPath);
                File.Delete(requestPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("SBOX_LAB_READ_ERROR: " + e.GetType().Name + ":" + e.Message);
                return;
            }

            Dictionary<string, string> f = SboxLabParse(text);
            string id, payload;
            int cmd, source, target, len, timeout;
            if (!f.TryGetValue("id", out id) || string.IsNullOrEmpty(id) ||
                !int.TryParse(SboxLabField(f, "cmd"), NumberStyles.None, CultureInfo.InvariantCulture, out cmd) ||
                !int.TryParse(SboxLabField(f, "source"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out source) ||
                !int.TryParse(SboxLabField(f, "target"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out target) ||
                !int.TryParse(SboxLabField(f, "len"), NumberStyles.None, CultureInfo.InvariantCulture, out len) ||
                !int.TryParse(SboxLabField(f, "timeoutMs"), NumberStyles.None, CultureInfo.InvariantCulture, out timeout) ||
                cmd < 0 || cmd > 1000000 || len < 0 || len > 4096)
            {
                SboxLabLog("LAB_BAD_REQUEST invalid or missing field");
                return;
            }
            timeout = Math.Max(100, Math.Min(30000, timeout));
            id = SboxLabClean(id);
            var packet = new Hal.SBoxPacket(cmd, source, target, len);
            f.TryGetValue("payload", out payload);
            if (!string.IsNullOrEmpty(payload))
            {
                string[] tokens = payload.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length != len)
                {
                    SboxLabLog("LAB_BAD_REQUEST id=" + id + " payloadCount=" + tokens.Length + " len=" + len);
                    return;
                }
                for (int i = 0; i < len; i++)
                {
                    uint word;
                    string token = tokens[i].Trim();
                    if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) token = token.Substring(2);
                    if (!uint.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out word))
                    {
                        SboxLabLog("LAB_BAD_REQUEST id=" + id + " payloadIndex=" + i);
                        return;
                    }
                    packet.data[i] = unchecked((int)word);
                }
            }
            bool write;
            try { write = Hal.SBoxIOStream.Write(packet); }
            catch (Exception e)
            {
                SboxLabLog("LAB_TX_FAILED id=" + id + " error=" + e.GetType().Name + ":" + e.Message);
                return;
            }
            if (!write)
            {
                SboxLabLog("LAB_TX_FAILED id=" + id + " cmd=" + cmd + " write=false");
                return;
            }
            sboxLabRxSeq = 0;
            sboxLabRxCount = 0;
            sboxLabMatchCount = 0;
            lock (sboxLabRxLock) sboxLabRxQueue.Clear();
            sboxLabInflightId = id;
            sboxLabInflightCmd = cmd;
            sboxLabTimeoutMs = timeout;
            sboxLabStartTimestamp = Stopwatch.GetTimestamp();
            sboxLabInFlight = true;
            SboxLabLog("LAB_TX id=" + id + " cmd=" + cmd + " source=" + source + " target=" + target +
                " len=" + len + " write=true dataHex=" + SboxLabHex(packet.data));
        }

        private void SboxLabOnPacket(Hal.SBoxPacket packet)
        {
            if (packet == null) return;
            lock (sboxLabRxLock)
            {
                if (sboxLabRxQueue.Count < 1024) sboxLabRxQueue.Add(packet);
            }
        }

        private void SboxLabDrainRx(long now)
        {
            List<Hal.SBoxPacket> batch;
            lock (sboxLabRxLock)
            {
                if (sboxLabRxQueue.Count == 0) return;
                batch = new List<Hal.SBoxPacket>(sboxLabRxQueue);
                sboxLabRxQueue.Clear();
            }
            for (int i = 0; i < batch.Count; i++)
            {
                Hal.SBoxPacket packet = batch[i];
                int[] data = packet.data ?? new int[0];
                bool match = sboxLabInFlight && packet.cmd == sboxLabInflightCmd;
                if (sboxLabInFlight) { sboxLabRxCount++; if (match) sboxLabMatchCount++; }
                double elapsedMs = sboxLabInFlight
                    ? (now - sboxLabStartTimestamp) * 1000.0 / Stopwatch.Frequency : 0.0;
                SboxLabLog("LAB_RX id=" + (sboxLabInFlight ? sboxLabInflightId : "-") +
                    " match=" + (match ? "true" : "false") +
                    " seq=" + (++sboxLabRxSeq) +
                    " elapsedMs=" + elapsedMs.ToString("F2", CultureInfo.InvariantCulture) +
                    " cmd=" + packet.cmd + " source=" + packet.source + " target=" + packet.target +
                    " len=" + data.Length + " dataHex=" + SboxLabHex(data) +
                    " unsigned=" + SboxLabUnsigned(data));
            }
        }

        private static Dictionary<string, string> SboxLabParse(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] parts = (text ?? "").Trim().Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq <= 0) continue;
                result[parts[i].Substring(0, eq).Trim()] = parts[i].Substring(eq + 1).Trim();
            }
            return result;
        }

        private static string SboxLabField(Dictionary<string, string> fields, string key)
        {
            string value;
            return fields.TryGetValue(key, out value) ? value : "";
        }

        private static string SboxLabClean(string id)
        {
            var b = new StringBuilder();
            for (int i = 0; i < id.Length && b.Length < 64; i++)
                b.Append(char.IsLetterOrDigit(id[i]) || id[i] == '_' || id[i] == '-' ? id[i] : '_');
            return b.Length == 0 ? "req" : b.ToString();
        }

        private static string SboxLabHex(int[] data)
        {
            var b = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) b.Append(',');
                b.Append("0x").Append(unchecked((uint)data[i]).ToString("X8", CultureInfo.InvariantCulture));
            }
            return b.ToString();
        }

        private static string SboxLabUnsigned(int[] data)
        {
            var b = new StringBuilder();
            for (int i = 0; i < data.Length; i++)
            {
                if (i > 0) b.Append(',');
                b.Append(unchecked((uint)data[i]).ToString(CultureInfo.InvariantCulture));
            }
            return b.ToString();
        }

        private void SboxLabLog(string line)
        {
            string full = DateTime.UtcNow.Ticks + " " + line;
            try
            {
                File.AppendAllText(Path.Combine(Application.persistentDataPath,
                    "sbox-command-lab.log"), full + "\n", new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Debug.LogWarning("SBOX_LAB_LOG_ERROR: " + e.GetType().Name + ":" + e.Message);
            }
            Debug.Log("SBOX_LAB " + full);
        }
    }
}
#endif
