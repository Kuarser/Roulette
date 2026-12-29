using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        // Bally Game Play History uses the existing source snapshot renderer
        // (table, wheel, pays) and replaces its ProView footer with the
        // cabinet record panel. Snapshots stay read-only; viewing never
        // restores the live session or changes its meters.
        private bool ballyHistoryMode;
        private RectTransform ballyHistoryPanel;
        private Text ballyHistoryProfile, ballyHistoryPage, ballyHistoryStartTime,
            ballyHistoryEndTime, ballyHistoryOneCredit, ballyHistoryBet,
            ballyHistoryWin, ballyHistoryOpening, ballyHistoryEnding,
            ballyHistoryPrevLabel,
            ballyHistoryNextLabel, ballyHistoryDoorNoticeLabel;
        private Button ballyHistoryPrev, ballyHistoryNext, ballyHistoryExit;
        private string ballyHistoryDoorNotice = "";

        private void OpenBallyGameHistory()
        {
            if (historyRoot == null)
            {
                ballyNotice = "History viewer unavailable.";
                DrawCabinetPage();
                return;
            }
            ballyHistoryMode = true;
            ballyHistoryDoorNotice = "";
            BallyAppendEvent("Game History Entered", "");
            if (cabinetOverlay != null) cabinetOverlay.gameObject.SetActive(false);
            if (portraitCanvas != null) portraitCanvas.enabled = true;
            EnsureBallyHistoryPanel();
            ballyHistoryPanel.gameObject.SetActive(true);
            SetHistoryView(true);
            RefreshPortraitUi();
        }

        private void CloseBallyGameHistory()
        {
            if (!ballyHistoryMode) return;
            BallyAppendEvent("Game History Exited", "");
            ballyHistoryMode = false;
            if (ballyHistoryPanel != null) ballyHistoryPanel.gameObject.SetActive(false);
            SetHistoryView(false);
            if (cabinetScreen != null)
            {
                if (cabinetOverlay != null) cabinetOverlay.gameObject.SetActive(true);
                cabinetScreen.gameObject.SetActive(true);
                DrawCabinetPage();
            }
        }

        private Text AddBallyHistoryText(Rect bounds, string value, int size,
            TextAnchor alignment, Color color)
        {
            Text label = UiText(ballyHistoryPanel, bounds, value, size, color);
            label.alignment = alignment;
            label.raycastTarget = false;
            return label;
        }

        private Button AddBallyHistoryButton(Rect bounds, string caption, Action action,
            out Text label, float alpha = 0.12f)
        {
            // UiButton's own onClick is gated by ordinary gameplay input; use
            // the same pointer-down action as the source history buttons, and
            // leave onClick empty so one touch advances exactly one page.
            Button button = UiButton(ballyHistoryPanel, bounds, () => { }, null);
            button.gameObject.AddComponent<RoulettePointerDownAction>()
                .Configure(button, action);
            RawImage background = UiImage(ballyHistoryPanel, bounds, Texture2D.whiteTexture,
                caption + " background");
            background.color = new Color(1f, 1f, 1f, alpha);
            background.raycastTarget = false;
            label = UiText(ballyHistoryPanel, bounds, caption, 14, Color.white);
            label.raycastTarget = false;
            return button;
        }

        private void EnsureBallyHistoryPanel()
        {
            if (ballyHistoryPanel != null) return;
            ballyHistoryPanel = UiRect(historyRoot, new Rect(0, 1806, 1080, 114),
                "Bally Game Play History record panel");
            Texture2D panelTexture = Resources.Load<Texture2D>("Original/History/HistoryPanel");
            RawImage panel = UiImage(ballyHistoryPanel, new Rect(0, 0, 1080, 114),
                panelTexture != null ? panelTexture : Texture2D.whiteTexture,
                "Bally Game History footer background");
            if (panelTexture == null) panel.color = new Color32(9, 37, 76, 255);
            RawImage rule = UiImage(ballyHistoryPanel, new Rect(0, 0, 1080, 2),
                Texture2D.whiteTexture, "Bally Game History footer rule");
            rule.color = new Color32(74, 112, 152, 255);
            ballyHistoryProfile = AddBallyHistoryText(new Rect(270, 6, 300, 20),
                "—", 16, TextAnchor.MiddleCenter, Color.white);
            ballyHistoryPrev = AddBallyHistoryButton(new Rect(250, 28, 92, 44), "Prev",
                () => ShowHistoryPage(historyPage - 1), out ballyHistoryPrevLabel, 0.18f);
            ballyHistoryNext = AddBallyHistoryButton(new Rect(552, 28, 92, 44), "Next",
                () => ShowHistoryPage(historyPage + 1), out ballyHistoryNextLabel, 0.18f);
            ballyHistoryPrevLabel.fontSize = 15;
            ballyHistoryNextLabel.fontSize = 15;
            ballyHistoryPage = AddBallyHistoryText(new Rect(348, 28, 198, 44),
                "0 of 0", 16, TextAnchor.MiddleCenter, Color.white);
            AddBallyHistoryText(new Rect(650, 6, 170, 18), "Game Start/End Time", 13,
                TextAnchor.MiddleLeft, Color.white);
            ballyHistoryStartTime = AddBallyHistoryText(new Rect(650, 24, 170, 17),
                "—", 13, TextAnchor.MiddleLeft, Color.white);
            ballyHistoryEndTime = AddBallyHistoryText(new Rect(650, 42, 170, 17),
                "—", 13, TextAnchor.MiddleLeft, Color.white);
            ballyHistoryOneCredit = AddBallyHistoryText(new Rect(12, 10, 220, 20),
                "One Credit: —", 13, TextAnchor.MiddleLeft, Color.white);
            ballyHistoryBet = AddBallyHistoryText(new Rect(12, 32, 200, 20),
                "Bet: —", 13, TextAnchor.MiddleLeft, Color.white);
            ballyHistoryWin = AddBallyHistoryText(new Rect(12, 54, 200, 20),
                "Win: —", 13, TextAnchor.MiddleLeft, Color.white);
            AddBallyHistoryText(new Rect(820, 6, 126, 16), "Initial Cash", 12,
                TextAnchor.MiddleLeft, Color.white);
            ballyHistoryOpening = AddBallyHistoryText(new Rect(820, 22, 126, 20),
                "—", 15, TextAnchor.MiddleLeft, Color.white);
            AddBallyHistoryText(new Rect(820, 44, 126, 16), "Ending Cash", 12,
                TextAnchor.MiddleLeft, Color.white);
            ballyHistoryEnding = AddBallyHistoryText(new Rect(820, 60, 126, 20),
                "—", 15, TextAnchor.MiddleLeft, Color.white);
            AddBallyHistoryButton(new Rect(954, 4, 114, 44), "OPEN DOOR", () =>
            {
                ballyHistoryDoorNotice = "Open door: Pending SBox integration";
                if (ballyHistoryDoorNoticeLabel != null)
                    ballyHistoryDoorNoticeLabel.text = ballyHistoryDoorNotice;
            }, out Text doorLabel, 0.10f);
            doorLabel.fontSize = 13;
            ballyHistoryDoorNoticeLabel = AddBallyHistoryText(new Rect(650, 62, 170, 42),
                "", 11, TextAnchor.UpperLeft, new Color(1f, 0.86f, 0.42f, 1f));
            ballyHistoryExit = AddBallyHistoryButton(new Rect(968, 52, 102, 46), "Exit",
                CloseBallyGameHistory, out Text exitLabel, 0.18f);
            exitLabel.fontSize = 15;
            ballyHistoryPanel.gameObject.SetActive(false);
        }

        private static string BallyHistoryMoney(long cents, bool grouped)
        {
            long absolute = Math.Abs(cents);
            string whole = (absolute / 100).ToString(grouped ? "N0" : "0",
                CultureInfo.InvariantCulture);
            string fraction = (absolute % 100).ToString("D2", CultureInfo.InvariantCulture);
            return (cents < 0 ? "-" : "") + BallyCurrencySymbol() + whole + "." + fraction;
        }

        private static readonly string[] BallyCurrencySymbols = { "RM", "$", "€", "£", "¥" };
        private const string BallyCurrencySymbolKey = "CabinetBally.CurrencySymbolIndex";

        internal static string BallyCurrencySymbol()
        {
            int index = Mathf.Clamp(PlayerPrefs.GetInt(BallyCurrencySymbolKey, 0), 0,
                BallyCurrencySymbols.Length - 1);
            return BallyCurrencySymbols[index];
        }

        internal static string CycleBallyCurrencySymbol()
        {
            int index = Mathf.Clamp(PlayerPrefs.GetInt(BallyCurrencySymbolKey, 0), 0,
                BallyCurrencySymbols.Length - 1);
            index = (index + 1) % BallyCurrencySymbols.Length;
            PlayerPrefs.SetInt(BallyCurrencySymbolKey, index);
            PlayerPrefs.Save();
            return BallyCurrencySymbols[index];
        }

        private static string BallyHistoryTime(long utcTicks)
        {
            if (utcTicks <= 0) return "—";
            try
            {
                return new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime()
                    .ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                return "—";
            }
        }

        private void RefreshBallyHistoryOverlay(RecordedRound round, bool hasDetail, int pageCount)
        {

            // [NO_SBOX_SOURCE] History viewer: round/cash/stake/win data comes from locally recorded snapshots only; door status has no verified algorithm-card source ("Open door: Pending SBox integration").
            if (ballyHistoryPanel == null) return;
            ballyHistoryPanel.gameObject.SetActive(ballyHistoryMode && historyView);
            if (!ballyHistoryMode || !historyView) return;
            int total = Mathf.Clamp(pageCount, 0, 50);
            int page = Mathf.Clamp(historyPage, 0, Mathf.Max(0, total - 1));
            ballyHistoryProfile.text = hasDetail && !string.IsNullOrEmpty(round.profile) ?
                round.profile : "—";
            ballyHistoryPage.text = total > 0 ? (page + 1) + " of " + total : "0 of 0";
            long endingCash = 0, openingCash = 0;
            if (hasDetail)
            {
                // creditAfter/remainder/wager/returned are the authoritative
                // round ledger. Derive display cash on read so late payout
                // publication also updates older snapshots correctly.
                endingCash = checked(round.creditAfter * round.denomination +
                    round.moneyRemainderCents);
                openingCash = checked(endingCash + round.wager * round.denomination -
                    round.returned * round.denomination);
            }
            ballyHistoryStartTime.text = hasDetail ?
                BallyHistoryTime(round.gameStartedAtUtcTicks) : "—";
            ballyHistoryEndTime.text = hasDetail ?
                BallyHistoryTime(round.gameEndedAtUtcTicks) : "—";
            ballyHistoryOneCredit.text = hasDetail ?
                "One Credit: " + BallyHistoryMoney(round.denomination, false) : "One Credit: —";
            ballyHistoryBet.text = hasDetail ?
                "Bet: " + BallyHistoryMoney(checked(round.wager * round.denomination), true) : "Bet: —";
            ballyHistoryWin.text = hasDetail ?
                "Win: " + BallyHistoryMoney(checked(round.returned * round.denomination), true) : "Win: —";
            ballyHistoryOpening.text = hasDetail ?
                BallyHistoryMoney(openingCash, true) : "—";
            ballyHistoryEnding.text = hasDetail ?
                BallyHistoryMoney(endingCash, true) : "—";
            ballyHistoryPrev.interactable = page > 0 && total > 0;
            ballyHistoryNext.interactable = page + 1 < total;
            ballyHistoryPrevLabel.color = ballyHistoryPrev.interactable ? Color.white :
                new Color(1f, 1f, 1f, 0.32f);
            ballyHistoryNextLabel.color = ballyHistoryNext.interactable ? Color.white :
                new Color(1f, 1f, 1f, 0.32f);
            ballyHistoryDoorNoticeLabel.text = ballyHistoryDoorNotice;
        }
    }
}
