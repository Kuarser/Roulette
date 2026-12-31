using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    // Reference-style Bally Alpha2 green accounting screens. When the SBox
    // 20509 meter path is unavailable, real local session counters are shown
    // against the Alpha2 labels; SBox-only sub-ledgers remain "—" rather than
    // being invented.
    public sealed partial class RouletteGame
    {
        private sealed class BallyAccountingLine
        {
            public string label, value;
            public int indent;
            public bool gapBefore;
            public BallyAccountingLine(string label, string value, int indent = 0, bool gapBefore = false)
            { this.label = label; this.value = value; this.indent = indent; this.gapBefore = gapBefore; }
        }

        private static Texture2D ballyAccountingBackgroundTexture;

        private static Texture2D BallyAccountingBackgroundTexture()
        {
            if (ballyAccountingBackgroundTexture != null) return ballyAccountingBackgroundTexture;
            Texture2D texture = new Texture2D(1, 128, TextureFormat.RGBA32, false);
            texture.name = "Bally accounting green gradient";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Color top = new Color32(0, 124, 0, 255);
            Color mid = new Color32(0, 82, 0, 255);
            Color bottom = new Color32(0, 3, 0, 255);
            for (int y = 0; y < 128; ++y)
            {
                float t = y / 127f;
                Color c = t < 0.45f ? Color.Lerp(bottom, mid, t / 0.45f) :
                    Color.Lerp(mid, top, (t - 0.45f) / 0.55f);
                texture.SetPixel(0, y, c);
            }
            texture.Apply(false, true);
            ballyAccountingBackgroundTexture = texture;
            return texture;
        }

        private static string BallyAccountingMoney(long cents)
        {
            try { return BallyHistoryMoney(cents, true); }
            catch (OverflowException) { return "—"; }
        }

        private static long BallyAccountingCents(long units, long denomination)
        {
            if (units == 0) return 0;
            if (denomination <= 0) denomination = 1;
            if (units > long.MaxValue / denomination || units < long.MinValue / denomination) return 0;
            return checked(units * denomination);
        }

        private static string BallyAccountingPercent(long numerator, long denominator)
        {
            return BallyAccountingRules.Percent(numerator, denominator);
        }

        private static string BallyAccountingMeasuredMoney(BallyMeasuredValue value, long denomination = 1)
        {
            if (!value.Available) return "—";
            return BallyAccountingMoney(BallyAccountingCents(value.value, denomination));
        }

        private static string BallyAccountingMeasuredPercent(BallyMeasuredValue numerator, BallyMeasuredValue denominator)
        {
            if (!numerator.Available || !denominator.Available || denominator.value <= 0) return "—";
            return BallyAccountingPercent(numerator.value, denominator.value);
        }

        private void DrawBallyAccountingPage(string titleText, bool period, float h)
        {
            // [NO_SBOX_SOURCE] Machine Master/Period: only 20509 slots 0/1/5/7/19..27 are verified.
            // Promo/coupon/transfer/attendant-paid/voucher/physical and weighted-payback fields
            // below have no confirmed algorithm-card field mapping; they stay as dashed placeholders.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), titleText, 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            var meters = ReadBallyMachineMeters(period);
            string sourceNote = BallyMeterSourceStatus() +
                (period ? " · Period needs a valid baseline per slot" : " · Machine counters in SAS units");
            int totalPages = 2;
            int page = Mathf.Clamp(cabinetPage, 0, totalPages - 1);
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>();
            if (page == 0)
            {
                lines.Add(new BallyAccountingLine("Coin In (wagered units)", BallyAccountingRules.MeterText(meters.CoinIn)));
                // [NO_SBOX_SOURCE] No verified algorithm-card promo/transfer/weighted-payback fields.
                lines.Add(new BallyAccountingLine("Cash Promo Played (Sub Total)", "—"));
                lines.Add(new BallyAccountingLine("Non Cash Promo Played (Sub Total)", "—"));
                lines.Add(new BallyAccountingLine("Coin Out (returned units)", BallyAccountingRules.MeterText(meters.CoinOut), 0, true));
                lines.Add(new BallyAccountingLine("Money Won (returned units)", BallyAccountingRules.MeterText(meters.CoinOut)));
                lines.Add(new BallyAccountingLine("Machine Hold %", meters.Hold, 0, true));
                lines.Add(new BallyAccountingLine("Machine Yield %", meters.Yield));
                lines.Add(new BallyAccountingLine("Machine Weighted Average Theoretical Payback", "—"));
                lines.Add(new BallyAccountingLine("Total In", "—", 0, true));
                lines.Add(new BallyAccountingLine("Physical Coin In", "—", 1));
                lines.Add(new BallyAccountingLine("Bill In", BallyAccountingRules.MeterText(meters.Bills), 1));
                lines.Add(new BallyAccountingLine("Voucher In", "—", 1));
                lines.Add(new BallyAccountingLine("Cash Voucher In", "—", 2));
                lines.Add(new BallyAccountingLine("Cash Promo Coupon In", "—", 2));
                lines.Add(new BallyAccountingLine("Coupon Promotion In", "—", 1));
                lines.Add(new BallyAccountingLine("Total Transfer In", "—", 1));
                lines.Add(new BallyAccountingLine("Total Out", "—", 0, true));
                lines.Add(new BallyAccountingLine("Physical Coin Out", "—", 1));
                lines.Add(new BallyAccountingLine("Cash Voucher Out", "—", 1));
                lines.Add(new BallyAccountingLine("Cash Promo Coupon Out", "—", 1));
                lines.Add(new BallyAccountingLine("Coupon Promotion Out", "—", 1));
                lines.Add(new BallyAccountingLine("Attendant Paid Jackpots", "—", 1));
                lines.Add(new BallyAccountingLine("Jackpot Vouchers Out", "—", 1));
                lines.Add(new BallyAccountingLine("Attendant Paid Cancelled Credits", "—", 1));
                // [NO_SBOX_SOURCE] Physical coin, voucher, attendant-paid and transfer-out fields
                // have no verified algorithm-card response mapping.
                lines.Add(new BallyAccountingLine("Total Transfer Out", "—", 1));
            }
            else
            {
                lines.Add(new BallyAccountingLine("SBox 20509", period ? "Period delta" : "Machine meters"));
                lines.Add(new BallyAccountingLine("Coin In", BallyAccountingRules.MeterText(meters.CoinIn)));
                lines.Add(new BallyAccountingLine("Coin Out", BallyAccountingRules.MeterText(meters.CoinOut)));
                lines.Add(new BallyAccountingLine("Net SAS units (Out - In)", meters.Net));
                lines.Add(new BallyAccountingLine("Total Games Played", BallyAccountingRules.MeterText(meters.Games, true)));
                lines.Add(new BallyAccountingLine("Machine Hold %", meters.Hold));
                lines.Add(new BallyAccountingLine("Machine Yield %", meters.Yield));
                if (session != null)
                {
                    var wagered = BallyLocalMoneyCentsMeasured("wagered", session.WageredCents, period);
                    var returned = BallyLocalMoneyCentsMeasured("returned", session.ReturnedCents, period);
                    lines.Add(new BallyAccountingLine("Local session only", period ? "Local period" : "Local totals", 0, true));
                    lines.Add(new BallyAccountingLine("Local wagered", BallyAccountingMeasuredMoney(wagered)));
                    lines.Add(new BallyAccountingLine("Local returned", BallyAccountingMeasuredMoney(returned)));
                    lines.Add(new BallyAccountingLine("Local net (returned - wagered)", BallyAccountingMeasuredMoney(BallyAccountingRules.Net(returned, wagered))));
                    lines.Add(new BallyAccountingLine("Local Hold %", wagered.Available && returned.Available
                        ? BallyAccountingRules.Hold(wagered.value, returned.value) : "—"));
                    lines.Add(new BallyAccountingLine("Local Yield %", BallyAccountingMeasuredPercent(returned, wagered)));
                    lines.Add(new BallyAccountingLine("Local games", BallyAccountingRules.Format(BallyLocalValueMeasured("rounds", session.Rounds, period))));
                    lines.Add(new BallyAccountingLine("Local winning games", BallyAccountingRules.Format(BallyLocalValueMeasured("wins", session.Wins, period))));
                    lines.Add(new BallyAccountingLine("Local double rounds", BallyAccountingRules.Format(BallyLocalValueMeasured("doubleRounds", session.DoubleRounds, period))));
                    lines.Add(new BallyAccountingLine("Local credit (current)", BallyAccountingMoney(BallyAccountingCents(session.Credit, session.Denomination))));
                    lines.Add(new BallyAccountingLine("Local current bet", BallyAccountingMoney(BallyAccountingCents(session.TotalBet, session.Denomination))));
                    lines.Add(new BallyAccountingLine("Local denomination / chip", session.Denomination + " / " + session.Chip));
                }
            }
            float rowY = 68f;
            for (int i = 0; i < lines.Count; ++i)
            {
                BallyAccountingLine line = lines[i];
                if (line.gapBefore) rowY += 26f;
                float x = 68f + line.indent * 28f;
                Text label = UiText(cabinetScreen, new Rect(x, rowY, 560f - line.indent * 28f, 24),
                    line.label, 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(600, rowY, 245, 24), line.value, 18, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                rowY += 26f;
            }
            UiText(cabinetScreen, new Rect(68, 842, 760, 16), sourceNote, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(670, h - 64, 116, 56), page == 0 ? "Next" : "Prev",
                "red-120x60", () => {
                    cabinetPage = page == 0 ? 1 : 0;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyGameAccountingPage(string titleText, bool period, float h)
        {
            // [NO_SBOX_SOURCE] Game Master/Period: verified 20016 fields are Bets/Wins/CoinIn/CoinOut/
            // ScoreIn/ScoreOut/Credit. Bally-only categories without a card mapping remain dashed;
            // other fallback labels are computed from local session data and are not card values.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally game accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), titleText, 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            BallyMeasuredValue wagered = BallyMeasuredValue.Invalid(BallyValueState.MissingSource, "no local session");
            BallyMeasuredValue returned = wagered, rounds = wagered, wins = wagered, doubleRounds = wagered;
            BallyMeasuredValue wageredCents = wagered, returnedCents = wagered;
            long denomination = 1;
            if (session != null)
            {
                wagered = BallyLocalValueMeasured("wagered", session.Wagered, period);
                returned = BallyLocalValueMeasured("returned", session.Returned, period);
                wageredCents = BallyLocalMoneyCentsMeasured("wagered", session.WageredCents, period);
                returnedCents = BallyLocalMoneyCentsMeasured("returned", session.ReturnedCents, period);
                rounds = BallyLocalValueMeasured("rounds", session.Rounds, period);
                wins = BallyLocalValueMeasured("wins", session.Wins, period);
                doubleRounds = BallyLocalValueMeasured("doubleRounds", session.DoubleRounds, period);
                denomination = session.Denomination > 0 ? session.Denomination : 1;
            }
            BallyMeasuredValue lost = BallyAccountingRules.Net(rounds, wins);
            string hold = wageredCents.Available && returnedCents.Available
                ? BallyAccountingRules.Hold(wageredCents.value, returnedCents.value) : "—";
            string yield = BallyAccountingMeasuredPercent(returnedCents, wageredCents);
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("20016 unavailable", "Local session only"),
                new BallyAccountingLine("Coin In (local wagered)", BallyAccountingMeasuredMoney(wageredCents)),
                new BallyAccountingLine("Money Won (local returns)", BallyAccountingMeasuredMoney(returnedCents)),
                new BallyAccountingLine("Coin Out (local returns)", BallyAccountingMeasuredMoney(returnedCents)),
                // [NO_SBOX_SOURCE] No verified field for jackpot won, theoretical payback,
                // progressive/external/attendant-paid categories, or Double Up counters.
                new BallyAccountingLine("Jackpot Won (Jackpots)", "—"),
                new BallyAccountingLine("Game Hold %", hold),
                new BallyAccountingLine("Game Yield %", yield),
                new BallyAccountingLine("Game Theoretical Payback", "—"),
                new BallyAccountingLine("Total Games Played", BallyAccountingRules.Format(rounds)),
                new BallyAccountingLine("Total Games Won", BallyAccountingRules.Format(wins)),
                new BallyAccountingLine("Total Games Lost", BallyAccountingRules.Format(lost)),
                new BallyAccountingLine("Total Machine Paid Paytable Wins", "—"),
                new BallyAccountingLine("Total Machine Paid Progressive Wins", "—"),
                new BallyAccountingLine("Total Machine Paid External Bonus Wins", "—"),
                new BallyAccountingLine("Total Attendant Paid Paytable Wins", "—"),
                new BallyAccountingLine("Total Attendant Paid Progressive Wins", "—"),
                new BallyAccountingLine("Total Attendant Paid External Bonus Wins", "—"),
                new BallyAccountingLine("Double Up Money Played", "—"),
                new BallyAccountingLine("Double Up Money Won", "—"),
                new BallyAccountingLine("Double Up Hold %", "—"),
                new BallyAccountingLine("Double Up Yield %", "—"),
                new BallyAccountingLine("Total Double Up Games Played", BallyAccountingRules.Format(doubleRounds)),
                new BallyAccountingLine("Double Up Games Won", "—"),
                new BallyAccountingLine("Double Up Games Lost", "—")
            };
            BallyCardAccountTotals cardAccount;
            bool cardAccountMode = BallyCardTryAccountTotals(period, out cardAccount);
            if (cardAccountMode)
                lines = BallyCardGameAccountingLines(period, cardAccount);
            if (useBoardSession && !cardAccountMode)
                lines = new List<BallyAccountingLine> { new BallyAccountingLine("20016 account", "Unavailable") };
            float rowY = 68f;
            for (int i = 0; i < lines.Count; ++i)
            {
                BallyAccountingLine line = lines[i];
                Text label = UiText(cabinetScreen, new Rect(68f, rowY, 560f, 24), line.label, 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(600, rowY, 245, 24), line.value, 18, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                rowY += 26f;
            }
            string footerHeadline = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : (cardAccountMode ? "SBox 20016 · Algorithm Card Account" : "Game Number 1");
            Text footerHeading = UiText(cabinetScreen, new Rect(0, 836, width, 22), footerHeadline, 17,
                new Color(1f, 0.93f, 0.25f, 1f));
            footerHeading.alignment = TextAnchor.MiddleCenter;
            footerHeading.fontStyle = FontStyle.Bold;
            string footerProfile = session != null && session.Profile != null &&
                !string.IsNullOrEmpty(session.Profile.Id) ? session.Profile.Id : "—";
            if (cardAccountMode)
                footerProfile = period
                    ? (cardAccount.PeriodDeltaApplied ? "Period delta from Clear Period baseline" : "— = unavailable · " + cardAccount.PeriodUnavailableReason)
                    : "Card-session cumulative · read-only";
            Text footerSerial = UiText(cabinetScreen, new Rect(0, 858, width, 20), footerProfile, 16,
                new Color(1f, 0.93f, 0.25f, 1f));
            footerSerial.alignment = TextAnchor.MiddleCenter;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(360, h - 64, 116, 56), "Next\nGame ID",
                "red-120x60", () => {
                    ballyNotice = useBoardSession ? "Single roulette game" : "Next Game ID: local game 1 only";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(520, h - 64, 116, 56), "Game\nState",
                "red-120x60", () => {
                    string state = session == null ? "Unavailable" :
                        (session.SpinPending ? "Spin pending" : "Ready");
#if UNITY_ANDROID && !UNITY_EDITOR
                    if (TryBallyBoardState(out var shown)) state = shown.Phase + " / rev " + shown.Revision;
#endif
                    ballyNotice = "Game State: " + state;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(680, h - 64, 116, 56), "Wager\nCategory",
                "red-120x60", () => {
                    ballyNotice = useBoardSession ? "20016 provides totals only" : "Wager Category: local roulette ledger";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private List<BallyAccountingLine> BallyCardGameAccountingLines(bool period, BallyCardAccountTotals a)
        {
            long displayCredit = a.Credit;
            string creditText = displayCredit.ToString("N0", CultureInfo.InvariantCulture);
            long net = a.Bets - a.Wins;
            string field(int i, long value) { return a.HasField(i) ? num(value) : "—"; }
            string num(long v) { return v.ToString("N0", CultureInfo.InvariantCulture); }
            var lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("Source", "SBox 20016 (card)"),
                new BallyAccountingLine("Scope", period ? (a.PeriodDeltaApplied ? "Period delta" : "Partial / no baseline") : "Card session total"),
                // 20016 exposes eight account records; a non-zero record is not proof that the player is online.
                new BallyAccountingLine("Non-zero card account slots", a.ActivePlayers.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Bets / Money Wagered", field(5, a.Bets), 0, true),
                new BallyAccountingLine("Wins / Money Won", field(6, a.Wins)),
                new BallyAccountingLine("Net Hold (Bets - Wins)", a.HasWagerPair ? num(net) : "—"),
                new BallyAccountingLine("Game Hold %", a.HasWagerPair ? BallyAccountingRules.Hold(a.Bets, a.Wins) : "—"),
                new BallyAccountingLine("Game Yield %", a.HasWagerPair ? BallyAccountingPercent(a.Wins, a.Bets) : "—"),
                new BallyAccountingLine("Coin In (card)", field(0, a.CoinIn), 0, true),
                new BallyAccountingLine("Coin Out (card)", field(1, a.CoinOut)),
                new BallyAccountingLine("Score In (card)", field(2, a.ScoreIn)),
                new BallyAccountingLine("Score Out (card)", field(3, a.ScoreOut)),
                new BallyAccountingLine("Credit (current balance)", creditText),
                new BallyAccountingLine("20001 status", BallyCardStatusSourceStatus, 0, true),
                new BallyAccountingLine("Jackpot (20001)", BallyCardStatusCodeValue(BallyCardJackpotValue)),
                new BallyAccountingLine("Remain minutes (20001)", BallyCardStatusCodeText(BallyCardRemainMinutes.ToString(CultureInfo.InvariantCulture))),
                new BallyAccountingLine("Win-lock balance (20001)", BallyCardStatusCodeValue(BallyCardWinLockValue)),
                new BallyAccountingLine("Units", "Card units (not currency)", 0, true),
                new BallyAccountingLine("Note", "20016 result=0 · 8 slots")
            };
            return lines;
        }

        private static string BallyCardStatusCodeText(string value)
        {
            // Only a real 20001 reply with a real receive time is fresh; mirror
            // reads from SBoxIdea are labelled cache and never extend validity.
            if (BallyCardStatusFresh) return value;
            if (BallyCardStatusIsCache) return value + " (cached)";
            return "—";
        }

        private static string BallyCardStatusCodeValue(long value)
        {
            return BallyCardStatusCodeText(value.ToString("N0", CultureInfo.InvariantCulture));
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private List<BallyAccountingLine> PublishedPrizeLines(bool period)
        {
            TryBallyBoardState(out var state);
            var basis = period ? BallyMeterStore.GetLatestBaseline(BallyMeterStore.BoardBaselineSource, pageScope) : null;
            var rounds = PeriodValue(basis, "rounds", state.Rounds);
            var wins = PeriodValue(basis, "winningRounds", state.WinningRounds);
            var doubles = PeriodValue(basis, "doubleRounds", state.DoubleRounds);
            BallyCardTryAccountTotals(period, out var total);
            return new List<BallyAccountingLine> {
                new BallyAccountingLine("Winning Games", CountText(wins)),
                new BallyAccountingLine("Games Played", CountText(rounds)),
                new BallyAccountingLine("Returned (all seats, card units)", total != null && total.HasField(6) ? total.Wins.ToString("N0") : "—"),
                new BallyAccountingLine("Wagered (all seats, card units)", total != null && total.HasField(5) ? total.Bets.ToString("N0") : "—"),
                new BallyAccountingLine("Prize Rate", rounds > 0 && wins <= rounds ?
                    (wins.Value * 100m / rounds.Value).ToString("F2", CultureInfo.InvariantCulture) + "%" : "—", 0, true),
                new BallyAccountingLine("Average Return / Win", "—"),
                new BallyAccountingLine("Double Rounds", CountText(doubles)),
                new BallyAccountingLine("Current Total Bet", state.TotalBet.ToString(), 0, true),
                new BallyAccountingLine("Unpaid Win", state.UnpaidWin.ToString()),
                new BallyAccountingLine("Win Category (raw)", state.WinCategory.ToString()),
                new BallyAccountingLine("Data Source", "SBox 20105 / 20016")
            };
        }
#endif

        private void DrawBallyPrizeAccountingPage(string titleText, bool period, float h)
        {
            // [NO_SBOX_SOURCE] Prize Master/Period: no verified algorithm-card prize query/reply;
            // only local roulette session prize counters are available.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally prize accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), titleText, 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            BallyMeasuredValue wagered = BallyMeasuredValue.Invalid(BallyValueState.MissingSource, "no local session");
            BallyMeasuredValue returned = wagered, rounds = wagered, wins = wagered, doubleRounds = wagered;
            BallyMeasuredValue wageredCents = wagered, returnedCents = wagered;
            long totalBet = 0;
            long denomination = 1, chip = 1;
            if (session != null)
            {
                wagered = BallyLocalValueMeasured("wagered", session.Wagered, period);
                returned = BallyLocalValueMeasured("returned", session.Returned, period);
                wageredCents = BallyLocalMoneyCentsMeasured("wagered", session.WageredCents, period);
                returnedCents = BallyLocalMoneyCentsMeasured("returned", session.ReturnedCents, period);
                rounds = BallyLocalValueMeasured("rounds", session.Rounds, period);
                wins = BallyLocalValueMeasured("wins", session.Wins, period);
                doubleRounds = BallyLocalValueMeasured("doubleRounds", session.DoubleRounds, period);
                totalBet = session.TotalBet;
                denomination = session.Denomination > 0 ? session.Denomination : 1;
                chip = session.Chip;
            }
            string rate = BallyAccountingMeasuredPercent(wins, rounds);
            string average = wins.Available && wins.value > 0 && returnedCents.Available
                ? BallyAccountingMoney((returnedCents.value + wins.value / 2) / wins.value) : "—";
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("Winning Games", BallyAccountingRules.Format(wins)),
                new BallyAccountingLine("Money Returned", BallyAccountingMeasuredMoney(returnedCents)),
                new BallyAccountingLine("Money Wagered", BallyAccountingMeasuredMoney(wageredCents)),
                new BallyAccountingLine("Prize Rate", rate, 0, true),
                new BallyAccountingLine("Average Return / Win", average),
                new BallyAccountingLine("Double Rounds", BallyAccountingRules.Format(doubleRounds)),
                new BallyAccountingLine("Current Total Bet", BallyAccountingMoney(BallyAccountingCents(totalBet, denomination)), 0, true),
                new BallyAccountingLine("Denomination / Chip", denomination + " / " + chip),
                new BallyAccountingLine("SBox prize accounting", "Unavailable", 0, true),
                new BallyAccountingLine("Data Source", "Local roulette session prize ledger")
            };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null) lines = PublishedPrizeLines(period);
#endif
            float rowY = 68f;
            for (int i = 0; i < lines.Count; ++i)
            {
                BallyAccountingLine line = lines[i];
                if (line.gapBefore) rowY += 26f;
                Text label = UiText(cabinetScreen, new Rect(68f, rowY, 560f, 24), line.label, 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(600, rowY, 245, 24), line.value, 18, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                rowY += 26f;
            }
            string note = useBoardSession ? "Card accounts and current player rounds  ·  Prize categories unavailable" : period
                ? "Local period delta  ·  SBox prize accounting unavailable"
                : "Local roulette session prize ledger  ·  SBox prize accounting unavailable";
            UiText(cabinetScreen, new Rect(68, 842, 760, 16), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallySecurityAccountingPage(float h)
        {
            // [NO_SBOX_SOURCE] Security Accounting: no verified algorithm-card security-audit or
            // door/power telemetry response; local session and login audit are shown instead.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally security accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Security Accounting", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            int page = Mathf.Clamp(cabinetPage, 0, 2);
            string[][] leftGroups;
            string[][] rightGroups;
            if (page == 0)
            {
                leftGroups = new[] {
                    new[] { "Main door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Coin drop door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Bill Validator door", "Last open", "Last close", "Open count", "Games since last" }
                };
                rightGroups = new[] {
                    new[] { "Bill Stacker access", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Logic door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Stacker door", "Last open", "Last close", "Open count", "Games since last" }
                };
            }
            else if (page == 1)
            {
                leftGroups = new[] {
                    new[] { "Last power fail", "Last power fail", "Last power on", "Power off duration", "Games since last" },
                    new[] { "Belly door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Main Hood door", "Last open", "Last close", "Open count", "Games since last" }
                };
                rightGroups = new[] {
                    new[] { "Machine Meters", "Master last reset", "Period last reset", "Master reset count", "Period reset count" },
                    new[] { "Middle door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Upper door", "Last open", "Last close", "Open count", "Games since last" }
                };
            }
            else
            {
                leftGroups = new[] {
                    new[] { "Deck Access Door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Bonus Topbox Door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Spare Door", "Last open", "Last close", "Open count", "Games since last" }
                };
                rightGroups = new string[0][];
            }
            DrawBallySecurityGroups(leftGroups, 16f, 500f, 300f, 200f, false);
            if (rightGroups.Length > 0)
                DrawBallySecurityGroups(rightGroups, 540f, 1014f, 780f, 234f, false);
            string localSession;
#if UNITY_ANDROID && !UNITY_EDITOR
            localSession = cabinetLevel > 0
                ? "Level " + cabinetLevel + "  ·  expires in " +
                    Mathf.Max(0, Mathf.CeilToInt(cabinetSessionDeadline - Time.realtimeSinceStartup)) + " s"
                : "Not logged in";
            string currentPath = string.IsNullOrEmpty(cabinetPath) ? "/" : cabinetPath;
#else
            localSession = "Editor / PC preview session";
            string currentPath = "—";
#endif
            string lastLoginMethod = PlayerPrefs.GetString("CabinetBally.Audit.LastLoginMethod", "No local login recorded");
            string lastLoginAt = BallyLocalTimestamp("CabinetBally.Audit.LastLoginAtTicks");
            int lastLoginLevel = PlayerPrefs.GetInt("CabinetBally.Audit.LastLoginLevel", 0);
            int loginCount = PlayerPrefs.GetInt("CabinetBally.Audit.LoginCount", 0);
            UiText(cabinetScreen, new Rect(16f, 642f, 988f, 22f),
                "Local session: " + localSession + "  ·  Path: " + currentPath, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(16f, 670f, 988f, 22f),
                "Last login: " + lastLoginMethod + "  ·  " + lastLoginAt, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(16f, 698f, 988f, 22f),
                "Last login level: " + lastLoginLevel + "  ·  Local login count: " + loginCount, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(16f, 726f, 988f, 22f),
                "SBox security audit history awaits integration.", 14,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(16, 842, 960, 16),
                "SBox door and power telemetry unavailable  ·  local session and login audit shown below", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            if (page > 0)
                CabinetButton(new Rect(304, h - 64, 116, 56), "Previous\npage",
                    "red-120x60", () => {
                        cabinetPage = page - 1;
                        DrawCabinetPage();
                    });
            if (page < 2)
                CabinetButton(new Rect(670, h - 64, 116, 56), "Next\npage",
                    "red-120x60", () => {
                        cabinetPage = page + 1;
                        DrawCabinetPage();
                    });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallySecurityGroups(string[][] groups, float labelX, float valueRightEdge,
            float valueX, float valueWidth, bool powerGroup)
        {
            float y = 96f;
            for (int g = 0; g < groups.Length; ++g)
            {
                string[] rows = groups[g];
                Text group = UiText(cabinetScreen, new Rect(labelX, y, 260, 24), rows[0], 17, Color.white);
                group.alignment = TextAnchor.MiddleLeft;
                group.fontStyle = FontStyle.Bold;
                y += 32f;
                for (int i = 1; i < rows.Length; ++i)
                {
                    Text label = UiText(cabinetScreen, new Rect(labelX + 12f, y, 230, 24), rows[i], 16, Color.white);
                    label.alignment = TextAnchor.MiddleLeft;
                    label.fontStyle = FontStyle.Bold;
                    Text value = UiText(cabinetScreen, new Rect(valueX, y, valueWidth, 24), "—", 16, Color.white);
                    value.alignment = TextAnchor.MiddleRight;
                    value.fontStyle = FontStyle.Bold;
                    y += 32f;
                }
                y += powerGroup && g == 0 ? 16f : 16f;
            }
        }

        private void DrawBallyErrorAccountingPage(float h)
        {
            // [NO_SBOX_SOURCE] Error Accounting: no verified algorithm-card hardware error-meter
            // response; only the local client error journal is available.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally error accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Error Accounting", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels =
            {
                "Coin in jams", "Coin in tampers", "Coin in Device errors",
                "Coin in System errors", "Coin Mechanism Disconnected",
                "Coin Lockout Malfunctions", "Bill in jams", "Bills rejected",
                "Mechanical meter disconnects", "Touch screen errors",
                "Bill validator errors", "Hopper empty", "Hopper coin out jam",
                "Printer jams", "Printer errors"
            };
            float y = 86f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(30f, y, 470f, 24), labels[i], 17, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(380f, y, 170f, 24), "—", 17, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                y += 32f;
            }
            int localFailures = PlayerPrefs.GetInt("CabinetBally.Errors.Count", 0);
            string lastSource = PlayerPrefs.GetString("CabinetBally.Errors.LastSource", "No local failures recorded");
            string lastMessage = PlayerPrefs.GetString("CabinetBally.Errors.LastMessage", "—");
            string lastAt = BallyLocalTimestamp("CabinetBally.Errors.LastAtTicks");
            int oosChanges = PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0);
            string boardStatus;
#if UNITY_ANDROID && !UNITY_EDITOR
            boardStatus = string.IsNullOrEmpty(boardMessage) ? "—" : boardMessage;
#else
            boardStatus = "Editor preview";
#endif
            UiText(cabinetScreen, new Rect(30f, 650f, 960f, 22f),
                "Local login failures: " + localFailures + "  ·  Last source: " + lastSource, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(30f, 678f, 960f, 22f),
                "Last failure: " + lastMessage, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(30f, 706f, 960f, 22f),
                "Last failure time: " + lastAt, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(30f, 734f, 960f, 22f),
                "Out Of Service changes: " + oosChanges + "  ·  Board status: " + boardStatus, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(30f, 762f, 960f, 22f),
                "Local error journal shown  ·  SBox hardware error meters unavailable", 13,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            string note = "SBox hardware error meters unavailable  ·  local operator/login audit count: " +
                localFailures.ToString(CultureInfo.InvariantCulture);
            UiText(cabinetScreen, new Rect(30f, 842f, 960f, 16), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyClearPeriodPage(float h)
        {
            // Clear Period stores a versioned baseline snapshot and clears local
            // PeriodBill in one transaction. No physical meter reset is sent.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally clear period green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Clear Period Meters", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            BallyClearPeriodSource scope = BallyClearPeriodConfiguredSources();
            string scopeText = BallyClearPeriodRules.DescribeSources(scope);
            BallyClearPeriodPhase phase = BallyClearPeriodCurrentPhase;
            bool waiting = phase == BallyClearPeriodPhase.Draining ||
                phase == BallyClearPeriodPhase.Isolating ||
                phase == BallyClearPeriodPhase.AwaitingReplies ||
                phase == BallyClearPeriodPhase.Holding;
            bool finished = phase == BallyClearPeriodPhase.Succeeded ||
                phase == BallyClearPeriodPhase.Failed ||
                phase == BallyClearPeriodPhase.Cancelled;
            if (ballyConfirm == "clearPeriod")
            {
                if (waiting)
                {
                    RawImage modal = UiImage(cabinetScreen, new Rect(160, 180, 760, 220),
                        Texture2D.whiteTexture, "Clear period waiting modal");
                    modal.color = new Color32(0, 0, 0, 235);
                    Text waitingTitle = UiText(cabinetScreen, new Rect(160, 200, 760, 32),
                        "Clear Period in Progress", 22, Color.white);
                    waitingTitle.alignment = TextAnchor.MiddleCenter;
                    waitingTitle.fontStyle = FontStyle.Bold;
                    Text waitingStatus = UiText(cabinetScreen, new Rect(190, 250, 700, 28),
                        string.IsNullOrEmpty(BallyClearPeriodMessage) ? "Waiting for required snapshots" : BallyClearPeriodMessage,
                        16, new Color(1f, 0.9f, 0.55f, 1f));
                    waitingStatus.alignment = TextAnchor.MiddleCenter;
                    Text waitingNote = UiText(cabinetScreen, new Rect(190, 296, 700, 52),
                        "Confirm is disabled while this operation waits for fresh replies.\nLeaving this page cancels without changing any baseline or PeriodBill.",
                        14, Color.white);
                    waitingNote.alignment = TextAnchor.MiddleCenter;
                }
                else if (finished)
                {
                    string resultTitle = phase == BallyClearPeriodPhase.Succeeded
                        ? "Clear Period Complete"
                        : phase == BallyClearPeriodPhase.Cancelled
                            ? "Clear Period Cancelled" : "Clear Period Failed";
                    RawImage modal = UiImage(cabinetScreen, new Rect(150, 170, 780, 260),
                        Texture2D.whiteTexture, "Clear period result modal");
                    modal.color = new Color32(0, 0, 0, 240);
                    Text resultHeading = UiText(cabinetScreen, new Rect(150, 192, 780, 36),
                        resultTitle, 23, Color.white);
                    resultHeading.alignment = TextAnchor.MiddleCenter;
                    resultHeading.fontStyle = FontStyle.Bold;
                    string detail = phase == BallyClearPeriodPhase.Succeeded
                        ? ballyClearPeriodResult : BallyClearPeriodMessage;
                    Text resultDetail = UiText(cabinetScreen, new Rect(180, 244, 720, 88),
                        string.IsNullOrEmpty(detail) ? "No Clear Period result is available." : detail,
                        15, new Color(1f, 0.9f, 0.55f, 1f));
                    resultDetail.alignment = TextAnchor.MiddleCenter;
                    UiText(cabinetScreen, new Rect(180, 350, 720, 44),
                        "Scope: " + scopeText + "\nOnly a committed complete snapshot changes the period baseline or PeriodBill.",
                        13, Color.white).alignment = TextAnchor.MiddleCenter;
                }
                else
                {
                    RawImage modal = UiImage(cabinetScreen, new Rect(170, 120, 740, 360),
                        Texture2D.whiteTexture, "Clear period confirmation modal");
                    modal.color = new Color32(0, 0, 0, 245);
                    Text line1 = UiText(cabinetScreen, new Rect(190, 140, 700, 28),
                        "Clear Period will reset the period baseline for every required source:", 17, Color.white);
                    line1.alignment = TextAnchor.MiddleCenter;
                    line1.fontStyle = FontStyle.Bold;
                    Text scopeLine = UiText(cabinetScreen, new Rect(190, 178, 700, 48),
                        scopeText, 16, new Color(1f, 0.9f, 0.55f, 1f));
                    scopeLine.alignment = TextAnchor.MiddleCenter;
                    Text line2 = UiText(cabinetScreen, new Rect(190, 238, 700, 64),
                        "All required snapshots are validated first, then the new baseline batch,\nlocal PeriodBill clear and Clear Period audit row commit in one transaction.\nA timeout, partial reply, invalid slot or unwritable database leaves everything unchanged.",
                        14, Color.white);
                    line2.alignment = TextAnchor.MiddleCenter;
                    Text line3 = UiText(cabinetScreen, new Rect(190, 314, 700, 34),
                        "Machine lifetime meters are NOT physically cleared.\nDo you want to continue?", 16, Color.white);
                    line3.alignment = TextAnchor.MiddleCenter;
                    line3.fontStyle = FontStyle.Bold;
                    CabinetButton(new Rect(270, 400, 118, 56), "Yes", "gold-120x60", () => {
                        if (BallyClearPeriodIsActive) return;
                        BallyClearPeriodBegin();
                    });
                    CabinetButton(new Rect(700, 400, 118, 56), "No", "gold-120x60", () => {
                        ballyConfirm = "";
                        DrawCabinetPage();
                    });
                }
            }
            else
            {
                UiText(cabinetScreen, new Rect(100, 390, 880, 90),
                    "Required scope: " + scopeText + "\nPeriod baselines: SQLite versioned batch · PeriodBill: local SQLite\nClear Period saves a new baseline only after the complete snapshot succeeds, then clears local PeriodBill in the same transaction.",
                    16, new Color(1f, 1f, 1f, 0.94f)).alignment = TextAnchor.MiddleCenter;
                if (finished)
                {
                    string resultTitle = phase == BallyClearPeriodPhase.Succeeded
                        ? "Clear Period Complete"
                        : phase == BallyClearPeriodPhase.Cancelled
                            ? "Clear Period Cancelled" : "Clear Period Failed";
                    UiText(cabinetScreen, new Rect(100, 500, 880, 30), resultTitle, 20,
                        new Color(1f, 0.93f, 0.25f, 1f)).alignment = TextAnchor.MiddleCenter;
                    string detail = phase == BallyClearPeriodPhase.Succeeded
                        ? ballyClearPeriodResult : BallyClearPeriodMessage;
                    if (!string.IsNullOrEmpty(detail))
                        UiText(cabinetScreen, new Rect(60, 536, 960, 52), detail, 14,
                            new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleCenter;
                }
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null && ballyConfirm != "clearPeriod")
                UiText(cabinetScreen,new Rect(60,565,960,52),pageClearResult ?? BallyMeterSourceStatus(),18,Color.yellow);
#endif
            string note = "Atomic baseline + local PeriodBill commit only after all required sources succeed · no physical meter clear command";
            UiText(cabinetScreen, new Rect(30, 842, 960, 16), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Clear\nMeters",
                "red-120x60", () => {
                    if (BallyClearPeriodIsActive) return;
                    BallyClearPeriodEngine.Reset();
                    ballyClearPeriodResult = "";
                    ballyConfirm = "clearPeriod";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyProtocolAccountingPage(float h)
        {
            // [NO_SBOX_SOURCE] 20508 supplies link state, not cumulative host accounting.
            int[] sas = CurrentSasStatus();
            bool validSas = sas != null && sas.Length >= 9 && sas[0] == 1 && sas[1] == 1;
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally protocol accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Protocol Accounting", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            var profile = session != null ? session.Profile : null;
            string profileId = profile != null && !string.IsNullOrEmpty(profile.Id) ? profile.Id : "—";
            string paytableId = profile != null && !string.IsNullOrEmpty(profile.PaytableId) ? profile.PaytableId : "—";
            string minRtp = profile != null ? profile.MinimumRtp.ToString("0.###", CultureInfo.InvariantCulture) + " %" : "—";
            string maxRtp = profile != null ? profile.MaximumRtp.ToString("0.###", CultureInfo.InvariantCulture) + " %" : "—";
            string maxSpot = profile != null ? profile.MaximumSpotBet.ToString(CultureInfo.InvariantCulture) : "—";
            string maxTotal = profile != null ? profile.MaximumTotalBet.ToString(CultureInfo.InvariantCulture) : "—";
            long denom = session != null && session.Denomination > 0 ? session.Denomination : 1;
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("SAS status (20508)", BallyCardChannelRules.SasStatusText("Protocol Accounting", sas)),
                new BallyAccountingLine("Play / sound enabled", validSas ? sas[2] + " / " + sas[3] : "—"),
                new BallyAccountingLine("AFT lock / handpay pending", validSas ? sas[4] + " / " + sas[5] : "—"),
                new BallyAccountingLine("Cashout state / error", validSas ? sas[6] + " / " + sas[7] : "—"),
                new BallyAccountingLine("Feature flags", validSas ? "0x" + sas[8].ToString("X") : "—"),
                new BallyAccountingLine("Local configuration", "Session profile", 0, true),
                new BallyAccountingLine("Profile ID", profileId),
                new BallyAccountingLine("Paytable ID", paytableId),
                new BallyAccountingLine("Minimum RTP", minRtp),
                new BallyAccountingLine("Maximum RTP", maxRtp),
                new BallyAccountingLine("Max Spot Bet", maxSpot),
                new BallyAccountingLine("Max Total Bet", maxTotal),
                new BallyAccountingLine("Denomination / Chip",
                    denom + " / " + (session != null ? session.Chip : 0), 0, true),
                new BallyAccountingLine("Local credit", session != null ? BallyAccountingMoney(BallyAccountingCents(session.Credit, denom)) : "—"),
                new BallyAccountingLine("Local current bet", session != null ? BallyAccountingMoney(BallyAccountingCents(session.TotalBet, denom)) : "—"),
                new BallyAccountingLine("Local rounds / wins", session != null ? session.Rounds + " / " + session.Wins : "—"),
                new BallyAccountingLine("Local wagered", session != null ? BallyAccountingMoney(session.WageredCents) : "—"),
                new BallyAccountingLine("Local returned", session != null ? BallyAccountingMoney(session.ReturnedCents) : "—"),
                new BallyAccountingLine("Spin Pending / Result Phase",
                    session != null ? session.SpinPending + " / " + session.ResultPhase : "—", 0, true),
                new BallyAccountingLine("Double Available / Active",
                    session != null ? session.DoubleAvailable + " / " + session.InDoubleUp : "—"),
            };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null && pageRow.PageKey == "ProtocolAccounting" && TryBallyBoardState(out var current))
            {
                lines.RemoveRange(6, lines.Count-6);
                var hello = CardWords(20100);
                lines.Add(new BallyAccountingLine("Card configuration", "20100 / 20002",0,true));
                lines.Add(new BallyAccountingLine("Profile ID",hello[5].ToString()));
                lines.Add(new BallyAccountingLine("Max Spot / Total Bet",hello[10]+" / "+hello[11]));
                lines.Add(new BallyAccountingLine("Coin Value",CardWords(20002)[11].ToString()));
                lines.Add(new BallyAccountingLine("Current Credit",current.Credit.ToString(),0,true));
                lines.Add(new BallyAccountingLine("Current Bet",current.TotalBet.ToString()));
                lines.Add(new BallyAccountingLine("Rounds / Wins",current.Rounds+" / "+current.WinningRounds));
                lines.Add(new BallyAccountingLine("Game State",current.Phase.ToString()));
                if (BallyCardTryAccountTotals(false,out var totals))
                    lines.Add(new BallyAccountingLine("All seats wagered / returned",totals.Bets+" / "+totals.Wins));
            }
#endif
            float y = 68f;
            for (int i = 0; i < lines.Count; ++i)
            {
                BallyAccountingLine line = lines[i];
                if (line.gapBefore) y += 26f;
                Text label = UiText(cabinetScreen, new Rect(68f, y, 560f, 24), line.label, 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(600f, y, 245f, 24), line.value, 18, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                y += 26f;
            }
            UiText(cabinetScreen, new Rect(68f, 842f, 850f, 16),
                "20508 status only  ·  Accounting meters are listed under Machine Accounting", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private static readonly long[] BallyBillTestDenoms = { 100L, 500L, 1000L, 2000L, 5000L, 10000L };
        private int ballyBillTestDenomIndex;
        private string ballyBillAccountingNotice = "";
        private BallyBillMeterReport CurrentBillMeterReport()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            ulong[] baselineValues = new ulong[BallyCardSnapshotRules.BillSlotIndexes.Length];
            bool[] baselineValid = new bool[BallyCardSnapshotRules.BillSlotIndexes.Length];
            BallyMeterStore.BaselineBatch batch = BallyMeterStore.GetLatestBaseline(
                BallyMeterStore.MeterBaselineSource, ReportBaselineScope);
            for (int i = 0; i < baselineValues.Length; ++i)
            {
                BallyMeterStore.BaselineRecord record = batch.found
                    ? batch.Find(BallyMeterStore.MeterBaselineSource,
                        "meter." + BallyCardSnapshotRules.BillSlotIndexes[i]) : null;
                if (record != null && record.valid && record.rawValueParsed)
                {
                    baselineValues[i] = record.rawValueU64;
                    baselineValid[i] = true;
                }
            }
            return BallyCardMeterRules.BuildBillReport(ballyMeterState, Time.unscaledTime,
                baselineValues, baselineValid);
#else
            return BallyCardMeterRules.BuildBillReport(null, Time.unscaledTime, null, null);
#endif
        }

        private string CurrentBillMeterStatusText()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null) return BallyMeterSourceStatus();
            return BallyCardMeterRules.DescribeStatus(ballyMeterState, Time.unscaledTime, BallySboxNativeLink());
#else
            return "20509 Android hardware only";
#endif
        }

        private static string BallyBillMeterUsd(decimal amount)
        {
            return "USD $" + amount.ToString("0.00", CultureInfo.InvariantCulture);
        }

        private void DrawBallyBillAccountingPage(float h)
        {
            // The local SQLite ledger records app/test bill events and is kept
            // separate from the read-only 20509 lifetime bill counters. Slot
            // 19..27 are the nine verified Table C-7 USD denomination counts
            // (1/2/5/10/20/50/100/200/500). A 20509 poll snapshot is never
            // written to the ledger: real per-bill ingestion needs a verified
            // event identifier with reliable deduplication, which is not
            // available yet. Without cash-box clear data no stacker inventory
            // is claimed; missing slots never form a complete total.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyAccountingBackgroundTexture(), "Bally bill accounting green background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Bill Accounting", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            bool localBillTestMode = SBoxDevSkip.Enabled;
            BallyMeterStore.BillSummary summary = localBillTestMode
                ? BallyTestBillStore.GetSummary() : BallyMeterStore.GetBillSummary();
            string prefix = BallyCurrencySymbol();
            UiText(cabinetScreen, new Rect(60, 62, 520, 28), "Local Bill Ledger: TotalBill / PeriodBill", 17, Color.white)
                .fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(500, 62, 520, 28),
                !summary.databaseAvailable || summary.totalCount == 0 ? "—" : "Count: " + summary.totalCount + " / " + summary.periodCount +
                "   Amount: " + BallyAccountingMoney(summary.totalCents) + " / " + BallyAccountingMoney(summary.periodCents),
                17, Color.white).alignment = TextAnchor.MiddleRight;
            UiText(cabinetScreen, new Rect(60, 108, 960, 24), "Local recorded bills by denomination (Total / Period)", 17,
                new Color(1f, 0.9f, 0.55f, 1f)).fontStyle = FontStyle.Bold;
            long[] defaultDenoms = { 100L, 500L, 1000L, 2000L, 5000L, 10000L };
            for (int i = 0; i < defaultDenoms.Length; ++i)
            {
                long denom = defaultDenoms[i];
                long total = 0, period = 0;
                for (int d = 0; d < summary.denoms.Count; ++d)
                    if (summary.denoms[d].denomCents == denom)
                    {
                        total = summary.denoms[d].totalCount;
                        period = summary.denoms[d].periodCount;
                    }
                float y = 154f + i * 44f;
                UiText(cabinetScreen, new Rect(80, y, 320, 30), prefix + (denom / 100L) + " Bill", 19, Color.white)
                    .fontStyle = FontStyle.Bold;
                UiText(cabinetScreen, new Rect(430, y, 520, 30),
                    !summary.databaseAvailable || total == 0 ? "—" : total.ToString(CultureInfo.InvariantCulture) + " / " +
                    period.ToString(CultureInfo.InvariantCulture) + "   Total " +
                    BallyAccountingMoney(denom * total), 19, Color.white).alignment = TextAnchor.MiddleRight;
            }
            UiText(cabinetScreen, new Rect(80, 440, 900, 26),
                "Database: " + (summary.databaseAvailable ? summary.status : "unavailable (local bill meter disabled)") +
                (localBillTestMode ? "  ·  TEST LEDGER ONLY" : "  ·  Production local ledger"),
                14, new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(80, 474, 900, 26),
                "Local TotalBill is lifetime recorded bills; PeriodBill is cleared by Clear Period Accounting.", 14,
                Color.white).alignment = TextAnchor.MiddleLeft;

            BallyBillMeterReport billMeter = CurrentBillMeterReport();
            UiText(cabinetScreen, new Rect(60, 500, 960, 22),
                useBoardSession ? "20509 Bill Meters (lifetime counts, currency unconfirmed)" : "20509 Bill Meters (Table C-7 slots 19..27, lifetime USD bill counts)", 16,
                new Color(1f, 0.9f, 0.55f, 1f)).fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(60, 522, 960, 20), CurrentBillMeterStatusText(), 14,
                Color.white).alignment = TextAnchor.MiddleLeft;
            for (int i = 0; i < BallyCardSnapshotRules.BillSlotIndexes.Length; ++i)
            {
                int pageCol = i % 3;
                int pageRow = i / 3;
                float x = 60f + pageCol * 316f;
                float y = 548f + pageRow * 32f;
                bool valid = billMeter.MeterAvailable && billMeter.SlotValid[i];
                string value = valid
                    ? billMeter.Counts[i].ToString(CultureInfo.InvariantCulture) + " bills"
                    : "—";
                UiText(cabinetScreen, new Rect(x, y, 300, 26),
                    (useBoardSession ? "Slot " + BallyCardSnapshotRules.BillSlotIndexes[i] : "USD $" + BallyCardSnapshotRules.BillDenominationUsd[i]) + " bill count:  " + value, 16,
                    valid ? Color.white : new Color(1f, 1f, 1f, 0.7f));
            }
            string cumulative = billMeter.CumulativeAvailable
                ? billMeter.CumulativeCount.ToString("0", CultureInfo.InvariantCulture) + " bills" + (useBoardSession ? "" : "  ·  derived " + BallyBillMeterUsd(billMeter.CumulativeAmountUsd))
                : "—  ·  " + billMeter.CumulativeUnavailableReason;
            UiText(cabinetScreen, new Rect(60, 648, 960, 24),
                "Cumulative bill-in (lifetime meter): " + cumulative, 16, Color.white);
            string periodDelta = billMeter.PeriodAvailable
                ? billMeter.PeriodCount.ToString("0", CultureInfo.InvariantCulture) + " bills" + (useBoardSession ? "" : "  ·  derived " + BallyBillMeterUsd(billMeter.PeriodAmountUsd))
                : "—  ·  " + billMeter.PeriodUnavailableReason;
            UiText(cabinetScreen, new Rect(60, 672, 960, 24),
                "Period delta (clear baseline): " + periodDelta, 16, Color.white);
            UiText(cabinetScreen, new Rect(60, 696, 960, 24),
                "Stacker inventory: " + billMeter.InventoryReason, 16,
                new Color(1f, 0.9f, 0.55f, 1f));
            UiText(cabinetScreen, new Rect(60, 724, 960, 42),
                useBoardSession ? "Counts only. Currency and physical stacker inventory are unverified." :
                "Unit: meter values are bill counts per USD denomination, not currency amounts. " +
                "Lifetime counters are not physical stacker inventory. " +
                "20509 polls are display-only and are never written as Bill In transactions.",
                12, new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.UpperLeft;

            UiText(cabinetScreen, new Rect(60, 822, 960, 20),
                string.IsNullOrEmpty(ballyBillAccountingNotice)
                    ? (localBillTestMode
                        ? "TEST LEDGER ONLY  ·  formal accounting database is not modified"
                        : "Production local bill ledger  ·  no verified per-bill hardware event/dedup; 20509 polls are not ledger writes")
                    : ballyBillAccountingNotice, 12, new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            long buttonDenom = BallyBillTestDenoms[Mathf.Clamp(ballyBillTestDenomIndex, 0,
                BallyBillTestDenoms.Length - 1)];
            if (localBillTestMode)
                CabinetButton(new Rect(360, h - 64, 180, 56),
                    "Test Bill In\n" + prefix + (buttonDenom / 100L), "gold-120x60", () => {
                    long acceptedDenom = BallyBillTestDenoms[Mathf.Clamp(ballyBillTestDenomIndex, 0,
                        BallyBillTestDenoms.Length - 1)];
                    bool ok = BallyTestBillStore.RecordAccepted(acceptedDenom, 1, "TEST ONLY · GUI local bill test trigger");
                    ballyBillAccountingNotice = ok
                        ? "TEST Bill In Complete  ·  " + BallyAccountingMoney(acceptedDenom) + "  ·  stored in TEST SQLite"
                        : "TEST Bill In failed: " + BallyTestBillStore.Status;
                    ballyBillTestDenomIndex = (ballyBillTestDenomIndex + 1) % BallyBillTestDenoms.Length;
                    DrawCabinetPage();
                });
            if (localBillTestMode)
                CabinetButton(new Rect(570, h - 64, 180, 56), "Clear\nTestPeriodBill", "red-120x60", () => {
                ballyBillAccountingNotice = BallyTestBillStore.ClearPeriod()
                    ? "TEST PeriodBill cleared; TEST TotalBill retained." : "TEST Clear PeriodBill failed: " + BallyTestBillStore.Status;
                DrawCabinetPage();
            });
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game", "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit", "gold-120x60", CabinetBack);
        }
    }
}
