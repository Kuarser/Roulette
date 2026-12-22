#if UNITY_ANDROID && !UNITY_EDITOR
using Hal;
using UnityEngine;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private int[] cabinetMeterWords;
        private float nextMeterQuery, lastMeterReply = -10;
        private bool meterQueryPending;

        private int[] localGameAccounting;
        private float localAccountingRequestedAt = -10f, localAccountingReceivedAt = -10f;
        private bool localAccountingPending;

        private bool ViewingLocalGameAccounting => CabinetMenuActive && cabinetLevel > 0 &&
            cabinetPath != null && (cabinetPath.EndsWith("/Accounting/Game", System.StringComparison.Ordinal) ||
                cabinetPath.StartsWith("/Accounting/Game Accounting", System.StringComparison.Ordinal));

        private void ServiceLocalGameAccounting()
        {
            if (!ViewingLocalGameAccounting || board == null || !boardOnline || !boardHelloReady)
            {
                localGameAccounting = null;
                localAccountingPending = false;
                return;
            }
            if (Time.unscaledTime - localAccountingRequestedAt < 1f) return;
            localAccountingRequestedAt = Time.unscaledTime;
            localAccountingPending = SBoxIOStream.Write(new SBoxPacket(20016, 1, 2, 1));
        }

        private void ReceiveLocalGameAccounting(SBoxPacket packet)
        {
            if (!localAccountingPending || !ViewingLocalGameAccounting || packet.source != 2 ||
                packet.target != 1 || packet.data == null || packet.data.Length != 65 ||
                Time.unscaledTime - localAccountingRequestedAt > 1f) return;
            localAccountingPending = false;
            if (packet.data[0] != 0 || packet.data[1] != 0)
            {
                localGameAccounting = null;
                return;
            }
            localGameAccounting = packet.data;
            localAccountingReceivedAt = Time.unscaledTime;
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
            if (board == null || !boardOnline || !boardHelloReady ||
                (!cabinetReports.ContainsKey(cabinetPath) &&
                 !(cabinetPath != null && cabinetPath.StartsWith("/Accounting/", System.StringComparison.Ordinal))))
            {
                cabinetMeterWords = null;
                meterQueryPending = false;
                return;
            }
            if (Time.unscaledTime < nextMeterQuery) return;
            nextMeterQuery = Time.unscaledTime + 2;
            meterQueryPending = SBoxIOStream.Write(new SBoxPacket(20509,1,2,1));
        }

        private void ReceiveCabinetMeters(SBoxPacket packet)
        {
            if (!meterQueryPending || !CabinetMenuActive || packet.source != 2 || packet.target != 1 ||
                packet.data == null || packet.data.Length != 84) return;
            meterQueryPending = false;
            cabinetMeterWords = packet.data[0] == 0 || packet.data[0] == -2 ? packet.data : null;
            lastMeterReply = Time.unscaledTime;
        }

        private bool TryCabinetMeter(int index, out ulong value)
        {
            value = 0;
            if (!boardOnline || cabinetMeterWords == null || Time.unscaledTime-lastMeterReply > 4 ||
                index < 0 || index >= 40 || ((uint)cabinetMeterWords[1+index/32] & (1u << (index%32))) == 0)
                return false;
            value = (uint)cabinetMeterWords[4+2*index] | ((ulong)(uint)cabinetMeterWords[5+2*index]<<32);
            return true;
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
