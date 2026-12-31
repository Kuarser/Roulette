using System;
using System.Collections.Generic;
using SBoxApi;
using UnityEngine;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        // Data exposed by the roulette sandbox/algorithm board. Only read-only
        // commands are issued (20509 meters, 20016 local game account, 54 version).
        // 20001 is the board's periodic live status packet.
        private static bool ballyCardStatusListener;
        private static readonly BallyCardAccountState ballyCardAccountState = new BallyCardAccountState();
        private static readonly BallyCardStatusState ballyCardStatusState = new BallyCardStatusState();
        private static float ballyNextBackendTickAt;
        private static float ballyNextNativeLinkProbeAt;
        private static bool ballyNativeLinkProbe;
        private static bool ballyBackendRefreshPending;
        private static string ballyLastBackendRequestPath;

        internal static void BallyCardResetAccountSnapshot()
        {
            ballyCardAccountState.Clear();
        }

        internal static void BallySboxBackendMarkDataChanged()
        {
            ballyBackendRefreshPending = true;
        }

        private bool BallyBackendLivePage()
        {
            if (!CabinetMenuActive || cabinetPath == null) return false;
            return BallyCardChannelRules.IsBackendLivePage(BallyLeafName(cabinetPath));
        }

        internal static bool BallyCardAcceptAccountPacket(int[] data)
        {
            string error;
            bool changed = ballyCardAccountState.TryAccept(data, Time.unscaledTime, out error);
            if (!string.IsNullOrEmpty(error))
            {
                Debug.LogWarning("ROULETTE_SBOX_BACKEND_RX: cmd=20016 rejected " + error);
                return false;
            }
            if (changed) ballyBackendRefreshPending = true;
            return true;
        }

        internal static bool BallyCardAccountFresh
        {
            get { return ballyCardAccountState.IsFresh(Time.unscaledTime); }
        }

        private static long BallyCardPrefsLong(string key)
        {
            long v;
            return long.TryParse(PlayerPrefs.GetString(key, ""), out v) ? v : 0L;
        }

        internal bool BallyCardTryAccountTotals(bool period, out BallyCardAccountTotals totals)
        {
            totals = null;
            if (!BallyCardAccountFresh) return false;
            return BallyCardComputeAccountTotals(period, out totals);
        }

        private bool BallyCardComputeAccountTotals(bool period, out BallyCardAccountTotals totals)
        {
            totals = null;
            var t = new BallyCardAccountTotals();
            IList<BallyCardPlayerAccount> players = ballyCardAccountState.Players;
            for (int i = 0; i < players.Count; ++i)
            {
                var a = players[i];
                if (a.CoinIn != 0 || a.CoinOut != 0 || a.ScoreIn != 0 || a.ScoreOut != 0 ||
                    a.Credit != 0 || a.Bets != 0 || a.Wins != 0)
                    t.ActivePlayers++;
                t.CoinIn += a.CoinIn;
                t.CoinOut += a.CoinOut;
                t.ScoreIn += a.ScoreIn;
                t.ScoreOut += a.ScoreOut;
                t.Credit += a.Credit;
                t.Bets += a.Bets;
                t.Wins += a.Wins;
            }
            if (period)
            {
                string[] fields = { "coinIn", "coinOut", "scoreIn", "scoreOut", "", "bets", "wins" };
                long[] current = { t.CoinIn, t.CoinOut, t.ScoreIn, t.ScoreOut, t.Credit, t.Bets, t.Wins };
                BallyMeterStore.BaselineBatch batch = BallyMeterStore.GetLatestBaseline(
                    BallyMeterStore.AccountBaselineSource, ReportBaselineScope);

                string unavailableReason = "";
                for (int i = 0; i < fields.Length; ++i)
                {
                    if (fields[i].Length == 0) continue;
                    BallyMeterStore.BaselineRecord record = batch != null && batch.found
                        ? batch.Find(BallyMeterStore.AccountBaselineSource, fields[i]) : null;
                    if (record != null)
                    {
                        bool parsed = record.valid && record.rawValueParsed &&
                            record.rawValueU64 <= (ulong)long.MaxValue;
                        long baseline = parsed ? (long)record.rawValueU64 : 0L;
                        BallyMeasuredValue periodValue = BallyAccountingRules.Period(
                            current[i], baseline, true, parsed, true);
                        if (!periodValue.Available)
                        {
                            t.InvalidPeriodFields |= 1 << i;
                            if (unavailableReason.Length == 0) unavailableReason = periodValue.reason;
                            current[i] = 0;
                        }
                        else current[i] = periodValue.value;
                    }
                    else
                    {
                        t.InvalidPeriodFields |= 1 << i;
                        if (unavailableReason.Length == 0) unavailableReason = "no baseline";
                    }
                }
                t.CoinIn = current[0];
                t.CoinOut = current[1];
                t.ScoreIn = current[2];
                t.ScoreOut = current[3];
                t.Bets = current[5];
                t.Wins = current[6];
                t.PeriodUnavailableReason = t.PeriodDeltaApplied ? "" : unavailableReason;
            }
            totals = t;
            return true;
        }

        internal static bool BallySboxNativeLink()
        {
            if (Application.isEditor) return false;
            float now = Time.unscaledTime;
            if (now >= ballyNextNativeLinkProbeAt)
            {
                ballyNextNativeLinkProbeAt = now + 1f;
                try { ballyNativeLinkProbe = Hal.SBoxIOStream.Connected(); }
                catch { ballyNativeLinkProbe = false; }
            }
            return ballyNativeLinkProbe;
        }

        private static void BallyCardStatus20001(Hal.SBoxPacket packet)
        {
            if (packet == null || packet.source != 2 || packet.target != 1 || packet.data == null) return;
            int wasRaw = ballyCardStatusState.Raw;
            int wasPrinter = ballyCardStatusState.PrinterState;
            string error;
            bool changed = ballyCardStatusState.TryAcceptLive(packet.data, Time.unscaledTime, out error);
            if (!string.IsNullOrEmpty(error))
            {
                Debug.LogWarning("ROULETTE_SBOX_BACKEND_RX: cmd=20001 rejected " + error);
                return;
            }
            if (changed) ballyBackendRefreshPending = true;
            if (wasRaw != ballyCardStatusState.Raw || wasPrinter != ballyCardStatusState.PrinterState)
                Debug.Log("ROULETTE_SBOX_BACKEND_RX: cmd=20001 activation=" + (ballyCardStatusState.Raw & 0xf) +
                    " machineIdReady=" + ((ballyCardStatusState.Raw & 0x10) != 0) +
                    " printer=" + ballyCardStatusState.PrinterState + " jackpot=" + ballyCardStatusState.Jackpot +
                    " remainMin=" + ballyCardStatusState.RemainMinute + " winLock=" + ballyCardStatusState.WinLockBalance +
                    " players=" + ballyCardStatusState.PlayerCount);
        }

        private static void RefreshBallyCardStatusFromApi()
        {
            // In the normal hardware path the legacy SBoxIdea listener owns 20001.
            // Mirror its public snapshot so the Bally UI can show it as explicit
            // cache state. Polling the
            // cache never sets or extends a freshness window.
            if (ballyCardStatusListener) return;
            if (!SAPI_Ready())
            {
                if (ballyCardStatusState.MarkUnavailable()) ballyBackendRefreshPending = true;
                return;
            }
            int raw = SBoxIdea.NeedActivated() & 0xf;
            if (SBoxIdea.IsMachineIdReady()) raw |= 0x10;
            int printer = SBoxIdea.PrinterStateCustom();
            int jackpot = SBoxIdea.Jackpot();
            int remain = SBoxIdea.RemainMinute();
            int winLock = SBoxIdea.WinLockBalance();
            int players;
            try { players = SBoxIdea.PlayerScoreInfo().Count; }
            catch { players = 0; }
            if (ballyCardStatusState.AcceptSdkCache(raw, printer, jackpot, remain, winLock, players))
                ballyBackendRefreshPending = true;
        }

        private static bool SAPI_Ready()
        {
            try { return SBoxIdea.Ready(); }
            catch { return false; }
        }

        private int[] sasStatusReply;
        private string sasStatusPage;
        private float sasPollAt, sasReceivedAt;
        private bool sasWaiting, sasDeviceOwner, sasProtocolOwner, sasLegacyOwner;
        private int sasTraceCount;

        private int[] CurrentSasStatus()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null) return CardWords(BallyCardChannelRules.SasStatusCommand(BallyLeafName(cabinetPath)));
