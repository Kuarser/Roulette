#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SBoxApi;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private const int CardLines = 23;
        private Text[] pageTexts;
        private Text cardPageNumber;
        private readonly List<string> cardRows = new List<string>();
        private int statePage;
        private long rowsForBatch;
        private Button pageNext, pagePrev;
        private void CardButton(float x, float h, string title, Action action)
        {
            CabinetButton(new Rect(x,h-64,118,56),title,"red-120x60",action);
        }

        private bool DrawCardBatch(float h)
        {
            if (pageRow == null) return false;
            pageProgress = null;
            pageTexts = null;
            if (pageShown != null && !pageDetails) return false;
            float w = cabinetScreen.rect.width;
            var bg = UiImage(cabinetScreen, new Rect(0,0,w,h), BallyAccountingBackgroundTexture(),"Card report");
            bg.raycastTarget = false;
            UiText(cabinetScreen,new Rect(30,12,w-60,45), BallyLeafName(cabinetPath),27,Color.white)
                .alignment = TextAnchor.MiddleCenter;
            CabinetButton(new Rect(2,h-64,118,56),"Return\nTo Game","gold-120x60",CloseCabinetMenu);
            CabinetButton(new Rect(w-122,h-64,118,56),"Exit","gold-120x60",CabinetBack);
            if (pageShown == null)
            {
                pageProgress = UiText(cabinetScreen,new Rect(45,245,w-90,180),pageError ?? "Reading card...",
                    22,Color.white);
                pageProgress.alignment = TextAnchor.MiddleCenter;
                if (pageError != null)
                    CardButton(470,h,"Retry",() => { StartPageRead(); DrawCabinetPage(); });
                return true;
            }
            pageTexts = new Text[CardLines];
            for (int i=0; i<CardLines; i++)
            {
                pageTexts[i] = UiText(cabinetScreen,new Rect(68,70+i*33,w-136,32),"",18,Color.white);
                pageTexts[i].alignment = TextAnchor.MiddleLeft;
            }
            cardPageNumber = UiText(cabinetScreen,new Rect(60,h-120,w-125,40),"",16,Color.yellow);
            cardPageNumber.alignment = TextAnchor.MiddleCenter;
            pagePrev = CabinetButton(new Rect(535,h-64,118,56),"Prev","red-120x60",() => MoveCardPage(-1));
            pageNext = CabinetButton(new Rect(670,h-64,118,56),"Next","red-120x60",() => MoveCardPage(1));
            string key = pageRow.PageKey;
            if (pageRow.CardCommands.Contains(20105) && key != "ClearPeriod")
                CardButton(270,h,"Game\nState",() => { detailPage = statePage; UpdateCardRows(); });
            CardButton(135,h,"Report",() => { pageDetails=false; DrawCabinetPage(); });
            UpdateCardRows();
            return true;
        }

        private void MoveCardPage(int step)
        {
            if (pageShown == null) return;
            detailPage += step;
            UpdateCardRows();
        }

        private void UpdateCardRows()
        {
            if (pageTexts == null || pageShown == null || pageTexts[0] == null) return;
            bool fresh = rowsForBatch != pageShown.BatchNumber;
            if (fresh)
            {
                BuildCardRows();
                rowsForBatch = pageShown.BatchNumber;
            }
            int count = Math.Max(1,(cardRows.Count + CardLines - 1) / CardLines);
            detailPage = Mathf.Clamp(detailPage,0,count-1);
            for (int i=0; i<CardLines; i++)
            {
                int line = detailPage*CardLines+i;
                string value = line < cardRows.Count ? cardRows[line] : "";
                pageTexts[i].text = value;
                pageTexts[i].color = value.StartsWith("#") ? Color.yellow : Color.white;
            }
            pageNext.interactable = detailPage+1 < count;
            pagePrev.interactable = detailPage > 0;
            cardPageNumber.text = "Card batch " + pageShown.BatchNumber + "   |   " + (detailPage+1) +
                " / " + count + "   |   Sample time " + pageShown.PublishedMs + " ms   |   Auto refresh";
            if (fresh) PageLog("details page=" + detailPage + " rows=" + cardRows.Count);
            else PageLog("navigate snapshot=" + pageShown.BatchNumber + " page=" + detailPage);
        }

        private int[] CardWords(int cmd) { return Words(pageShown,cmd); }
        private void CardRow(string label, object value)
        { cardRows.Add(label + "      " + Convert.ToString(value,CultureInfo.InvariantCulture)); }
        private void CardSection(string title)
        { cardRows.Add("# " + title); }

        private BallyMeterStore.BaselineBatch CardBaseline(string source)
        {
            var baseline = BallyMeterStore.GetLatestBaseline(source,pageScope);
            if (!baseline.valid || !baseline.found) CardRow("Period unavailable",baseline.status);
            return baseline;
        }

        private static ulong? PeriodValue(BallyMeterStore.BaselineBatch baseline,string field,ulong current)
        {
            if (baseline == null) return current;
            var old = baseline.Find(baseline.source,field);
            if (!baseline.valid || !baseline.found || old == null || !old.valid || !old.rawValueParsed ||
                current < old.rawValueU64) return null;
            return current - old.rawValueU64;
        }

        private static string CountText(ulong? value)
        { return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "Unavailable"; }

        private void CardRatios(ulong? bets, ulong? wins)
        {
            if (!bets.HasValue || !wins.HasValue || bets.Value == 0) { CardRow("Hold / Yield","Unavailable"); return; }
            decimal net = (decimal)bets.Value - wins.Value;
            CardRow("Net retention",net);
            CardRow("Hold / Yield",string.Format(CultureInfo.InvariantCulture,"{0:F2}%  /  {1:F2}%",
                net*100m/bets.Value,(decimal)wins.Value*100m/bets.Value));
        }

        private void CardAccounts(bool period)
        {
            var account = BallyCardFieldSources.DecodeGameAccount(CardWords(20016));
            CardSection("20016   Game accounts  /  " + (period ? "Period counters" : "Session totals"));
            if (!account.StructuralValid) { CardRow("Unavailable",account.Error); return; }
            if (account.HasDuplicatePlayerIds) CardRow("Duplicate player IDs","Slot sums only. Player mapping unavailable.");
            if (account.HasNonContiguousOrOutOfOrderIds) CardRow("Seat order","See reported IDs below");
            var baseline = period ? CardBaseline(BallyMeterStore.AccountBaselineSource) : null;
            var bets = PeriodValue(baseline,"bets",(ulong)account.TotalBets);
            var wins = PeriodValue(baseline,"wins",(ulong)account.TotalWins);
            CardRow("Bets / Money wagered",CountText(bets));
            CardRow("Wins / Money won",CountText(wins));
            CardRatios(bets,wins);
            CardRow("Coin in / out",CountText(PeriodValue(baseline,"coinIn",(ulong)account.TotalCoinIn))+" / "+
                CountText(PeriodValue(baseline,"coinOut",(ulong)account.TotalCoinOut)));
            CardRow("Score in / out",CountText(PeriodValue(baseline,"scoreIn",(ulong)account.TotalScoreIn))+" / "+
                CountText(PeriodValue(baseline,"scoreOut",(ulong)account.TotalScoreOut)));
            CardRow("Credit (current, all slots)",account.TotalCredit);
            CardSection("Session by slot   /   ID   /   Coin +/-   /   Score +/-   /   Credit   /   Bets   /   Wins");
            int slot = 0;
            foreach (var p in account.Players)
                CardRow("Slot "+slot++,"ID "+p.PlayerId+"      "+p.CoinIn+" / "+p.CoinOut+"      "+p.ScoreIn+
                    " / "+p.ScoreOut+"      "+p.Credit+"      "+p.Bets+"      "+p.Wins);
        }

        private void CardMeters(bool period, bool bills)
        {
            var m = BallyCardFieldSources.DecodeMeters(CardWords(20509));
            CardSection("20509   Machine meters   /   " + (period ? "Period" : "Lifetime"));
            CardRow("Status   /   sample age",m.Status+"   /   "+m.MaxAgeMs+" ms");
            CardRow("Valid bits (high / low)",m.ValidMaskHigh.ToString("X8")+" / "+m.ValidMaskLow.ToString("X8"));
            var entry = pageShown.Find("cmd20509:primary");
            if (!m.BusinessValid || !entry.BusinessValid)
            { CardRow("Meters unavailable",m.BusinessValid ? entry.BusinessUnavailableReason : m.Error); return; }
            var baseline = period || bills ? CardBaseline(BallyMeterStore.MeterBaselineSource) : null;
            Func<int,ulong?> read = i => m.IsSlotValid(i) ? PeriodValue(period ? baseline : null,"meter."+i,m.Slots[i].Value) : null;
            CardRow("Coin in / out (SAS units)",CountText(read(0))+" / "+CountText(read(1)));
            CardRatios(read(0),read(1));
            CardRow("Games played",CountText(read(5)));
            CardRow("Bill in (meter units)",CountText(read(7)));
            if (bills)
            {
                CardSection("Bill counts   /   lifetime   /   period   (currency unconfirmed)");
                for (int i=19; i<=27; i++)
                    CardRow("Slot "+i,CountText(read(i))+" / "+CountText(m.IsSlotValid(i) ?
                        PeriodValue(baseline,"meter."+i,m.Slots[i].Value) : null));
            }
            CardSection("Meter slot values   /   Unassigned slots have no confirmed unit");
            for (int i=0; i<40; i+=2)
                CardRow("Slot "+i,CountText(read(i))+"                  Slot "+(i+1)+"      "+CountText(read(i+1)));
        }

        private void CardProtocol()
        {
            if (CardWords(20508) != null)
            {
                var p = BallyCardFieldSources.DecodeProtocol20508(CardWords(20508));
                CardSection("20508   Protocol");
                CardRow("Linked / status valid",p.Linked+" / "+p.StatusValid);
                if (!p.BusinessValid) CardRow("Transactions unavailable",p.Error);
                else
                {
                    CardRow("Play / sound enabled",p.PlayEnabled+" / "+p.SoundEnabled);
                    CardRow("AFT lock / handpay pending",p.AftLockState+" / "+p.HandpayPending);
                    CardRow("Cash out / error",p.CashoutState+" / "+p.CashoutError);
                    CardRow("Features","0x"+p.FeatureFlags.ToString("X8"));
                }
                if (p.Word10.HasValue) CardRow("Word 10 (unconfirmed)",p.Word10.Value);
            }
            var device = CardWords(20502);
            if (device != null)
            {
                CardRow("20502   Device result",device[0]);
                if (device[0] == 0)
                {
                    CardRow("Printer status (raw)",device[1]);
                    CardRow("Bill validator (raw)",device.Length > 2 ? device[2].ToString() : "Not returned");
                }
            }
            var io = CardWords(40001);
            if (io != null)
            {
                CardSection("40001   Cabinet inputs");
                CardRow("Printer / bill (raw)",io[5]+" / "+io[6]);
                CardRow("Input high / low",io[11].ToString("X8")+" / "+io[10].ToString("X8"));
                CardRow("Set button (bit 5)",(io[10] & 32) != 0 ? "Down" : "Up");
                CardRow("Door polarity","Unconfirmed. GUI door test is separate.");
            }
        }

        private void BuildCardRows()
        {
            cardRows.Clear();
            string key = pageRow.PageKey;
            bool period = key.EndsWith("Period") && key != "ClearPeriod";
            if (key == "HardMeterSetup") CardRow("Physical meter assignments / increments","Not reported by 20509");
            if (key == "MachineInfo" || key == "DeviceSetup") CardRow("Hardware serial number","Not verified");
            if (key == "CreditSetup") CardRow("Cash out and jurisdiction limits","Not reported by game configuration");
            if (key == "ClearPeriod") CardRow("Period baseline",pageClearResult ?? "Read only until confirmed");
            if (key.EndsWith("History") || key == "SecurityAccounting" || key == "ErrorAccounting")
                CardRow("Card history unavailable","Current state only. No inferred transactions.");
            if (key.StartsWith("Prize")) CardRow("Prize breakdown","Unavailable. Wins include all types.");
            if (CardWords(20509) != null) CardMeters(period,key == "BillAccounting");
            if (CardWords(20503) != null)
                CardRow("20503 legacy check", "41 words, " + CardWords(20503).Count(v => v != 0) + " nonzero. Mapping unverified.");
            CardProtocol();
            if (CardWords(20016) != null) CardAccounts(period);
            var state = CardWords(20105);
            SBoxRouletteState s;
            statePage = cardRows.Count / CardLines;
            if (state != null && SBoxRouletteState.TryDecode(state,out s))
            {
                if (key.StartsWith("Game") || key.StartsWith("Prize"))
                {
                    while (cardRows.Count % CardLines != 0) cardRows.Add("");
                    statePage = cardRows.Count / CardLines;
                }
                CardSection("20105   Current player   /   " + s.Phase + "   /   revision " + s.Revision);
                CardRow("Ledger credit / available credits",s.Credit+" / "+s.AvailableCredits);
                CardRow("Unpaid win / denomination index",s.UnpaidWin+" / "+s.DenominationIndex);
                CardRow("Pocket / win category / feature code",s.Pocket+" / "+s.WinCategory+" / "+s.FeatureKind);
                CardRow("Round wager / base return / final return",s.Wager+" / "+s.BaseReturn+" / "+s.FinalReturn);
                var baseline = period ? CardBaseline(BallyMeterStore.BoardBaselineSource) : null;
                var rounds = PeriodValue(baseline,"rounds",s.Rounds);
                var wins = PeriodValue(baseline,"winningRounds",s.WinningRounds);
                CardRow("Rounds / winning rounds",CountText(rounds)+" / "+CountText(wins));
                CardRow("Double rounds",CountText(PeriodValue(baseline,"doubleRounds",s.DoubleRounds)));
                if (rounds > 0 && wins <= rounds)
                    CardRow("Winning round rate", (wins.Value*100m/rounds.Value).ToString("F2",CultureInfo.InvariantCulture)+"%");
            }
            var hello = CardWords(20100);
            if (hello != null)
            {
                CardSection("20100   Game limits   /   regulatory limits and theoretical RTP unverified");
                CardRow("Player index / coin value",hello[7]+" / "+unchecked((uint)hello[8]));
                CardRow("Math revision / profile / capabilities",hello[4]+" / "+hello[5]+" / "+hello[6]);
                CardRow("Maximum per spot / total bet",hello[10]+" / "+hello[11]);
            }
            var cfg = CardWords(20002);
            if (cfg != null)
            {
                CardSection("20002   Card configuration");
                CardRow("Machine ID / ID lock / line",cfg[6]+" / "+cfg[15]+" / "+cfg[7]);
                CardRow("Coin value / min bet / max bet",cfg[11]+" / "+cfg[13]+" / "+cfg[12]);
                CardRow("Bet units (min / mid / max)",cfg[20]+" / "+cfg[21]+" / "+cfg[22]);
                CardRow("Gear / difficulty / odds / cut odds",cfg[2]+" / "+cfg[3]+" / "+cfg[4]+" / "+cfg[41]);
                CardRow("Win lock / player lock / loss lock",cfg[5]+" / "+cfg[29]+" / "+cfg[30]);
                CardRow("Limit bets-wins / return score",cfg[18]+" / "+cfg[19]);
                CardRow("Bet switches",string.Join("   ",cfg.Skip(35).Take(6)));
                CardRow("Ticket mode / value / score",cfg[8]+" / "+cfg[9]+" / "+cfg[10]);
                CardRow("Score up unit / print mode / pulse",cfg[23]+" / "+cfg[24]+" / "+cfg[31]);
            }
            var ver = CardWords(54);
            if (ver != null) CardRow("54   Firmware",new string(ver.Select(v => (char)v).ToArray()).TrimEnd((char)0));
            var st = CardWords(20001);
            if (st != null)
            {
                CardSection("20001   Board status");
                CardRow("Activation reason / machine ID set",(st[0]&15)+" / "+((st[0]&16)!=0));
                CardRow("Printer / jackpot / minutes / win lock",(st[1]&255)+" / "+st[2]+" / "+st[3]+" / "+st[4]);
                for (int i=8;i<st.Length;i+=6)
                    CardRow("ID "+st[i]+"   Score / wins / max / box / flags",
                        st[i+1]+" / "+st[i+2]+" / "+st[i+3]+" / "+st[i+4]+" / "+st[i+5].ToString("X8"));
            }
            CardSection("Source receipt times   /   monotonic milliseconds");
            foreach (var entry in pageShown.Entries.OrderBy(e => e.Command))
                CardRow(entry.Command.ToString(),entry.ReceivedMs+"   "+entry.BusinessUnavailableReason);
        }
    }
}
#endif
