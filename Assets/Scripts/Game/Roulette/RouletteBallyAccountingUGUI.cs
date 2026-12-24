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
            if (denominator <= 0) return "—";
            decimal value = (decimal)numerator * 100m / denominator;
            return value.ToString("0.00", CultureInfo.InvariantCulture) + " %";
        }

        private long BallyLocalMoneyCents(string key, long currentCents, bool period)
        {
            long value = currentCents;
            if (period)
            {
                long baseline;
                if (long.TryParse(PlayerPrefs.GetString("CabinetBally.Base.session." + key + "Cents", ""), out baseline) &&
                    currentCents >= baseline)
                    value = currentCents - baseline;
            }
            return value;
        }

        private void DrawBallyAccountingPage(string titleText, bool period, float h)
        {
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

            long wagered = 0, returned = 0, rounds = 0, wins = 0, doubleRounds = 0, credit = 0;
            long wageredCents = 0, returnedCents = 0;
            long denomination = 1, chip = 1, totalBet = 0, remainder = 0;
            if (session != null)
            {
                wagered = BallyLocalValue("wagered", session.Wagered, period);
                returned = BallyLocalValue("returned", session.Returned, period);
                rounds = BallyLocalValue("rounds", session.Rounds, period);
                wins = BallyLocalValue("wins", session.Wins, period);
                doubleRounds = BallyLocalValue("doubleRounds", session.DoubleRounds, period);
                credit = BallyLocalValue("credit", session.Credit, period);
                wageredCents = BallyLocalMoneyCents("wagered", session.WageredCents, period);
                returnedCents = BallyLocalMoneyCents("returned", session.ReturnedCents, period);
                denomination = session.Denomination > 0 ? session.Denomination : 1;
                chip = session.Chip;
                totalBet = session.TotalBet;
                remainder = 0;
            }
            string hold = BallyAccountingPercent(wageredCents - returnedCents, wageredCents);
            string yield = BallyAccountingPercent(returnedCents, wageredCents);
            string sourceNote = period
                ? "Local period delta  ·  SBox 20509 unavailable"
                : "Local roulette ledger  ·  SBox 20509 unavailable";
            int totalPages = 2;
            int page = Mathf.Clamp(cabinetPage, 0, totalPages - 1);
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>();
            if (page == 0)
            {
                lines.Add(new BallyAccountingLine("Coin In", BallyAccountingMoney(wageredCents)));
                lines.Add(new BallyAccountingLine("Cash Promo Played (Sub Total)", "—"));
                lines.Add(new BallyAccountingLine("Non Cash Promo Played (Sub Total)", "—"));
                lines.Add(new BallyAccountingLine("Coin Out", BallyAccountingMoney(returnedCents), 0, true));
                lines.Add(new BallyAccountingLine("Money Won", BallyAccountingMoney(returnedCents)));
                lines.Add(new BallyAccountingLine("Machine Hold %", hold, 0, true));
                lines.Add(new BallyAccountingLine("Machine Yield %", yield));
                lines.Add(new BallyAccountingLine("Machine Weighted Average Theoretical Payback", "—"));
                lines.Add(new BallyAccountingLine("Total In", BallyAccountingMoney(wageredCents), 0, true));
                lines.Add(new BallyAccountingLine("Physical Coin In", "—", 1));
                lines.Add(new BallyAccountingLine("Bill In", "—", 1));
                lines.Add(new BallyAccountingLine("Voucher In", "—", 1));
                lines.Add(new BallyAccountingLine("Cash Voucher In", "—", 2));
                lines.Add(new BallyAccountingLine("Cash Promo Coupon In", "—", 2));
                lines.Add(new BallyAccountingLine("Coupon Promotion In", "—", 1));
                lines.Add(new BallyAccountingLine("Total Transfer In", "—", 1));
                lines.Add(new BallyAccountingLine("Total Out", BallyAccountingMoney(returnedCents), 0, true));
                lines.Add(new BallyAccountingLine("Physical Coin Out", "—", 1));
                lines.Add(new BallyAccountingLine("Cash Voucher Out", "—", 1));
                lines.Add(new BallyAccountingLine("Cash Promo Coupon Out", "—", 1));
                lines.Add(new BallyAccountingLine("Coupon Promotion Out", "—", 1));
                lines.Add(new BallyAccountingLine("Attendant Paid Jackpots", "—", 1));
                lines.Add(new BallyAccountingLine("Jackpot Vouchers Out", "—", 1));
                lines.Add(new BallyAccountingLine("Attendant Paid Cancelled Credits", "—", 1));
                lines.Add(new BallyAccountingLine("Total Transfer Out", "—", 1));
            }
            else
            {
                lines.Add(new BallyAccountingLine("Money Wagered (local)", BallyAccountingMoney(wageredCents)));
                lines.Add(new BallyAccountingLine("Money Returned (local)", BallyAccountingMoney(returnedCents)));
                lines.Add(new BallyAccountingLine("Net Returned - Wagered", BallyAccountingMoney(returnedCents - wageredCents)));
                lines.Add(new BallyAccountingLine("Total Games Played", rounds.ToString(CultureInfo.InvariantCulture), 0, true));
                lines.Add(new BallyAccountingLine("Winning Games", wins.ToString(CultureInfo.InvariantCulture)));
                lines.Add(new BallyAccountingLine("Double Rounds", doubleRounds.ToString(CultureInfo.InvariantCulture)));
                lines.Add(new BallyAccountingLine("Machine Hold %", hold));
                lines.Add(new BallyAccountingLine("Machine Yield %", yield));
                lines.Add(new BallyAccountingLine("Credit", BallyAccountingMoney(BallyAccountingCents(credit, denomination) + remainder), 0, true));
                lines.Add(new BallyAccountingLine("Current Total Bet", BallyAccountingMoney(BallyAccountingCents(totalBet, denomination))));
                lines.Add(new BallyAccountingLine("Denomination / Chip", denomination + " / " + chip));
                lines.Add(new BallyAccountingLine("SBox 20509 meters", "Unavailable", 0, true));
                lines.Add(new BallyAccountingLine("Data Source", "Local roulette session ledger"));
                lines.Add(new BallyAccountingLine("Account Scope", period ? "Period delta from local baseline" : "Lifetime session counters"));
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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

            long wagered = 0, returned = 0, rounds = 0, wins = 0, doubleRounds = 0;
            long wageredCents = 0, returnedCents = 0;
            long denomination = 1;
            if (session != null)
            {
                wagered = BallyLocalValue("wagered", session.Wagered, period);
                returned = BallyLocalValue("returned", session.Returned, period);
                wageredCents = BallyLocalMoneyCents("wagered", session.WageredCents, period);
                returnedCents = BallyLocalMoneyCents("returned", session.ReturnedCents, period);
                rounds = BallyLocalValue("rounds", session.Rounds, period);
                wins = BallyLocalValue("wins", session.Wins, period);
                doubleRounds = BallyLocalValue("doubleRounds", session.DoubleRounds, period);
                denomination = session.Denomination > 0 ? session.Denomination : 1;
            }
            long lost = Math.Max(0, rounds - wins);
            string hold = BallyAccountingPercent(wageredCents - returnedCents, wageredCents);
            string yield = BallyAccountingPercent(returnedCents, wageredCents);
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("Coin In (Money Played)", BallyAccountingMoney(wageredCents)),
                new BallyAccountingLine("Money Won (Includes Jackpots)", BallyAccountingMoney(returnedCents)),
                new BallyAccountingLine("Coin Out (Excludes Jackpots)", BallyAccountingMoney(returnedCents)),
                new BallyAccountingLine("Jackpot Won (Jackpots)", "—"),
                new BallyAccountingLine("Game Hold %", hold),
                new BallyAccountingLine("Game Yield %", yield),
                new BallyAccountingLine("Game Theoretical Payback", "—"),
                new BallyAccountingLine("Total Games Played", rounds.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Total Games Won", wins.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Total Games Lost", lost.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Total Machine Paid Paytable Wins", BallyAccountingMoney(returnedCents)),
                new BallyAccountingLine("Total Machine Paid Progressive Wins", "—"),
                new BallyAccountingLine("Total Machine Paid External Bonus Wins", "—"),
                new BallyAccountingLine("Total Attendant Paid Paytable Wins", "—"),
                new BallyAccountingLine("Total Attendant Paid Progressive Wins", "—"),
                new BallyAccountingLine("Total Attendant Paid External Bonus Wins", "—"),
                new BallyAccountingLine("Double Up Money Played", "—"),
                new BallyAccountingLine("Double Up Money Won", "—"),
                new BallyAccountingLine("Double Up Hold %", "—"),
                new BallyAccountingLine("Double Up Yield %", "—"),
                new BallyAccountingLine("Total Double Up Games Played", doubleRounds.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Double Up Games Won", "—"),
                new BallyAccountingLine("Double Up Games Lost", "—")
            };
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
                ? ballyNotice : "Game Number 1";
            Text footerHeading = UiText(cabinetScreen, new Rect(0, 836, width, 22), footerHeadline, 17,
                new Color(1f, 0.93f, 0.25f, 1f));
            footerHeading.alignment = TextAnchor.MiddleCenter;
            footerHeading.fontStyle = FontStyle.Bold;
            string footerProfile = session != null && session.Profile != null &&
                !string.IsNullOrEmpty(session.Profile.Id) ? session.Profile.Id : "—";
            Text footerSerial = UiText(cabinetScreen, new Rect(0, 858, width, 20), footerProfile, 16,
                new Color(1f, 0.93f, 0.25f, 1f));
            footerSerial.alignment = TextAnchor.MiddleCenter;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(360, h - 64, 116, 56), "Next\nGame ID",
                "red-120x60", () => {
                    ballyNotice = "Next Game ID: local game 1 only";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(520, h - 64, 116, 56), "Game\nState",
                "red-120x60", () => {
                    string state = session == null ? "Unavailable" :
                        (session.SpinPending ? "Spin pending" : "Ready");
                    ballyNotice = "Game State: " + state;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(680, h - 64, 116, 56), "Wager\nCategory",
                "red-120x60", () => {
                    ballyNotice = "Wager Category: local roulette ledger";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyPrizeAccountingPage(string titleText, bool period, float h)
        {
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

            long wagered = 0, returned = 0, rounds = 0, wins = 0, doubleRounds = 0, totalBet = 0;
            long wageredCents = 0, returnedCents = 0;
            long denomination = 1, chip = 1;
            if (session != null)
            {
                wagered = BallyLocalValue("wagered", session.Wagered, period);
                returned = BallyLocalValue("returned", session.Returned, period);
                wageredCents = BallyLocalMoneyCents("wagered", session.WageredCents, period);
                returnedCents = BallyLocalMoneyCents("returned", session.ReturnedCents, period);
                rounds = BallyLocalValue("rounds", session.Rounds, period);
                wins = BallyLocalValue("wins", session.Wins, period);
                doubleRounds = BallyLocalValue("doubleRounds", session.DoubleRounds, period);
                totalBet = session.TotalBet;
                denomination = session.Denomination > 0 ? session.Denomination : 1;
                chip = session.Chip;
            }
            string rate = rounds > 0
                ? ((decimal)wins * 100m / rounds).ToString("0.0", CultureInfo.InvariantCulture) + " %" : "—";
            string average = wins > 0
                ? BallyAccountingMoney((returnedCents + wins / 2) / wins) : "—";
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("Winning Games", wins.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Money Returned", BallyAccountingMoney(returnedCents)),
                new BallyAccountingLine("Money Wagered", BallyAccountingMoney(wageredCents)),
                new BallyAccountingLine("Prize Rate", rate, 0, true),
                new BallyAccountingLine("Average Return / Win", average),
                new BallyAccountingLine("Double Rounds", doubleRounds.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Current Total Bet", BallyAccountingMoney(BallyAccountingCents(totalBet, denomination)), 0, true),
                new BallyAccountingLine("Denomination / Chip", denomination + " / " + chip),
                new BallyAccountingLine("SBox prize accounting", "Unavailable", 0, true),
                new BallyAccountingLine("Data Source", "Local roulette session prize ledger")
            };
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
            string note = period
                ? "Local period delta  ·  SBox prize accounting unavailable"
                : "Local roulette session prize ledger  ·  SBox prize accounting unavailable";
            UiText(cabinetScreen, new Rect(68, 842, 760, 16), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallySecurityAccountingPage(float h)
        {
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

            int page = Mathf.Clamp(cabinetPage, 0, 1);
            string[][] leftGroups = page == 0
                ? new[] {
                    new[] { "Main door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Coin drop door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Bill Validator door", "Last open", "Last close", "Open count", "Games since last" }
                }
                : new[] {
                    new[] { "Power Fail", "Last power fail", "Last power fail", "Last power on", "Power off duration", "Games since last" },
                    new[] { "Belly door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Main Hood door", "Last open", "Last close", "Open count", "Games since last" }
                };
            string[][] rightGroups = page == 0
                ? new[] {
                    new[] { "Bill Stacker access", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Logic door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Stacker door", "Last open", "Last close", "Open count", "Games since last" }
                }
                : new[] {
                    new[] { "Deck Access Door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Bonus Topbox Door", "Last open", "Last close", "Open count", "Games since last" },
                    new[] { "Spare Door", "Last open", "Last close", "Open count", "Games since last" }
                };
            DrawBallySecurityGroups(leftGroups, 16f, 500f, 300f, 200f, page == 1);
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(670, h - 64, 116, 56), page == 0 ? "Next\npage" : "Prev\npage",
                "red-120x60", () => {
                    cabinetPage = page == 0 ? 1 : 0;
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyClearPeriodPage(float h)
        {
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
            if (ballyConfirm == "clearPeriod")
            {
                RawImage modal = UiImage(cabinetScreen, new Rect(216, -32, 648, 272),
                    Texture2D.whiteTexture, "Clear period confirmation modal");
                modal.color = new Color32(0, 0, 0, 255);
                Text line1 = UiText(cabinetScreen, new Rect(216, -16, 648, 26),
                    "Period meters will get cleared.", 18, Color.white);
                line1.alignment = TextAnchor.MiddleCenter;
                line1.fontStyle = FontStyle.Bold;
                Text line2 = UiText(cabinetScreen, new Rect(216, 12, 648, 26),
                    "Do you want to continue?", 18, Color.white);
                line2.alignment = TextAnchor.MiddleCenter;
                line2.fontStyle = FontStyle.Bold;
                CabinetButton(new Rect(270, 120, 118, 56), "Yes", "gold-120x60", () => {
                    ClearBallyBaselines();
                    PlayerPrefs.Save();
                    ballyConfirm = "clearPeriodDone";
                    DrawCabinetPage();
                });
                CabinetButton(new Rect(700, 120, 118, 56), "No", "gold-120x60", () => {
                    ballyConfirm = "";
                    DrawCabinetPage();
                });
            }
            else if (ballyConfirm == "clearPeriodDone")
            {
                Text cleared = UiText(cabinetScreen, new Rect(0, 456, width, 40),
                    "Period Meters Cleared", 20, new Color(1f, 1f, 1f, 0.95f));
                cleared.alignment = TextAnchor.MiddleCenter;
                cleared.fontStyle = FontStyle.Bold;
            }
            string note = "Local period baseline reset only  ·  SBox hard meter reset pending integration";
            UiText(cabinetScreen, new Rect(30, 842, 960, 16), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Clear\nMeters",
                "red-120x60", () => {
                    ballyConfirm = "clearPeriod";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyProtocolAccountingPage(float h)
        {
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
            long credit = session != null ? session.Credit : 0;
            long totalBet = session != null ? session.TotalBet : 0;
            long rounds = session != null ? session.Rounds : 0;
            long wins = session != null ? session.Wins : 0;
            long wagered = session != null ? session.Wagered : 0;
            long returned = session != null ? session.Returned : 0;
            long wageredCents = session != null ? session.WageredCents : 0;
            long returnedCents = session != null ? session.ReturnedCents : 0;
            List<BallyAccountingLine> lines = new List<BallyAccountingLine>
            {
                new BallyAccountingLine("Profile ID", profileId),
                new BallyAccountingLine("Paytable ID", paytableId),
                new BallyAccountingLine("Minimum RTP", minRtp),
                new BallyAccountingLine("Maximum RTP", maxRtp),
                new BallyAccountingLine("Max Spot Bet", maxSpot),
                new BallyAccountingLine("Max Total Bet", maxTotal),
                new BallyAccountingLine("Denomination / Chip",
                    denom + " / " + (session != null ? session.Chip : 0), 0, true),
                new BallyAccountingLine("Credit", BallyAccountingMoney(BallyAccountingCents(credit, denom))),
                new BallyAccountingLine("Current Total Bet", BallyAccountingMoney(BallyAccountingCents(totalBet, denom))),
                new BallyAccountingLine("Rounds", rounds.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Wins", wins.ToString(CultureInfo.InvariantCulture)),
                new BallyAccountingLine("Wagered", BallyAccountingMoney(wageredCents)),
                new BallyAccountingLine("Returned", BallyAccountingMoney(returnedCents)),
                new BallyAccountingLine("Spin Pending / Result Phase",
                    session != null ? session.SpinPending + " / " + session.ResultPhase : "—", 0, true),
                new BallyAccountingLine("Double Available / Active",
                    session != null ? session.DoubleAvailable + " / " + session.InDoubleUp : "—"),
                new BallyAccountingLine("SBox SAS protocol meters", "Pending integration", 0, true),
                new BallyAccountingLine("Data Source", "Local roulette session protocol and ledger")
            };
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
                "Read-only local profile and ledger  ·  SBox SAS protocol accounting query awaits integration", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }
    }
}