#endif
            return CabinetMenuActive && sasStatusPage == cabinetPath &&
                Time.unscaledTime - sasReceivedAt <= 4f ? sasStatusReply : null;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private void ServiceSasReadback(float now)
        {
            string path = CabinetMenuActive ? cabinetPath : null;
            int cmd = path == null ? 0 : BallyCardChannelRules.SasStatusCommand(BallyLeafName(path));
            bool entering = path != sasStatusPage;
            if (entering || (sasStatusReply != null && now - sasReceivedAt > 4f))
            {
                if (sasStatusReply != null) ballyBackendRefreshPending = true;
                sasStatusReply = null;
                sasWaiting = false;
                if (entering) { sasPollAt = 0; sasTraceCount = 0; }
                sasStatusPage = path;
            }
            if (cmd == 0 || now < sasPollAt) return;
            sasPollAt = now + 2f;
            sasWaiting = false;
            if (!BallySboxNativeLink() || (cmd == 20508 ? !sasProtocolOwner : !sasDeviceOwner)) return;
            try
            {
                // The three SDK queries take one reserved zero. No configuration or device actions.
                sasWaiting = Hal.SBoxIOStream.Write(new Hal.SBoxPacket(cmd, 1, 2, 1));
                if (sasTraceCount < 3) Debug.Log("ROULETTE_SBOX_SAS: page=" + path + " cmd=" + cmd + " write=" + sasWaiting);
                if (entering && cmd == 20508 && sasLegacyOwner)
                    Hal.SBoxIOStream.Write(new Hal.SBoxPacket(20503, 1, 2, 1));
            }
            catch (Exception e) { Debug.LogWarning("ROULETTE_SBOX_SAS: " + e.Message); }
        }

        private void ReceiveSasReadback(Hal.SBoxPacket packet)
        {
            if (packet == null || packet.source != 2 || packet.target != 1 || packet.data == null ||
                !CabinetMenuActive || cabinetPath == null || cabinetPath != sasStatusPage) return;
            int cmd = BallyCardChannelRules.SasStatusCommand(BallyLeafName(cabinetPath));
            if (packet.cmd == 20503 && cmd == 20508)
            {
                // The legacy array has no verified field layout. Never use it as 20509.
                Debug.Log("ROULETTE_SBOX_SAS: legacy 20503 words=" + packet.data.Length +
                    (packet.data.Length == 41 ? " values=" + string.Join(",", packet.data) : ""));
                return;
            }
            if (!sasWaiting || cmd != packet.cmd || Time.unscaledTime > sasPollAt) return;
            sasWaiting = false;
            if (sasTraceCount++ < 3)
                Debug.Log("ROULETTE_SBOX_SAS: cmd=" + cmd + " data=" + string.Join(",", packet.data));
            bool changed = sasStatusReply == null || sasStatusReply.Length != packet.data.Length ||
                Time.unscaledTime - sasReceivedAt > 4f;
            for (int i = 0; !changed && i < packet.data.Length; i++) changed = sasStatusReply[i] != packet.data[i];
            sasReceivedAt = Time.unscaledTime;
            if (!changed) return;
            sasStatusReply = (int[])packet.data.Clone();
            ballyBackendRefreshPending = true;
        }
