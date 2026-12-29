#if UNITY_ANDROID && !UNITY_EDITOR
using Hal;
using UnityEngine;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private readonly BallyCardMeterState ballyMeterState = new BallyCardMeterState();
        // Kept for CloseCabinetMenu's existing cleanup assignment; all reads go
        // through ballyMeterState so page leave also clears pending polling.
        private int[] cabinetMeterWords;
        private float nextMeterQuery, lastMeterRequestAt = -10f;
        private bool meterQueryPending;

        private int[] localGameAccounting;
        private float localAccountingRequestedAt = -10f, localAccountingReceivedAt = -10f;
        private bool localAccountingPending;
        private static int backendAccountLogs, backendMeterLogs;
        private string lastAccountPagePath, lastMeterPagePath;

        private bool ViewingLocalGameAccounting
        {
            get
            {
                if (!CabinetMenuActive || cabinetLevel <= 0 || cabinetPath == null)
                    return false;
                string leaf = BallyLeafName(cabinetPath);
                if (leaf == "Clear Period Accounting") return cabinetPath == "/Accounting/Clear Period Accounting";
                if (!BallyCardChannelRules.OwnsAccount20016(leaf)) return false;
                return cabinetPath.StartsWith("/Accounting/Game Accounting/", System.StringComparison.Ordinal);
            }
        }

        private void ServiceLocalGameAccounting()
        {
            ServiceBallyClearPeriod();
            if (BallyClearPeriodIsActive && ViewingLocalGameAccounting) return;
            if (!ViewingLocalGameAccounting)
            {
                lastAccountPagePath = null;
                localGameAccounting = null;
                localAccountingPending = false;
                return;
            }
            if (!BallySboxNativeLink())
            {
                bool hadSnapshot = ballyCardAccountState.Available;
                lastAccountPagePath = null;
                localGameAccounting = null;
                localAccountingPending = false;
                BallyCardResetAccountSnapshot();
                if (hadSnapshot) BallySboxBackendMarkDataChanged();
                return;
            }
            if (cabinetPath != lastAccountPagePath)
            {
                lastAccountPagePath = cabinetPath;
                localGameAccounting = null;
                localAccountingPending = false;
                localAccountingRequestedAt = -10f;
                BallyCardResetAccountSnapshot();
            }
            // CloseCabinetMenu clears the legacy localGameAccounting snapshot
            // without touching lastAccountPagePath; treat that as leaving the
            // page so a reopen cannot reuse a still-fresh card account state.
            if (localGameAccounting == null && !localAccountingPending)
                BallyCardResetAccountSnapshot();
            if (Time.unscaledTime - localAccountingRequestedAt < 1f) return;
            localAccountingRequestedAt = Time.unscaledTime;
            bool written = false;
            try
            {
                var request = new SBoxPacket(20016, 1, 2, 2);
                request.data[0] = 0;
                request.data[1] = 0;
                written = SBoxIOStream.Write(request);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("ROULETTE_SBOX_BACKEND_REQ: cmd=20016 exception=" + e.GetType().Name + ":" + e.Message);
            }
            localAccountingPending = written;
            Debug.Log("ROULETTE_SBOX_BACKEND_REQ: page=" + cabinetPath + " cmd=20016 write=" + written);
        }

        private void ReceiveLocalGameAccounting(SBoxPacket packet)
        {
            if (packet != null && packet.source == 2 && packet.target == 1 && packet.data != null &&
                backendAccountLogs < 3 && ++backendAccountLogs > 0 && packet.data.Length > 0)
            {
                string values = (Debug.isDebugBuild || SBoxDevSkip.Enabled) &&
                    packet.data.Length == BallyCardSnapshotRules.AccountReplyLength
                    ? string.Join(",", packet.data) : "omitted";
                Debug.Log("ROULETTE_SBOX_BACKEND_RX: cmd=20016 len=" + packet.data.Length +
                    " pending=" + localAccountingPending + " values=" + values);
            }
            if (packet != null && BallyClearPeriodIsActive)
            {
                if (localAccountingPending) localAccountingPending = false;
                BallyClearPeriodNotifyReply(20016, packet.source, packet.target, packet.data);
                return;
            }
            if (!BallyCardChannelRules.AcceptReply(localAccountingPending, ViewingLocalGameAccounting) ||
                packet == null || packet.source != 2 || packet.target != 1 || packet.data == null ||
                Time.unscaledTime - localAccountingRequestedAt > 1f) return;
            localAccountingPending = false;
            // Only the verified 65-word reply is accepted. Other player counts
            // and unverified DelayBets/DelayWins tails are rejected, not truncated.
            if (packet.data.Length != BallyCardSnapshotRules.AccountReplyLength)
            {
                Debug.LogWarning("ROULETTE_SBOX_BACKEND_RX: cmd=20016 rejected length=" +
                    packet.data.Length + " expected=" + BallyCardSnapshotRules.AccountReplyLength);
                return;
            }
            if (packet.data[0] != 0)
            {
                localGameAccounting = null;
                BallyCardResetAccountSnapshot();
                BallySboxBackendMarkDataChanged();
                return;
            }
            localGameAccounting = packet.data;
            localAccountingReceivedAt = Time.unscaledTime;
            BallyCardAcceptAccountPacket(packet.data);
        }

        private string LocalGameAccounting(SBoxApi.SBoxRouletteState state)
        {
            string summary = "Credit (ledger units)    " + state.Credit +
                "\nRounds    " + state.Rounds + "\nWinning rounds    " + state.WinningRounds;
            if (localGameAccounting == null || Time.unscaledTime - localAccountingReceivedAt > 3f ||
                unchecked((uint)localGameAccounting[6]) != state.Credit)
                return summary + "\n\nWaiting for local counters";
            return summary + "\n\nWagered    " + unchecked((uint)localGameAccounting[7]) +
                "\nPaid wins    " + unchecked((uint)localGameAccounting[8]) +
                "\nScore added    " + unchecked((uint)localGameAccounting[4]) +
                "\nScore removed    " + unchecked((uint)localGameAccounting[5]);
        }

        private void ServiceCabinetMeters()
        {
            bool viewing = CabinetMenuActive && cabinetPath != null &&
                BallyCardChannelRules.OwnsMeter20509(BallyLeafName(cabinetPath));
            if (!viewing)
            {
                if (lastMeterPagePath != null)
                {
                    lastMeterPagePath = null;
                    ballyMeterState.Clear();
                    meterQueryPending = false;
                }
                return;
            }
            if (BallyClearPeriodIsActive) return;
            // CloseCabinetMenu clears cabinetMeterWords without touching
            // lastMeterPagePath; reset the tracker so a reopen cannot reuse
            // the previous page's snapshot or pending timer.
            if (lastMeterPagePath != null && cabinetMeterWords == null)
            {
                lastMeterPagePath = null;
                ballyMeterState.Clear();
                meterQueryPending = false;
            }
            if (!BallySboxNativeLink())
            {
                bool hadMeter = lastMeterPagePath != null || ballyMeterState.HasSnapshot;
                lastMeterPagePath = null;
                ballyMeterState.Clear();
                meterQueryPending = false;
                if (hadMeter) BallySboxBackendMarkDataChanged();
                return;
            }
            if (cabinetPath != lastMeterPagePath)
            {
                lastMeterPagePath = cabinetPath;
                ballyMeterState.Clear();
                // Non-null sentinel until the first reply: CloseCabinetMenu
                // clears this field, which is then detected as session close.
                if (cabinetMeterWords == null) cabinetMeterWords = new int[0];
                meterQueryPending = false;
                nextMeterQuery = 0;
            }
            if (Time.unscaledTime < nextMeterQuery) return;
            nextMeterQuery = Time.unscaledTime + 2;
            lastMeterRequestAt = Time.unscaledTime;
            bool written = false;
            try { written = SBoxIOStream.Write(new SBoxPacket(20509, 1, 2, 1)); }
            catch (System.Exception e)
            {
                Debug.LogWarning("ROULETTE_SBOX_BACKEND_REQ: cmd=20509 exception=" + e.GetType().Name + ":" + e.Message);
            }
            meterQueryPending = written;
            Debug.Log("ROULETTE_SBOX_BACKEND_REQ: page=" + cabinetPath + " cmd=20509 write=" + written);
        }

        private void ReceiveCabinetMeters(SBoxPacket packet)
        {
            if (packet != null && packet.source == 2 && packet.target == 1 && packet.data != null &&
                backendMeterLogs < 3 && ++backendMeterLogs > 0 && packet.data.Length > 0)
                Debug.Log("ROULETTE_SBOX_BACKEND_RX: cmd=20509 len=" + packet.data.Length +
                    " pending=" + meterQueryPending + " d0=" + packet.data[0] +
                    " d1=" + (packet.data.Length > 1 ? packet.data[1] : 0) +
                    " d2=" + (packet.data.Length > 2 ? packet.data[2] : 0));
            if (packet != null && BallyClearPeriodIsActive)
            {
                if (meterQueryPending) meterQueryPending = false;
                BallyClearPeriodNotifyReply(20509, packet.source, packet.target, packet.data);
                return;
            }
            bool pageActive = CabinetMenuActive && cabinetPath != null &&
                BallyCardChannelRules.OwnsMeter20509(BallyLeafName(cabinetPath));
            if (packet == null || packet.source != 2 || packet.target != 1 || packet.data == null ||
                !BallyCardChannelRules.AcceptReply(meterQueryPending, pageActive)) return;
            meterQueryPending = false;
            string frameError;
            if (!ballyMeterState.TryAcceptFrame(packet.data, Time.unscaledTime, out frameError))
            {
                if (!string.IsNullOrEmpty(frameError))
                    Debug.LogWarning("ROULETTE_SBOX_BACKEND_RX: cmd=20509 rejected " + frameError);
                return;
            }
            if ((Debug.isDebugBuild || SBoxDevSkip.Enabled) && ballyMeterState.AcceptedFrames <= 3 && packet.data[0] == 0)
                Debug.Log("ROULETTE_SBOX_METER: page=" + cabinetPath + " data=" + string.Join(",", packet.data));
            cabinetMeterWords = packet.data;
            BallySboxBackendMarkDataChanged();
        }

        // Sends the single Clear Period read for one command. It deliberately
        // does not touch the pollers' pending flags or timers: the Clear Period
        // controller owns attribution and timeout for its own request only.
        private bool CabinetClearPeriodSendReadRequest(int command)
        {
            try
            {
                if (command == 20509)
                {
                    bool written = SBoxIOStream.Write(new SBoxPacket(20509, 1, 2, 1));
                    Debug.Log("ROULETTE_SBOX_BACKEND_REQ: page=" + cabinetPath +
                        " cmd=20509 clearPeriod=true write=" + written);
                    return written;
                }
                if (command == 20016)
                {
                    var request = new SBoxPacket(20016, 1, 2, 2);
                    request.data[0] = 0;
                    request.data[1] = 0;
                    bool written = SBoxIOStream.Write(request);
                    Debug.Log("ROULETTE_SBOX_BACKEND_REQ: page=" + cabinetPath +
                        " cmd=20016 clearPeriod=true write=" + written);
                    return written;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("ROULETTE_SBOX_BACKEND_REQ: clearPeriod cmd=" + command +
                    " exception=" + e.GetType().Name + ":" + e.Message);
            }
            return false;
        }

        private bool TryCabinetMeter(int index, out ulong value)
        {
            value = 0;
            if (cabinetMeterWords == null || index < 0 || index >= BallyCardSnapshotRules.MeterCount) return false;
            return ballyMeterState.TryGetMeter(index, Time.unscaledTime, out value);
        }

        private string ReadCabinetMeter(int index)
        {
            ulong value;
            return TryCabinetMeter(index,out value) ? value.ToString() : null;
        }

        // Game Link returns SAS accounting units. Their denomination is a
        // board setting and can differ from the roulette denomination.
        private string CabinetMeterAmount(int index)
        {
            ulong units;
            return TryCabinetMeter(index, out units) ? units.ToString() + " SAS units" : null;
        }

        // The SDK defines nine USD denomination counters at slots 19..27.
        // Period meters have separate reset semantics and must not use these lifetime counters.
        private static readonly int[] CabinetBillDenoms = {1,2,5,10,20,50,100,200,500};
        private string CabinetReportValue(string key)
        {
            var report = cabinetReports[cabinetPath];
            if (report.name == "StandardMeters" && report.profile == "Standard")
            {
                switch (key)
                {
                    case "ACF_MoneyPlayed": return CabinetMeterAmount(0);
                    case "ACF_MoneyWon": return CabinetMeterAmount(1);
                    case "ACF_BillInput": return CabinetMeterAmount(7);
                    case "ACF_TotalGamesPlayed": return ReadCabinetMeter(5);
                }
            }
            if (report.name != "StandardBillAccounting") return null;
            if (key != "BillList" && key != "ACB_BillMainTotal") return null;
            var lines = new string[CabinetBillDenoms.Length];
            decimal total = 0;
            bool complete = true;
            bool anyValid = false;
            for (int i=0;i<lines.Length;i++)
            {
                ulong count;
                bool valid = TryCabinetMeter(19+i,out count);
                complete &= valid;
                anyValid |= valid;
                if (valid) total += count;
                lines[i] = "$"+CabinetBillDenoms[i]+"     "+(valid ? count.ToString() : "—");
            }
            if (key == "BillList") return anyValid ? string.Join("\n",lines) : null;
            return complete ? total.ToString() : null;
        }
    }
}
#endif