#endif

        private void TickBallySboxBackendData()
        {
            if (Application.isEditor) return;
            float now = Time.unscaledTime;
            if (now < ballyNextBackendTickAt) return;
            ballyNextBackendTickAt = now + 0.5f;

            // Normal hardware: SBoxIdea already owns 20001/54; never compete.
            // Skip mode: no legacy listener exists, so claim the single slot once.
            bool added = BallyCardChannelRules.EnsureLegacyListener(SBoxDevSkip.Enabled,
                ref ballyCardStatusListener,
                () => Hal.SBoxIOEvent.TryAddListener(BallyCardSnapshotRules.StatusCommand, BallyCardStatus20001));
            if (added)
                Debug.Log("ROULETTE_SBOX_BACKEND: 20001 status listener registered");
            BallySboxNativeLink();
            if (!useBoardSession) RefreshBallyCardStatusFromApi();
            if (CabinetMenuActive && cabinetPath != ballyLastBackendRequestPath)
            {
                if (BallyLeafName(cabinetPath) == "Version Information")
                {
                    if (BallyCardChannelRules.BackendOwnsLegacyListeners(SBoxDevSkip.Enabled) &&
                        ballySboxProbe54Registered)
                    {
                        bool write = false;
                        try
                        {
                            if (BallySboxNativeLink())
                            {
                                var query = new Hal.SBoxPacket(54, 1, 2, 1);
                                query.data[0] = 0;
                                write = Hal.SBoxIOStream.Write(query);
                            }
                        }
                        catch (Exception e)
                        {
                            Debug.LogWarning("ROULETTE_SBOX_BACKEND_REQ: cmd=54 exception=" + e.GetType().Name + ":" + e.Message);
                        }
                        if (write) ballyLastBackendRequestPath = cabinetPath;
                        Debug.Log("ROULETTE_SBOX_BACKEND_REQ: page=Version Information cmd=54 write=" + write);
                    }
                    else
                    {
                        // Hardware path: Load.cs/SBoxIdea owns cmd 54 and updates
                        // IOCanvasModel.sBoxVersion; do not register a competing listener.
                        ballyLastBackendRequestPath = cabinetPath;
                    }
                }
                else ballyLastBackendRequestPath = cabinetPath;
            }
            else if (!CabinetMenuActive)
            {
                ballyLastBackendRequestPath = null;
            }

            // Bidirectional freshness edge detection: valid -> expired and
            // expired -> valid both request one redraw. A recovered identical
            // 20016 packet is handled by TryAccept's wasFresh check as well.
            if (ballyCardAccountState.ObserveFreshness(now)) ballyBackendRefreshPending = true;
            if (ballyCardStatusState.ObserveFreshness(now)) ballyBackendRefreshPending = true;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!useBoardSession) ServiceSasReadback(now);
            if (ballyMeterState.ObserveFreshness(now)) ballyBackendRefreshPending = true;
#endif
            ServiceBallyClearPeriod();
            if (ballyBackendRefreshPending && CabinetMenuActive)
            {
                ballyBackendRefreshPending = false;
                if (!useBoardSession && BallyBackendLivePage() && cabinetScreen != null)
                    DrawCabinetPage();
            }
        }

        internal static bool BallyCardStatusFresh
        {
            get { return ballyCardStatusState.IsFresh(Time.unscaledTime); }
        }

        internal static bool BallyCardStatusIsCache
        {
            get { return ballyCardStatusState.IsCache; }
        }

        internal static bool BallyCardStatusAvailable
        {
            get { return ballyCardStatusState.Available; }
        }

        internal static string BallyCardStatusSourceStatus
        {
            get { return BallyCardStatusRules.DescribeSource(ballyCardStatusState, Time.unscaledTime); }
        }

        internal static int BallyCardActivationCode { get { return ballyCardStatusState.Raw & 0xf; } }
        internal static bool BallyCardMachineIdReady { get { return (ballyCardStatusState.Raw & 0x10) != 0; } }
        internal static int BallyCardPrinterState { get { return ballyCardStatusState.PrinterState; } }
        internal static int BallyCardJackpotValue { get { return ballyCardStatusState.Jackpot; } }
        internal static int BallyCardRemainMinutes { get { return ballyCardStatusState.RemainMinute; } }
        internal static int BallyCardWinLockValue { get { return ballyCardStatusState.WinLockBalance; } }
        internal static int BallyCardPlayerCountValue { get { return ballyCardStatusState.PlayerCount; } }
        internal static string BallyCardVersionText
        {
            get
            {
                if (!string.IsNullOrEmpty(ballySboxProbeVersion)) return ballySboxProbeVersion;
#if UNITY_ANDROID && !UNITY_EDITOR
                if (!SBoxDevSkip.Enabled)
                {
                    try
                    {
                        string v = IOCanvasModel.Instance != null ? IOCanvasModel.Instance.sBoxVersion : null;
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                    catch { }
                }
#endif
                return "—";
            }
        }
    }
}
