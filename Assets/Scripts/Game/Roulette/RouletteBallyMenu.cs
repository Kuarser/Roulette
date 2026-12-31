using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using SBoxApi;

namespace RouletteDeluxe
{
    /// <summary>
    /// Reserved SBox interface stubs for Bally Alpha2 cabinet pages whose SBox command
    /// is not available in this project yet. Keep these empty until the SBox API is
    /// confirmed; pages show "Pending SBox integration" instead of fake data.
    /// </summary>
    internal static class CabinetBallyInterfaces
    {
        // TODO(SBox): Accounting — prize/progressive, protocol, security-audit, error counters.
        public static object SboxQueryPrizeAccounting(bool period) { return null; }
        public static object SboxQueryProtocolAccounting() { return null; }
        public static object SboxQuerySecurityAudit() { return null; }
        public static object SboxQueryErrorAccounting() { return null; }
        // TODO(SBox): Reset the machine's period meters. Local baseline reset is done in page logic.
        public static void SboxResetPeriodMeters() { }

        // TODO(SBox): Diagnostics — jurisdiction limits, game diagnostics, bill validator test, printer test.
        public static object SboxQueryJurisdictionLimits() { return null; }
        public static object SboxQueryGameDiagnostics() { return null; }
        public static void SboxStartBillValidatorTest() { }
        public static void SboxStartPrinterTest() { }
        public static void SboxStopPeripheralTest() { }

        // TODO(SBox): History — transaction/event/game-event/bonus/progressive queries.
        public static object SboxQueryHistory(string kind) { return null; }

        // TODO(SBox): Setup — read/save game/device/hard-meter/credit/protocol/progressive/voucher settings.
        public static object SboxQuerySetup(string page) { return null; }
        public static bool SboxSaveSetup(string page, object values) { return false; }
        public static bool SboxSetLanguage(int language) { return false; }
        public static bool SboxSetClock(DateTime localTime) { return false; }
        public static bool SboxCalibrateTouch(int screen) { return false; }

        // TODO(SBox): Out Of Service — switch the machine out-of-service state.
        public static bool SboxSetOutOfService(bool outOfService, string reason) { return false; }
    }

    public sealed partial class RouletteGame
    {
        // Bally Alpha2 menu is the active cabinet menu. The legacy OS366J catalog is
        // kept untouched for rollback; flip this flag to return to it.
        private const bool UseBallyAlpha2Menu = true;

        private sealed class BallyRow
        {
            public string label, value;
            public Color color = Color.white;
            public BallyRow(string label, string value) { this.label = label; this.value = value; }
        }

        private sealed class BallyPage
        {
            public string title;
            public readonly List<BallyRow> rows = new List<BallyRow>();
            public string note = "";
        }

        private sealed class BallyAction
        {
            public string caption, image;
            public Action action;
            public BallyAction(string caption, string image, Action action)
            { this.caption = caption; this.image = image; this.action = action; }
        }

        private readonly HashSet<string> ballyNoopPaths = new HashSet<string>();
        private string ballyLastPath = null;
        private string ballyConfirm = "";
        private string ballyNotice = "";
        private BallyClearPeriodController ballyClearPeriodController;
        private BallyClearPeriodPhase ballyClearPeriodLastPhase = BallyClearPeriodPhase.Idle;
        private string ballyClearPeriodResult = "";
        private bool ballyMixerView;
        private int ballyTouchCount;
        private int ballyVideoPatternIndex;
        private bool ballyVideoFullScreen;
        // Read-only metadata captured from SBoxRouletteHello (Android board session).
        private bool ballyHelloCaptured;
        private int ballyHelloMathRevision;
        private int ballyHelloProfile;
        private int ballyHelloCapabilities;
        private int ballyHelloMaximumSpotBet;
        private int ballyHelloMaximumTotalBet;
        private int ballyHelloRecordCount;
        private uint ballyHelloCoinValue;
        private readonly Color[] ballyVideoColors =
            { Color.white, Color.red, Color.green, Color.blue, Color.black };

        private void AddBallyNode(string path, string title, string image, bool noop = false)
        {
            if (!cabinetNodes.ContainsKey(path))
                cabinetNodes.Add(path, new MenuNode { path = path, title = title, image = image });
            if (noop) ballyNoopPaths.Add(path);
        }

        private bool IsBallyNoopPath(string path)
        {
            return path != null && ballyNoopPaths.Contains(path);
        }

        private static string BallyLeafName(string path)
        {
            int slash = path.LastIndexOf('/');
            return (slash < 0 ? path : path.Substring(slash + 1)).Replace('\n', ' ');
        }

        private void ResetBallyLocalPreviews()
        {
            BallyClearPeriodCancelIfActive("Clear Period cancelled: left Clear Period page");
            ballyVideoFullScreen = false;
            ballyCertificateNoncePreview = false;
            ballyTakeNPlayEnabledPreview = false;
            ballyTakeNPlaySecurePreview = true;
            ballyDhcpUseCommHost = true;
            ballyDhcpUseCertHost = true;
            ballyPowerSavePreviewEnabled = false;
            ballyRngCapturePreviewStatus = "Not Started";
            ballyBngSelectedRow = 3;
            ballyVersionScrollPath = null;
            ballyVersionScrollOffset = 0f;
            ballyJurisdictionScrollPath = null;
            ballyJurisdictionScrollOffset = 0f;
            ballyLicenseScrollPath = null;
            ballyLicenseScrollOffset = 0f;
            ballyLanguageScrollPath = null;
            ballyLanguageScrollOffset = 0f;
            ballyGameScrollPath = null;
            ballyGameScrollOffset = 0f;
            ballyClockShowTimeZones = false;
            ballyClockEditingField = -1;
            ballyClockSelectedField = -1;
            ballyClockKeypadBuffer = "";
            ballyClockHasPending = false;
            ballyClockPendingZoneIndex = -1;
            ballyClockTimeEdited = false;
            ballyClockTimeZoneSelection = -1;
            ballyClockTimeTexts = new Text[3];
            ballyClockDateTexts = new Text[3];
            ballyClockDayText = null;
            ballyClockZoneText = null;
        }

        private void LoadBallyMenu()
        {
            cabinetNodes.Clear();
            cabinetReports.Clear();
            ballyNoopPaths.Clear();
            ballyLastPath = null;
            ballyConfirm = "";
            ballyNotice = "";
            ballyTouchCount = 0;
            ResetBallyLocalPreviews();

            const string green = "green-120x60";
            const string red = "red-120x60";
            const string purple = "periwinkle-120x60";
            const string orange = "orange-120x60";

            // ----- Top level (PDF functional entries + screenshot-only noop entries)
            AddBallyNode("/Accounting", "Accounting", green);
            AddBallyNode("/Diagnostics", "Diagnostics", red);
            AddBallyNode("/History", "History", purple);
            AddBallyNode("/Setup", "Setup", orange);
            AddBallyNode("/Out Of Service", "Out Of\nService", "lt-purple-120x60");
            AddBallyNode("/Commands", "Commands", orange, true);
            AddBallyNode("/Synchronized Bank Display", "Synchronized\nBank Display", orange, true);

            // ----- Accounting
            AddBallyNode("/Accounting/Machine Accounting", "Machine\nAccounting", green);
            AddBallyNode("/Accounting/Machine Accounting/Master Accounting", "Master\nAccounting", green);
            AddBallyNode("/Accounting/Machine Accounting/Period Accounting", "Period\nAccounting", green);
            AddBallyNode("/Accounting/Game Accounting", "Game\nAccounting", green);
            AddBallyNode("/Accounting/Game Accounting/Game Master", "Game\nMaster", green);
            AddBallyNode("/Accounting/Game Accounting/Game Period", "Game\nPeriod", green);
            AddBallyNode("/Accounting/Game Accounting/Prize Master", "Prize\nMaster", green);
            AddBallyNode("/Accounting/Game Accounting/Prize Period", "Prize\nPeriod", green);
            AddBallyNode("/Accounting/Protocol Accounting", "Protocol\nAccounting", green);
            AddBallyNode("/Accounting/Security Accounting", "Security\nAccounting", green);
            AddBallyNode("/Accounting/Error Accounting", "Error\nAccounting", green);
            AddBallyNode("/Accounting/Clear Period Accounting", "Clear Period\nAccounting", green);
            AddBallyNode("/Accounting/Bill Accounting", "Bill\nAccounting", green);

            // ----- Diagnostics
            AddBallyNode("/Diagnostics/Jurisdiction Information", "Jurisdiction\nInformation", red);
            AddBallyNode("/Diagnostics/Jurisdiction Information/Jurisdiction Limits", "Jurisdiction\nLimits", red);
            AddBallyNode("/Diagnostics/Jurisdiction Information/Jurisdiction Bit Codes", "Jurisdiction\nBit Codes", red, true);
            AddBallyNode("/Diagnostics/Version Information", "Version\nInformation", red);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics", "Peripheral\nDiagnostics", red);
            // Route segments must not contain '/', so "Input/Output" and "I/O" use
            // space-separated path names; the displayed button titles keep the slashes.
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics", "Input/Output\nDiagnostics", red);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Door Button IO Diagnostics", "Door/Button I/O\nDiagnostics", red);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Bill Validator Test", "Bill Validator\nTest", red);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Printer Test", "Printer Test", red);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Cabinet IO Diagnostics", "Cabinet I/O\nDiagnostics", red, true);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Processor IO Diagnostics", "Processor I/O\nDiagnostics", red, true);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Coin Acceptor Test", "Coin Acceptor\nTest", red, true);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Input Output Diagnostics/Hopper Test", "Hopper\nTest", red, true);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Video Diagnostics", "Video\nDiagnostics", red);
            AddBallyNode("/Diagnostics/Peripheral Diagnostics/Sound Diagnostic", "Sound\nDiagnostic", red);
            AddBallyNode("/Diagnostics/Game Diagnostics", "Game\nDiagnostics", red);
            AddBallyNode("/Diagnostics/Memory Diagnostics", "Memory\nDiagnostics", red, true);
            AddBallyNode("/Diagnostics/Com Port Diagnostics", "Com Port\nDiagnostics", red, true);

            // ----- History
            AddBallyNode("/History/Game Play History", "Game Play\nHistory", purple);
            AddBallyNode("/History/Event History", "Event\nHistory", purple);
            AddBallyNode("/History/Game Event History", "Game Event\nHistory", purple);
            AddBallyNode("/History/Transaction History", "Transaction\nHistory", purple);
            AddBallyNode("/History/Transaction History/Bill In History", "Bill In\nHistory", purple);
            AddBallyNode("/History/Transaction History/Cash Out History", "Cash Out\nHistory", purple);
            AddBallyNode("/History/Transaction History/Hand Pay History", "Hand Pay\nHistory", purple);
            AddBallyNode("/History/Transaction History/Voucher History", "Voucher\nHistory", purple);
            AddBallyNode("/History/Transaction History/Voucher History/Voucher In History", "Voucher In\nHistory", purple);
            AddBallyNode("/History/Transaction History/Voucher History/Voucher Out History", "Voucher Out\nHistory", purple);
            AddBallyNode("/History/Transaction History/Voucher History/Voucher Reject History", "Voucher\nReject\nHistory", purple);
            AddBallyNode("/History/Transaction History/Bonus History", "Bonus\nHistory", purple);
            AddBallyNode("/History/Progressive Wins History", "Progressive\nWins History", purple);
            AddBallyNode("/History/Card History", "Card History", purple, true);
            AddBallyNode("/History/Take 'n Play History", "Take 'n Play\nHistory", purple, true);
            AddBallyNode("/History/Certificate History", "Certificate\nHistory", purple, true);
            AddBallyNode("/History/Forensic Capture History", "Forensic\nCapture", purple, true);
            AddBallyNode("/History/PrizeSaver History", "PrizeSaver\nHistory", purple, true);
            AddBallyNode("/History/Scheduler History", "Scheduler\nHistory", purple, true);

            // ----- Setup
            AddBallyNode("/Setup/Touch Screens Setup", "Touch Screens\nSetup", orange);
            AddBallyNode("/Setup/Touch Screens Setup/Main Screen", "Main Screen", orange);
            AddBallyNode("/Setup/Touch Screens Setup/ideck Screen", "ideck Screen", orange);
            AddBallyNode("/Setup/Sound Setup", "Sound\nSetup", orange);
            AddBallyNode("/Setup/Game Setup", "Game\nSetup", orange);
            AddBallyNode("/Setup/Machine Setup", "Machine\nSetup", orange);
            AddBallyNode("/Setup/Machine Setup/Machine Info Setup", "Machine Info\nSetup", orange);
            AddBallyNode("/Setup/Machine Setup/Device Setup", "Device\nSetup", orange);
            AddBallyNode("/Setup/Machine Setup/Hard Meter Setup", "Hard Meter\nSetup", orange);
            AddBallyNode("/Setup/Machine Setup/Language Setup", "Language\nSetup", orange);
            AddBallyNode("/Setup/Machine Setup/Coin Acceptor Setup", "Coin Acceptor\nSetup", orange, true);
            AddBallyNode("/Setup/Machine Setup/Power Save", "Power\nSave", orange, true);
            AddBallyNode("/Setup/Credit Setup", "Credit\nSetup", orange);
            AddBallyNode("/Setup/Clock Setup", "Clock\nSetup", orange);
            AddBallyNode("/Setup/Comm Setup", "Comm\nSetup", orange);
            AddBallyNode("/Setup/Comm Setup/Protocol Select", "Protocol\nSelect", orange);
            AddBallyNode("/Setup/Comm Setup/Progressive Setup", "Progressive\nSetup", orange);
            AddBallyNode("/Setup/Comm Setup/DHCP Extension Setup", "DHCP\nExtension", orange, true);
            AddBallyNode("/Setup/Comm Setup/BNG Setup", "BNG\nSetup", orange, true);
            AddBallyNode("/Setup/Comm Setup/Certificate Setup", "Certificate\nSetup", orange, true);
            AddBallyNode("/Setup/Comm Setup/Ip Setup", "Ip\nSetup", orange, true);
            AddBallyNode("/Setup/Voucher Data Setup", "Voucher Data\nSetup", orange);
            AddBallyNode("/Setup/Take 'n Play Setup", "Take 'n Play\nSetup", orange, true);
            AddBallyNode("/Setup/Voucher Setup", "Voucher\nSetup", orange, true);

            cabinetFont = OriginalBitmapFont.Load("cabinet_arial_bold_8_black");
        }

        // ---------- Page layout ----------
        private void DrawBallyPage(float h)
        {
            float width = cabinetScreen.rect.width;
            if (ballyLastPath != cabinetPath)
            {
                BallyLogMenuTransition(ballyLastPath, cabinetPath);
                ballyLastPath = cabinetPath;
                ballyConfirm = "";
                ballyNotice = "";
                ballyMixerView = false;
                ballyTouchCount = 0;
                ballyEventPage = 0;
                ResetBallyLocalPreviews();
            }
            bool navigation = cabinetNodes.Values.Any(n => MenuParent(n.path) == cabinetPath);
            if (string.IsNullOrEmpty(cabinetPath) || navigation)
            {
                // Original Bally screenshots (Accounting-DebugMeters.PNG,
                // Accounting-MachineAccounting.PNG) keep the root column plus every
                // ancestor level side by side; all columns stay clickable.
                DrawBallyCascade();
                if (!string.IsNullOrEmpty(cabinetPath))
                    CabinetButton(new Rect(5, h - 65, 120, 60), "Back", "lt-purple-120x60", CabinetBack);
                CabinetButton(new Rect(130, h - 65, 160, 60), "Return\nTo Game", "gold-120x60", CloseCabinetMenu);
                return;
            }

#if UNITY_ANDROID && !UNITY_EDITOR
            if (DrawCardBatch(h)) return;
#endif
            string eventLeaf = BallyLeafName(cabinetPath);
            if (eventLeaf == "Game Play History" && useBoardSession)
            {
                DrawBallyNoHistoryPage(eventLeaf, h, "No verified card history available",
                    "Current round information is available in Card Details");
                return;
            }
            if (eventLeaf == "Event History" || eventLeaf == "Game Event History")
            {
                DrawBallyEventHistoryPage(eventLeaf == "Game Event History", h);
                return;
            }
            bool emptyHistory = eventLeaf == "Card History" ||
                eventLeaf == "Take 'n Play History" ||
                eventLeaf == "Certificate History" ||
                eventLeaf == "Forensic Capture History" ||
                eventLeaf == "PrizeSaver History" ||
                eventLeaf == "Scheduler History";
            if (eventLeaf == "Bonus History")
            {
                emptyHistory = true;
                if (recordedRoundPages != null)
                {
                    for (int i = 0; i < recordedRoundPages.Count; ++i)
                    {
                        RecordedRound round = recordedRoundPages[i];
                        if (round != null && round.present && round.hasDoubleUp && round.doubleUp != null)
                        {
                            emptyHistory = false;
                            break;
                        }
                    }
                }
            }
            if (emptyHistory)
            {
                DrawBallyNoHistoryPage(eventLeaf, h);
                return;
            }
            if (eventLeaf == "Bill In History" || eventLeaf == "Cash Out History" ||
                eventLeaf == "Hand Pay History" || eventLeaf == "Voucher In History" ||
                eventLeaf == "Voucher Out History" || eventLeaf == "Voucher Reject History")
            {
                DrawBallyTransactionHistoryPage(eventLeaf, h);
                return;
            }
            if (eventLeaf == "Progressive Wins History")
            {
                bool anyProgressive = false;
                if (recordedRoundPages != null)
                {
                    for (int i = 0; i < recordedRoundPages.Count && !anyProgressive; ++i)
                    {
                        RecordedRound round = recordedRoundPages[i];
                        if (round == null || !round.present || round.historyPayOverrides == null) continue;
                        for (int p = 0; p < round.historyPayOverrides.Length; ++p)
                        {
                            RecordedHistoryPayOverride pay = round.historyPayOverrides[p];
                            if (pay != null && pay.progressiveLevel > 0 && pay.amount > 0)
                            {
                                anyProgressive = true;
                                break;
                            }
                        }
                    }
                }
                if (!anyProgressive)
                {
                    DrawBallyNoHistoryPage(eventLeaf, h,
                        "SBox progressive wins provider is unavailable locally",
                        "No local progressive wins recorded",
                        "No Local Progressive Wins");
                    return;
                }
            }
            if (eventLeaf == "Master Accounting" || eventLeaf == "Period Accounting")
            {
                DrawBallyAccountingPage(eventLeaf, eventLeaf == "Period Accounting", h);
                return;
            }
            if (eventLeaf == "Game Master" || eventLeaf == "Game Period")
            {
                BallyCardAccountTotals cardAccount;
                bool cardReady = BallyCardTryAccountTotals(eventLeaf == "Game Period", out cardAccount);
                bool boardReady = BoardFresh;
                // Card account wins when complete; otherwise the original live-board
                // fallback is available only while a fresh, ready board exists.
                if (!boardReady || cardReady)
                {
                    DrawBallyGameAccountingPage(
                        eventLeaf == "Game Master" ? "Game Master Accounting" : "Game Period Accounting",
                        eventLeaf == "Game Period", h);
                    return;
                }
            }
            if (eventLeaf == "Prize Master" || eventLeaf == "Prize Period")
            {
                DrawBallyPrizeAccountingPage(
                    eventLeaf == "Prize Master" ? "Prize Master Accounting" : "Prize Period Accounting",
                    eventLeaf == "Prize Period", h);
                return;
            }
            if (eventLeaf == "Security Accounting")
            {
                DrawBallySecurityAccountingPage(h);
                return;
            }
            if (eventLeaf == "Error Accounting")
            {
                DrawBallyErrorAccountingPage(h);
                return;
            }
            if (eventLeaf == "Clear Period Accounting")
            {
                DrawBallyClearPeriodPage(h);
                return;
            }
            if (eventLeaf == "Protocol Accounting")
            {
                DrawBallyProtocolAccountingPage(h);
                return;
            }
            if (eventLeaf == "Bill Accounting")
            {
                DrawBallyBillAccountingPage(h);
                return;
            }
            if (eventLeaf == "Jurisdiction Limits")
            {
                DrawBallyJurisdictionLimitsPage(h);
                return;
            }
            if (eventLeaf == "Version Information")
            {
                DrawBallyVersionSummaryPage(h);
                return;
            }
            if (eventLeaf == "Bill Validator Test")
            {
                DrawBallyBillValidatorTestPage(h);
                return;
            }
            if (eventLeaf == "Printer Test")
            {
                DrawBallyPrinterTestPage(h);
                return;
            }
            if (eventLeaf == "Door Button IO Diagnostics")
            {
                DrawBallyCabinetInputsPage(h);
                return;
            }
            if (eventLeaf == "Video Diagnostics")
            {
                DrawBallyVideoDiagnosticsPage(h);
                return;
            }
            if (eventLeaf == "Sound Diagnostic")
            {
                DrawBallySoundDiagnosticPage(h);
                return;
            }
            if (eventLeaf == "Game Diagnostics")
            {
                DrawBallyGameDiagnosticsPage(h);
                return;
            }
            if (eventLeaf == "Language Setup")
            {
                DrawBallyLanguageSetupPage(h);
                return;
            }
            if (eventLeaf == "Clock Setup")
            {
                DrawBallyClockSetupPage(h);
                return;
            }
            if (eventLeaf == "Sound Setup")
            {
                DrawBallySoundSetupPage(h);
                return;
            }
            if (eventLeaf == "Hard Meter Setup")
            {
                DrawBallyHardMeterSetupPage(h);
                return;
            }
            if (eventLeaf == "Device Setup")
            {
                DrawBallyDeviceSetupPage(h);
                return;
            }
            if (eventLeaf == "Protocol Select")
            {
                DrawBallyProtocolSelectPage(h);
                return;
            }
            if (eventLeaf == "Credit Setup")
            {
                DrawBallyCreditSetupPage(h);
                return;
            }
            if (eventLeaf == "Machine Info Setup")
            {
                DrawBallyMachineInfoSetupPage(h);
                return;
            }
            if (eventLeaf == "Voucher Data Setup")
            {
                DrawBallyVoucherDataSetupPage(h);
                return;
            }
            if (eventLeaf == "Take 'n Play Setup")
            {
                DrawBallyTakeNPlaySetupPage(h);
                return;
            }
            if (eventLeaf == "Out Of Service")
            {
                DrawBallyOutOfServicePage(h);
                return;
            }
            if (eventLeaf == "Main Screen")
            {
                DrawBallyTouchScreenSetupPage(h, false);
                return;
            }
            if (eventLeaf == "ideck Screen")
            {
                DrawBallyTouchScreenSetupPage(h, true);
                return;
            }
            if (eventLeaf == "Game Setup")
            {
                DrawBallyGameSetupPage(h);
                return;
            }
            if (eventLeaf == "Progressive Setup")
            {
                DrawBallyProgressiveSetupPage(h);
                return;
            }
            if (eventLeaf == "Ip Setup")
            {
                DrawBallyIpSetupPage(h);
                return;
            }
            if (eventLeaf == "Certificate Setup")
            {
                DrawBallyCertificateSetupPage(h);
                return;
            }
            if (eventLeaf == "Coin Acceptor Setup")
            {
                DrawBallyCoinAcceptorSetupPage(h);
                return;
            }
            if (eventLeaf == "DHCP Extension Setup")
            {
                DrawBallyDhcpExtensionSetupPage(h);
                return;
            }
            if (eventLeaf == "Power Save")
            {
                DrawBallyPowerSavePage(h);
                return;
            }
            if (eventLeaf == "RNG")
            {
                DrawBallyRngCaptureSetupPage(h);
                return;
            }
            if (eventLeaf == "Memory Diagnostics")
            {
                DrawBallyMemoryDiagnosticsPage(h);
                return;
            }
            if (eventLeaf == "Com Port Diagnostics")
            {
                DrawBallyComPortDiagnosticsPage(h);
                return;
            }
            if (eventLeaf == "License Management")
            {
                DrawBallyLicenseManagementPage(h);
                return;
            }
            if (eventLeaf == "Export Data")
            {
                DrawBallyExportEgmDataPage(h);
                return;
            }
            if (eventLeaf == "BNG Setup")
            {
                DrawBallyBngSetupPage(h);
                return;
            }

            BallyPage page = BuildBallyPage(cabinetPath);
            UiText(cabinetScreen, new Rect(30, 12, width - 60, 42), page.title, 26, Color.white);

            if (BallyLeafName(cabinetPath) == "Video Diagnostics")
            {
                var patch = UiImage(cabinetScreen, new Rect(50, 70, 260, 150), Texture2D.whiteTexture, "Video test pattern");
                patch.color = ballyVideoColors[ballyVideoPatternIndex % ballyVideoColors.Length];
                // Screenshot-only sub buttons are intentional no-ops (PDF only requires Video Diagnostics).
                string[] noopCaptions = { "Red Purity", "Green Purity", "Blue Purity", "Dot Alignment", "Graph Alignment", "White Temp" };
                for (int i = 0; i < noopCaptions.Length; i++)
                {
                    int col = i % 3;
                    int row = i / 3;
                    CabinetButton(new Rect(340 + col * 210, 70 + row * 70, 200, 56), noopCaptions[i], "red-120x60", () => { });
                }
            }

            const int perPage = 13;
            int totalPages = Mathf.Max(1, Mathf.CeilToInt(page.rows.Count / (float)perPage));
            if (cabinetPage >= totalPages) cabinetPage = totalPages - 1;
            if (cabinetPage < 0) cabinetPage = 0;
            int start = cabinetPage * perPage;
            int count = Mathf.Min(perPage, page.rows.Count - start);
            float rowY = BallyLeafName(cabinetPath) == "Video Diagnostics" ? 240f : 68f;
            float half = (width - 100f) * 0.55f;
            for (int i = 0; i < count; i++)
            {
                BallyRow row = page.rows[start + i];
                Text left = UiText(cabinetScreen, new Rect(50, rowY, half, 28), row.label, 19, row.color);
                left.alignment = TextAnchor.MiddleLeft;
                Text right = UiText(cabinetScreen, new Rect(50 + half, rowY, width - 100 - half, 28), row.value, 19, row.color);
                right.alignment = TextAnchor.MiddleRight;
                rowY += 30f;
            }
            string note = page.note;
            if (!string.IsNullOrEmpty(ballyNotice))
                note = string.IsNullOrEmpty(note) ? ballyNotice : ballyNotice + "\n" + note;
            if (!string.IsNullOrEmpty(note))
            {
                Text noteLabel = UiText(cabinetScreen, new Rect(50, rowY + 4, width - 100, 52), note, 15, new Color(1f, 0.86f, 0.42f, 1f));
                noteLabel.alignment = TextAnchor.UpperLeft;
            }

            // Action buttons row (above footer)
            List<BallyAction> actions = BuildBallyActions(cabinetPath);
            float ax = 40f;
            for (int i = 0; i < actions.Count && ax + 180f < width; i++)
            {
                BallyAction a = actions[i];
                CabinetButton(new Rect(ax, h - 145, 180, 56), a.caption, a.image, a.action);
                ax += 190f;
            }

            // Footer
            CabinetButton(new Rect(5, h - 65, 160, 60), "Return\nTo Game", "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(170, h - 65, 120, 60), "Back", "lt-purple-120x60", CabinetBack);
            if (totalPages > 1)
            {
                if (cabinetPage > 0)
                    CabinetButton(new Rect(width - 290, h - 65, 110, 60), "Prev", "blue-panel", () => { cabinetPage--; DrawCabinetPage(); });
                UiText(cabinetScreen, new Rect(width - 175, h - 65, 70, 60), (cabinetPage + 1) + "/" + totalPages, 16, Color.white);
                if (cabinetPage + 1 < totalPages)
                    CabinetButton(new Rect(width - 100, h - 65, 90, 60), "Next", "blue-panel", () => { cabinetPage++; DrawCabinetPage(); });
            }
        }

        private BallyPage BallyPendingPage(string title, string feature)
        {

            // [NO_SBOX_SOURCE] Unsupported/pending menu leaves (tests, setup queries, hardware histories, noop routes): no verified algorithm-card query or reply; rows deliberately say Pending SBox integration instead of fabricating data.
            var page = new BallyPage { title = title };
            page.rows.Add(new BallyRow("SBox interface", feature));
            page.rows.Add(new BallyRow("Status", "Pending SBox integration"));
            page.note = "Reserved interface stub (TODO(SBox) in CabinetBallyInterfaces).";
            return page;
        }

        private BallyPage BuildBallyPage(string path)
        {
            string leaf = BallyLeafName(path);
            switch (leaf)
            {
                case "Master Accounting":
                case "Period Accounting":
                {
                    bool period = leaf == "Period Accounting";
                    var page = new BallyPage { title = leaf };
                    var meters = ReadBallyMachineMeters(period);
                    page.rows.Add(new BallyRow("Coin In", BallyAccountingRules.MeterText(meters.CoinIn)));
                    page.rows.Add(new BallyRow("Coin Out", BallyAccountingRules.MeterText(meters.CoinOut)));
                    page.rows.Add(new BallyRow("Total Games Played", BallyAccountingRules.MeterText(meters.Games, true)));
                    page.rows.Add(new BallyRow("Bill In", BallyAccountingRules.MeterText(meters.Bills)));
                    page.rows.Add(new BallyRow("Net SAS units (Out - In)", meters.Net));
                    page.rows.Add(new BallyRow("Return % (Out / In)", meters.Yield));
                    page.note = BallyMeterSourceStatus() + (period ? " · same-source baseline required" : "");
                    return page;
                }
                case "Game Master":
                case "Game Period":
                {
                    var page = new BallyPage { title = leaf };
                    AddBallyBoardRows(page, leaf == "Game Period");
                    page.note = "Source: SBox board state when online; otherwise the active local roulette session ledger.";
                    return page;
                }
                case "Prize Master":
                case "Prize Period":
                {
                    bool period = leaf == "Prize Period";
                    var page = new BallyPage { title = leaf };
#if UNITY_ANDROID && !UNITY_EDITOR
                    if (useBoardSession)
                    {
                        if (BoardFresh)
                        {
                            var s = board.State;
                            AddBallyBoardValue(page, "Winning rounds", "winningRounds", s.WinningRounds, period);
                            AddBallyBoardValue(page, "Double rounds", "doubleRounds", s.DoubleRounds, period);
                            page.rows.Add(new BallyRow("Current total bet", s.TotalBet.ToString()));
                            page.rows.Add(new BallyRow("Current unpaid win", s.UnpaidWin.ToString()));
                            page.rows.Add(new BallyRow("Denomination (cents) / chip", BoardDenominationCents(s) + " / " + boardChip));
                        }
                        else page.rows.Add(new BallyRow("Board state", "Unavailable"));
                        page.note = "SBox 20105 · current player · prize breakdown unavailable";
                        return page;
                    }
#endif
                    if (session != null)
                    {
                        AddBallyLocalPrizeRows(page, period);
                        page.note = period ? "Local prize ledger period = current session counters − locally stored baselines; SBox prize accounting unavailable."
                                           : "Source: local roulette session prize ledger; SBox prize accounting unavailable.";
                    }
                    else
                    {
                        page.rows.Add(new BallyRow("Prize ledger", "Local roulette session unavailable"));
                        page.note = "SBox prize accounting interface awaits integration.";
                    }
                    return page;
                }
                case "Protocol Accounting":
                {
                    var page = new BallyPage { title = leaf };
                    if (session != null)
                    {
                        AddBallyLocalProtocolRows(page);
                        page.note = "Source: local roulette session protocol and ledger; SBox SAS protocol accounting query awaits integration.";
                    }
                    else
                    {
                        page.rows.Add(new BallyRow("Protocol accounting", "Local roulette session unavailable"));
                        page.note = "SBox protocol accounting interface awaits integration.";
                    }
                    return page;
                }
                case "Security Accounting":
                {
                    var page = new BallyPage { title = leaf };
#if UNITY_ANDROID && !UNITY_EDITOR
                    page.rows.Add(new BallyRow("Session level", cabinetLevel > 0 ? "Level " + cabinetLevel : "Not logged in"));
                    page.rows.Add(new BallyRow("Session expires in", cabinetLevel > 0 ? Mathf.Max(0, Mathf.CeilToInt(cabinetSessionDeadline - Time.realtimeSinceStartup)) + " s" : "—"));
                    page.rows.Add(new BallyRow("Current path", string.IsNullOrEmpty(cabinetPath) ? "/" : cabinetPath));
#else
                    page.rows.Add(new BallyRow("Session", "Editor / PC preview session"));
#endif
                    page.rows.Add(new BallyRow("Last login method", PlayerPrefs.GetString("CabinetBally.Audit.LastLoginMethod", "No local login recorded")));
                    page.rows.Add(new BallyRow("Last login time", BallyLocalTimestamp("CabinetBally.Audit.LastLoginAtTicks")));
                    page.rows.Add(new BallyRow("Last login level", PlayerPrefs.GetInt("CabinetBally.Audit.LastLoginLevel", 0).ToString()));
                    page.rows.Add(new BallyRow("Local login count", PlayerPrefs.GetInt("CabinetBally.Audit.LoginCount", 0).ToString()));
                    page.rows.Add(new BallyRow("Security audit", "Pending SBox integration"));
                    page.note = "Source: local menu session and login audit; SBox security audit history awaits integration.";
                    object result = CabinetBallyInterfaces.SboxQuerySecurityAudit();
                    if (result != null) page.rows.Add(new BallyRow("Audit result", result.ToString()));
                    return page;
                }
                case "Error Accounting":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Login failures", PlayerPrefs.GetInt("CabinetBally.Errors.Count", 0).ToString()));
                    page.rows.Add(new BallyRow("Last failure source", PlayerPrefs.GetString("CabinetBally.Errors.LastSource", "No local failures recorded")));
                    page.rows.Add(new BallyRow("Last failure", PlayerPrefs.GetString("CabinetBally.Errors.LastMessage", "—")));
                    page.rows.Add(new BallyRow("Last failure time", BallyLocalTimestamp("CabinetBally.Errors.LastAtTicks")));
                    page.rows.Add(new BallyRow("Out Of Service changes", PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0).ToString()));
#if UNITY_ANDROID && !UNITY_EDITOR
                    page.rows.Add(new BallyRow("Board status", string.IsNullOrEmpty(boardMessage) ? "—" : boardMessage));
#else
                    page.rows.Add(new BallyRow("Board status", "Editor preview"));
#endif
                    page.rows.Add(new BallyRow("SBox error counters", "Pending SBox integration"));
                    page.note = "Source: local client error journal (login failures and menu events); SBox hardware error meters await integration.";
                    return page;
                }
                case "Clear Period Accounting":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Baseline store", "SQLite versioned baseline batch (machine scope)"));
                    page.rows.Add(new BallyRow("Required scope", BallyClearPeriodRules.DescribeSources(BallyClearPeriodConfiguredSources())));
                    page.rows.Add(new BallyRow("Commit rule", "Every required source snapshot and the local PeriodBill clear commit in one transaction"));
                    page.rows.Add(new BallyRow("Machine meters", "Lifetime meters are not reset; no physical clear command is sent"));
                    if (ballyConfirm == "clearPeriod")
                        page.note = "Confirm Clear Period for every source listed above?";
                    else
                        page.note = "Clear Period saves a new baseline batch and clears local PeriodBill only after the complete required snapshot succeeds.";
                    return page;
                }
                case "Jurisdiction Limits":
                {
                    var page = new BallyPage { title = leaf };
                    AddBallyHelloLimitRows(page);
                    page.note = "Read-only limits reported by the current SBox roulette session; editing jurisdiction settings awaits SBox API.";
                    return page;
                }
                case "Version Information":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Application", Application.productName));
                    page.rows.Add(new BallyRow("App version", Application.version));
                    page.rows.Add(new BallyRow("Unity version", Application.unityVersion));
                    page.rows.Add(new BallyRow("Device model", SystemInfo.deviceModel));
                    page.rows.Add(new BallyRow("Operating system", SystemInfo.operatingSystem));
                    page.rows.Add(new BallyRow("Platform", Application.platform.ToString()));
                    page.note = "Local application/device information.";
                    return page;
                }
                case "Door Button IO Diagnostics":
                {
                    var page = new BallyPage { title = leaf };
                    bool recent = Time.unscaledTime - cabinetInputTime <= 1f;
                    if (recent)
                    {
                        page.rows.Add(new BallyRow("Inputs high / low", ((uint)cabinetInputHigh).ToString("X8") + "  " + ((uint)cabinetInputLow).ToString("X8")));
                        page.rows.Add(new BallyRow("Printer status", cabinetPrinterState.ToString()));
                        page.rows.Add(new BallyRow("Bill acceptor status", cabinetBillState.ToString()));
                    }
                    else
                    {
                        page.rows.Add(new BallyRow("Input state", "No recent SBox input packet"));
                    }
                    page.rows.Add(new BallyRow("SBox packet source", "40001 (read-only)"));
                    page.note = "Read-only live I/O state; active door/button test awaits SBox API.";
                    return page;
                }
                case "Bill Validator Test":
                {
                    var page = BallyPendingPage(leaf, "Bill validator test command");
                    page.rows.Add(new BallyRow("Bill acceptor status", Time.unscaledTime - cabinetInputTime <= 1f ? cabinetBillState.ToString() : "No recent packet"));
                    CabinetBallyInterfaces.SboxStartBillValidatorTest();
                    return page;
                }
                case "Printer Test":
                {
                    var page = BallyPendingPage(leaf, "Printer test command");
                    page.rows.Add(new BallyRow("Printer status", Time.unscaledTime - cabinetInputTime <= 1f ? cabinetPrinterState.ToString() : "No recent packet"));
                    CabinetBallyInterfaces.SboxStartPrinterTest();
                    return page;
                }
                case "Video Diagnostics":
                {
                    var page = new BallyPage { title = leaf };
                    string[] names = { "White", "Red", "Green", "Blue", "Black" };
                    page.rows.Add(new BallyRow("Test pattern", names[ballyVideoPatternIndex % names.Length]));
                    page.rows.Add(new BallyRow("Display", "Local video test patch"));
                    page.note = "Use Next Pattern to step through local colour test patterns.";
                    return page;
                }
                case "Sound Diagnostic":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Test sound", "CabinetMenu/test-sound"));
                    page.rows.Add(new BallyRow("Audio source", audioSource != null ? "Ready" : "Unavailable"));
                    page.note = "Press Play Test Sound to verify local audio output.";
                    return page;
                }
                case "Game Diagnostics":
                {
                    var page = new BallyPage { title = leaf };
                    AddBallyGameDiagnostics(page);
                    page.note = "Source: current roulette board session state and hello metadata (read-only).";
                    return page;
                }
                case "Game Play History":
                {
                    var page = new BallyPage { title = leaf };
                    if (recordedRoundPages != null && recordedRoundPages.Count > 0)
                    {
                        for (int i = 0; i < recordedRoundPages.Count; i++)
                        {
                            RecordedRound r = recordedRoundPages[i];
                            if (r == null || !r.present) continue;
                            page.rows.Add(new BallyRow("Round " + (i + 1),
                                "Pocket " + r.pocket + "  Wager " + r.wager + "  Returned " + r.returned));
                        }
                    }
                    if (page.rows.Count == 0) page.rows.Add(new BallyRow("History", "No recorded rounds yet"));
                    page.note = "Source: locally recorded roulette rounds (newest first).";
                    return page;
                }
                case "Event History":
                {
                    var page = new BallyPage { title = leaf };
                    if (recordedRoundPages != null)
                    {
                        for (int i = 0; i < recordedRoundPages.Count; i++)
                        {
                            RecordedRound r = recordedRoundPages[i];
                            if (r == null || !r.present) continue;
                            page.rows.Add(new BallyRow("Game " + (i + 1),
                                "Pocket " + r.pocket + (r.returned > 0 ? "  WIN" : "  NO WIN") +
                                "  Wager " + r.wager + "  Returned " + r.returned));
                        }
                    }
                    if (page.rows.Count == 0) page.rows.Add(new BallyRow("Events", "No recorded events yet"));
                    page.note = "Source: locally recorded round outcomes (newest first); SBox event log unavailable.";
                    return page;
                }
                case "Game Event History":
                {
                    var page = new BallyPage { title = leaf };
                    if (recordedRoundPages != null)
                    {
                        for (int i = 0; i < recordedRoundPages.Count; i++)
                        {
                            RecordedRound r = recordedRoundPages[i];
                            if (r == null || !r.present) continue;
                            page.rows.Add(new BallyRow("Spin " + (i + 1),
                                "Pocket " + r.pocket + "  Wager " + r.wager + "  Returned " + r.returned));
                            if (r.hasDoubleUp && r.doubleUp != null)
                            {
                                int steps = r.doubleUp.steps != null ? r.doubleUp.steps.Length : 0;
                                page.rows.Add(new BallyRow("Double " + (i + 1),
                                    "Win " + r.doubleUp.finalWin + "  Steps " + steps +
                                    "  Complete " + r.doubleUp.complete + "  Took " + r.doubleUp.tookWin));
                            }
                        }
                    }
                    if (page.rows.Count == 0) page.rows.Add(new BallyRow("Game events", "No recorded game events yet"));
                    page.note = "Source: locally recorded spins and double-up events (newest first).";
                    return page;
                }
                case "Bill In History":
                case "Cash Out History":
                case "Hand Pay History":
                case "Voucher In History":
                case "Voucher Out History":
                case "Voucher Reject History":
                {
                    var page = BallyPendingPage(leaf, "History query: " + leaf);
                    object result = CabinetBallyInterfaces.SboxQueryHistory(leaf);
                    if (result != null) { page.rows.Clear(); page.rows.Add(new BallyRow("Result", result.ToString())); }
                    return page;
                }
                case "Bonus History":
                {
                    var page = new BallyPage { title = leaf };
                    if (recordedRoundPages != null)
                    {
                        for (int i = 0; i < recordedRoundPages.Count; i++)
                        {
                            RecordedRound r = recordedRoundPages[i];
                            if (r == null || !r.present || !r.hasDoubleUp || r.doubleUp == null) continue;
                            int steps = r.doubleUp.steps != null ? r.doubleUp.steps.Length : 0;
                            page.rows.Add(new BallyRow("Bonus " + (i + 1),
                                "Pocket " + r.pocket + "  Win " + r.doubleUp.finalWin +
                                "  Steps " + steps + "  Complete " + r.doubleUp.complete +
                                "  Took " + r.doubleUp.tookWin));
                        }
                    }
                    if (page.rows.Count == 0) page.rows.Add(new BallyRow("Bonuses", "No recorded double-up rounds yet"));
                    page.note = "Source: locally recorded double-up rounds (newest first); SBox bonus log unavailable.";
                    return page;
                }
                case "Progressive Wins History":
                {
                    var page = new BallyPage { title = leaf };
                    if (recordedRoundPages != null)
                    {
                        for (int i = 0; i < recordedRoundPages.Count; i++)
                        {
                            RecordedRound r = recordedRoundPages[i];
                            if (r == null || !r.present || r.historyPayOverrides == null) continue;
                            for (int p = 0; p < r.historyPayOverrides.Length; p++)
                            {
                                RecordedHistoryPayOverride pay = r.historyPayOverrides[p];
                                if (pay == null || pay.progressiveLevel <= 0 || pay.amount <= 0) continue;
                                page.rows.Add(new BallyRow("Win " + (i + 1),
                                    "Pocket " + r.pocket + "  Level " + pay.progressiveLevel + "  Amount " + pay.amount));
                            }
                        }
                    }
                    if (page.rows.Count == 0) page.rows.Add(new BallyRow("Progressive wins", "No progressive-level pays in local archive"));
                    page.note = "Source: locally recorded progressive pay overrides (newest first); SBox jackpot history unavailable.";
                    return page;
                }
                case "Main Screen":
                case "ideck Screen":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Touch targets", ballyTouchCount + " / 5"));
                    page.rows.Add(new BallyRow("Touch support", Input.touchSupported.ToString()));
                    page.rows.Add(new BallyRow("Screen size", Screen.width + " x " + Screen.height));
                    page.rows.Add(new BallyRow("Screen DPI", Screen.dpi > 0f ? Screen.dpi.ToString("0") : "Unknown"));
                    page.rows.Add(new BallyRow("Target screen", leaf == "ideck Screen" ? "ideck" : "Main"));
                    page.rows.Add(new BallyRow("Hardware calibration", "Pending SBox integration"));
                    page.note = ballyTouchCount >= 5 ? "Local touch check passed (5/5)." : "Tap Target five times for a local touch check.";
                    return page;
                }
                case "Sound Setup":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Master volume", CabinetVolumeLevel() + " / 10"));
                    page.note = "Changes are saved locally in PlayerPrefs and applied to playback volume.";
                    return page;
                }
                case "Machine Info Setup":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Device", SystemInfo.deviceModel));
                    page.rows.Add(new BallyRow("Device name", SystemInfo.deviceName));
                    page.rows.Add(new BallyRow("Operating system", SystemInfo.operatingSystem));
                    page.rows.Add(new BallyRow("Application", Application.productName + " " + Application.version));
                    page.rows.Add(new BallyRow("Unity version", Application.unityVersion));
                    page.rows.Add(new BallyRow("Processor count", SystemInfo.processorCount.ToString()));
                    page.rows.Add(new BallyRow("System memory MB", SystemInfo.systemMemorySize.ToString()));
                    page.rows.Add(new BallyRow("Screen", Screen.width + " x " + Screen.height));
                    page.rows.Add(new BallyRow("Device ID fingerprint", BallyDeviceFingerprint()));
                    string boardId = System.IO.Path.Combine(Application.persistentDataPath, "sbox-board-id.txt");
                    page.rows.Add(new BallyRow("SBox board ID", System.IO.File.Exists(boardId) ? "Configured" : "Not configured"));
                    page.rows.Add(new BallyRow("Machine data setup", "Pending SBox integration"));
                    page.note = "Local device information shown; machine identity setup awaits SBox API.";
                    return page;
                }
                case "Language Setup":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("System language", Application.systemLanguage.ToString()));
                    page.rows.Add(new BallyRow("Culture", CultureInfo.CurrentCulture.Name));
                    page.rows.Add(new BallyRow("UI culture", CultureInfo.CurrentUICulture.Name));
                    page.rows.Add(new BallyRow("Date format", CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern));
                    page.rows.Add(new BallyRow("Time zone", TimeZoneInfo.Local.DisplayName));
                    page.rows.Add(new BallyRow("Language change", "Pending SBox integration"));
                    page.note = "Language menu setup will be connected to SBox settings API.";
                    return page;
                }
                case "Clock Setup":
                {
                    var page = new BallyPage { title = leaf };
                    page.rows.Add(new BallyRow("Local time", DateTime.Now.ToString("yyyy-MM-dd  HH:mm:ss")));
                    page.rows.Add(new BallyRow("UTC time", DateTime.UtcNow.ToString("HH:mm:ss")));
                    page.rows.Add(new BallyRow("Time zone", TimeZoneInfo.Local.DisplayName));
                    page.rows.Add(new BallyRow("UTC offset", TimeZoneInfo.Local.BaseUtcOffset.ToString()));
                    page.rows.Add(new BallyRow("Session uptime", TimeSpan.FromSeconds(Time.realtimeSinceStartup).ToString(@"d\.hh\:mm\:ss")));
                    page.rows.Add(new BallyRow("RTC set", "Pending SBox integration"));
                    page.note = "Local clock shown; writing the machine RTC awaits SBox API.";
                    return page;
                }
                case "Game Setup":
                {
                    var page = new BallyPage { title = leaf };
                    AddBallyGameSetupRows(page);
                    page.note = "Read-only active roulette game parameters; editing SBox game configuration awaits SBox API.";
                    return page;
                }
                case "Credit Setup":
                {
                    var page = new BallyPage { title = leaf };
                    if (session != null)
                    {
                        page.rows.Add(new BallyRow("Credit", session.Credit.ToString()));
                        page.rows.Add(new BallyRow("Denomination", session.Denomination.ToString()));
                        page.rows.Add(new BallyRow("Selected chip", session.Chip.ToString()));
                        page.rows.Add(new BallyRow("Total bet", session.TotalBet.ToString()));
                        var p = session.Profile;
                        page.rows.Add(new BallyRow("Max total bet", p != null ? p.MaximumTotalBet.ToString() : "—"));
                        page.rows.Add(new BallyRow("Denomination levels", p != null && p.Denominations != null ? p.Denominations.Length.ToString() : "—"));
                    }
                    else page.rows.Add(new BallyRow("Credit settings", "Local roulette session unavailable"));
                    page.note = "Read-only current credit settings; changing machine credit configuration awaits SBox API.";
                    return page;
                }
                case "Protocol Select":
                {
                    var page = new BallyPage { title = leaf };
                    if (session != null)
                    {
                        var p = session.Profile;
                        page.rows.Add(new BallyRow("Active profile", p != null ? p.Id : "—"));
                        page.rows.Add(new BallyRow("Paytable", p != null ? p.PaytableId : "—"));
                        page.rows.Add(new BallyRow("Min / max RTP", p != null ? p.MinimumRtp.ToString("0.###") + " / " + p.MaximumRtp.ToString("0.###") : "—"));
                        page.rows.Add(new BallyRow("Max spot / total bet", p != null ? p.MaximumSpotBet + " / " + p.MaximumTotalBet : "—"));
                        page.rows.Add(new BallyRow("Protocol source", "Local roulette session"));
                        if (ballyHelloCaptured)
                        {
                            page.rows.Add(new BallyRow("Board math revision", ballyHelloMathRevision.ToString()));
                            page.rows.Add(new BallyRow("Board capabilities", "0x" + ballyHelloCapabilities.ToString("X8")));
                        }
                    }
                    else page.rows.Add(new BallyRow("Protocol profile", "Local roulette session unavailable"));
                    page.note = "Current roulette protocol profile shown; changing SBox protocol selection awaits SBox API.";
                    return page;
                }
                case "Progressive Setup":
                {
                    var page = new BallyPage { title = leaf };
                    if (session != null)
                    {
                        page.rows.Add(new BallyRow("Double enabled", session.DoubleEnabled.ToString()));
                        page.rows.Add(new BallyRow("Double available", session.DoubleAvailable.ToString()));
                        page.rows.Add(new BallyRow("Double suit mode", session.DoubleSuitMode.ToString()));
                        page.rows.Add(new BallyRow("Double max rounds", session.DoubleMaximumRounds.ToString()));
                        page.rows.Add(new BallyRow("Base max win", session.BaseMaximumWin.ToString()));
                        page.rows.Add(new BallyRow("Double max win", session.DoubleMaximumWin.ToString()));
                        page.rows.Add(new BallyRow("Double rounds / stake", session.DoubleRounds + " / " + session.DoubleStake));
                        page.rows.Add(new BallyRow("In double / last card", session.InDoubleUp + " / " + session.LastDoubleCard));
                    }
                    else page.rows.Add(new BallyRow("Progressive settings", "Local roulette session unavailable"));
                    page.note = "Read-only progressive / double parameters from the active local session; SBox progressive setup edits await SBox API.";
                    return page;
                }
                case "Hard Meter Setup":
                {
                    var page = new BallyPage { title = leaf };
                    int valid = 0;
                    for (int i = 0; i < 40; i++) { ulong value; if (TryBallyMeter(i, out value)) valid++; }
                    page.rows.Add(new BallyRow("SBox 20509 slots", valid + " / 40 valid"));
                    page.rows.Add(new BallyRow("Local session ledger", session != null ? "Available" : "Unavailable"));
                    page.rows.Add(new BallyRow("Hard meter edit", "Pending SBox integration"));
                    page.note = "Read-only hard meter source status; editing SBox hard meter setup awaits SBox API.";
                    return page;
                }
                case "Device Setup":
                case "Voucher Data Setup":
                {
                    var page = BallyPendingPage(leaf, "Setup query: " + leaf);
                    object result = CabinetBallyInterfaces.SboxQuerySetup(leaf);
                    if (result != null) { page.rows.Clear(); page.rows.Add(new BallyRow("Result", result.ToString())); }
                    return page;
                }
                case "Out Of Service":
                {
                    var page = new BallyPage { title = "Out Of Service" };
                    bool oos = PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) == 1;
                    page.rows.Add(new BallyRow("Local state", oos ? "OUT OF SERVICE" : "In Service"));
                    page.rows.Add(new BallyRow("SBox state", "Pending SBox integration"));
                    if (oos)
                        page.rows.Add(new BallyRow("Local since", BallyLocalTimestamp("CabinetBally.OutOfServiceSinceTicks")));
                    page.rows.Add(new BallyRow("Last local change", BallyLocalTimestamp("CabinetBally.OutOfServiceChangedAtTicks")));
                    page.rows.Add(new BallyRow("Local changes", PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0).ToString()));
                    if (oos)
                        page.rows.Add(new BallyRow("Reason", PlayerPrefs.GetString("CabinetBally.OutOfServiceReason", "Operator")));
                    if (ballyConfirm == "oosSet") page.note = "Confirm local Out Of Service? SBox state is not changed.";
                    else if (ballyConfirm == "oosExit") page.note = "Confirm exit Out Of Service locally?";
                    else page.note = "Local out-of-service flag only; SBox interface awaiting integration.";
                    return page;
                }
                default:
                    return BallyPendingPage(leaf, leaf + " SBox interface");
            }
        }

        private List<BallyAction> BuildBallyActions(string path)
        {
            var list = new List<BallyAction>();
            string leaf = BallyLeafName(path);
            switch (leaf)
            {
                case "Master Accounting":
                case "Period Accounting":
                case "Game Master":
                case "Game Period":
                    list.Add(new BallyAction("Refresh", "blue-panel", () => DrawCabinetPage()));
                    break;
                case "Clear Period Accounting":
                    if (!BallyClearPeriodIsActive)
                    {
                        list.Add(new BallyAction("Clear Period", "red-120x60", () => { BallyClearPeriodEngine.Reset(); ballyClearPeriodResult = ""; ballyConfirm = "clearPeriod"; DrawCabinetPage(); }));
                    }
                    break;
                case "Video Diagnostics":
                    list.Add(new BallyAction("Next Pattern", "blue-panel", () => { ballyVideoPatternIndex = (ballyVideoPatternIndex + 1) % ballyVideoColors.Length; DrawCabinetPage(); }));
                    break;
                case "Sound Diagnostic":
                    list.Add(new BallyAction("Play Test Sound", "green-120x60", PlayBallyTestSound));
                    break;
                case "Sound Setup":
                    list.Add(new BallyAction("-", "blue-panel", () => AdjustBallyVolume(-1)));
                    list.Add(new BallyAction("+", "blue-panel", () => AdjustBallyVolume(1)));
                    break;
                case "Main Screen":
                case "ideck Screen":
                    list.Add(new BallyAction("Tap Target", "green-120x60", () => {
                        if (ballyTouchCount < 5) ballyTouchCount++;
                        CabinetBallyInterfaces.SboxCalibrateTouch(leaf == "ideck Screen" ? 1 : 0);
                        DrawCabinetPage();
                    }));
                    break;
                case "Out Of Service":
                    bool oos = PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) == 1;
                    if (ballyConfirm == "oosSet")
                    {
                        list.Add(new BallyAction("Confirm", "red-120x60", () => {
                            PlayerPrefs.SetInt("CabinetBally.OutOfService", 1);
                            PlayerPrefs.SetString("CabinetBally.OutOfServiceReason", "Operator");
                            long now = DateTime.UtcNow.Ticks;
                            PlayerPrefs.SetString("CabinetBally.OutOfServiceSinceTicks", now.ToString());
                            PlayerPrefs.SetString("CabinetBally.OutOfServiceChangedAtTicks", now.ToString());
                            PlayerPrefs.SetInt("CabinetBally.OutOfServiceChanges", PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0) + 1);
                            PlayerPrefs.Save();
                            CabinetBallyInterfaces.SboxSetOutOfService(true, "Operator");
                            ballyConfirm = "";
                            ballyNotice = "Local state: OUT OF SERVICE. SBox state pending integration.";
                            DrawCabinetPage();
                        }));
                        list.Add(new BallyAction("Cancel", "blue-panel", () => { ballyConfirm = ""; DrawCabinetPage(); }));
                    }
                    else if (ballyConfirm == "oosExit")
                    {
                        list.Add(new BallyAction("Confirm", "red-120x60", () => {
                            PlayerPrefs.SetInt("CabinetBally.OutOfService", 0);
                            PlayerPrefs.SetString("CabinetBally.OutOfServiceChangedAtTicks", DateTime.UtcNow.Ticks.ToString());
                            PlayerPrefs.SetInt("CabinetBally.OutOfServiceChanges", PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0) + 1);
                            PlayerPrefs.Save();
                            CabinetBallyInterfaces.SboxSetOutOfService(false, "");
                            ballyConfirm = "";
                            ballyNotice = "Local state: In Service. SBox state pending integration.";
                            DrawCabinetPage();
                        }));
                        list.Add(new BallyAction("Cancel", "blue-panel", () => { ballyConfirm = ""; DrawCabinetPage(); }));
                    }
                    else if (oos)
                        list.Add(new BallyAction("Exit OOS", "green-120x60", () => { ballyConfirm = "oosExit"; DrawCabinetPage(); }));
                    else
                        list.Add(new BallyAction("Set Out Of Service", "red-120x60", () => { ballyConfirm = "oosSet"; DrawCabinetPage(); }));
                    break;
                default:
                    list.Add(new BallyAction("Refresh", "blue-panel", () => DrawCabinetPage()));
                    break;
            }
            return list;
        }

        // ---------- Real data helpers (existing sources only; no new SBox command) ----------
        private void RecordBallyLocalError(string source, string message)
        {
            PlayerPrefs.SetString("CabinetBally.Errors.LastSource", source);
            PlayerPrefs.SetString("CabinetBally.Errors.LastMessage", message);
            PlayerPrefs.SetString("CabinetBally.Errors.LastAtTicks", DateTime.UtcNow.Ticks.ToString());
            PlayerPrefs.SetInt("CabinetBally.Errors.Count", PlayerPrefs.GetInt("CabinetBally.Errors.Count", 0) + 1);
            PlayerPrefs.Save();
        }

        private string BallyDeviceFingerprint()
        {
            string raw = SystemInfo.deviceUniqueIdentifier;
            if (string.IsNullOrEmpty(raw) || raw == "n/a") return "—";
            uint hash = 2166136261u;
            foreach (char c in raw)
            {
                hash ^= (byte)(c & 0xff);
                hash *= 16777619u;
            }
            return hash.ToString("X8");
        }

        private void RecordBallyLocalLogin(string method, int level)
        {
            BallyAppendEvent("Attendant Menu Entered", "Level " + level);
            PlayerPrefs.SetString("CabinetBally.Audit.LastLoginMethod", method);
            PlayerPrefs.SetString("CabinetBally.Audit.LastLoginAtTicks", DateTime.UtcNow.Ticks.ToString());
            PlayerPrefs.SetInt("CabinetBally.Audit.LastLoginLevel", level);
            PlayerPrefs.SetInt("CabinetBally.Audit.LoginCount", PlayerPrefs.GetInt("CabinetBally.Audit.LoginCount", 0) + 1);
            PlayerPrefs.Save();
        }

        private string BallyLocalTimestamp(string key)
        {
            long ticks;
            if (!long.TryParse(PlayerPrefs.GetString(key, ""), out ticks) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
                return "—";
            return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }

        private string ReportBaselineScope
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (useBoardSession) return pageScope;
#endif
                return BallyMeterStore.MachineScope;
            }
        }

        private bool TryBallyMeter(int index, out ulong value)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null) return ballyMeterState.TryGetMeter(index, Time.unscaledTime, out value);
            return TryCabinetMeter(index, out value);
#else
            value = 0;
            return false;
#endif
        }

        private string BallyMeterSourceStatus()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null)
            {
                var meter = pageShown.Find("cmd20509:primary");
                if (meter != null && !meter.BusinessValid)
                    return "20509 status " + meter.Data[0] + "  ·  " + meter.BusinessUnavailableReason;
            }
            return BallyCardMeterRules.DescribeStatus(ballyMeterState, Time.unscaledTime, BallySboxNativeLink());
#else
            return "20509 Android hardware only";
#endif
        }

        private bool TryBallyBoardState(out SBoxRouletteState state)
        {
            state = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null && !pageClearing)
                return SBoxRouletteState.TryDecode(CardWords(20105), out state);
            if (BoardFresh)
            {
                state = board.State;
                return true;
            }
#endif
            return false;
        }

        private void AddBallyHelloLimitRows(BallyPage page)
        {
            if (!ballyHelloCaptured)
            {
                if (session != null && session.Profile != null)
                {
                    var profile = session.Profile;
                    page.rows.Add(new BallyRow("Source", "Local roulette session profile"));
                    page.rows.Add(new BallyRow("Profile / paytable", profile.Id + " / " + profile.PaytableId));
                    page.rows.Add(new BallyRow("Maximum spot bet", profile.MaximumSpotBet.ToString()));
                    page.rows.Add(new BallyRow("Maximum total bet", profile.MaximumTotalBet.ToString()));
                    page.rows.Add(new BallyRow("Min / max RTP", profile.MinimumRtp.ToString("0.###") + " / " + profile.MaximumRtp.ToString("0.###")));
                    page.rows.Add(new BallyRow("Denominations", profile.Denominations != null ? string.Join(", ", profile.Denominations.Select(d => d.ToString()).ToArray()) : "—"));
                    page.rows.Add(new BallyRow("Current credit", session.Credit.ToString()));
                    page.rows.Add(new BallyRow("Current denomination", session.Denomination.ToString()));
                    page.rows.Add(new BallyRow("Current chip", session.Chip.ToString()));
                    page.rows.Add(new BallyRow("Current total bet", session.TotalBet.ToString()));
                }
                else
                {
                    page.rows.Add(new BallyRow("Board session", "SBox roulette hello unavailable"));
                }
                return;
            }
            page.rows.Add(new BallyRow("Maximum spot bet", ballyHelloMaximumSpotBet.ToString()));
            page.rows.Add(new BallyRow("Maximum total bet", ballyHelloMaximumTotalBet.ToString()));
            page.rows.Add(new BallyRow("Coin value", ballyHelloCoinValue.ToString()));
            page.rows.Add(new BallyRow("Math revision", ballyHelloMathRevision.ToString()));
            page.rows.Add(new BallyRow("Profile", ballyHelloProfile.ToString()));
            page.rows.Add(new BallyRow("Capabilities", "0x" + ballyHelloCapabilities.ToString("X8")));
            page.rows.Add(new BallyRow("Record count", ballyHelloRecordCount.ToString()));
            SBoxRouletteState state;
            if (TryBallyBoardState(out state))
            {
                string denom = state.DenominationIndex == 0
                    ? "base (" + ballyHelloCoinValue + ")"
                    : state.DenominationIndex + " (" + SBoxRouletteState.DenominationCents[state.DenominationIndex - 1] + " cents)";
                page.rows.Add(new BallyRow("Active denomination", denom));
                page.rows.Add(new BallyRow("Credit / available", state.Credit + " / " + state.AvailableCredits));
                page.rows.Add(new BallyRow("Current total bet", state.TotalBet.ToString()));
            }
            else
            {
                page.rows.Add(new BallyRow("Current state", "Board state unavailable"));
            }
        }

        private void AddBallyGameDiagnostics(BallyPage page)
        {
            SBoxRouletteState s;
            if (!TryBallyBoardState(out s))
            {
                if (session != null)
                {
                    page.rows.Add(new BallyRow("Source", "Local roulette session (SBox board offline)"));
                    page.rows.Add(new BallyRow("Profile / paytable", session.Profile != null ? session.Profile.Id + " / " + session.Profile.PaytableId : "—"));
                    page.rows.Add(new BallyRow("Credit / denomination", session.Credit + " / " + session.Denomination));
                    page.rows.Add(new BallyRow("Wagered / returned", session.Wagered + " / " + session.Returned));
                    page.rows.Add(new BallyRow("Rounds / wins", session.Rounds + " / " + session.Wins));
                    page.rows.Add(new BallyRow("Chip / total bet", session.Chip + " / " + session.TotalBet));
                    page.rows.Add(new BallyRow("Can undo", session.CanUndo.ToString()));
                    page.rows.Add(new BallyRow("Spin pending / result", session.SpinPending + " / " + session.ResultPhase));
                    page.rows.Add(new BallyRow("Pending pocket", session.SpinPending ? session.PendingPocket.ToString() : "—"));
                    var last = session.LastResult;
                    page.rows.Add(new BallyRow("Last result", last != null ? "pocket " + last.Pocket + " / wager " + last.Wager + " / returned " + last.Returned : "No recorded result"));
                    page.rows.Add(new BallyRow("Double", "enabled " + session.DoubleEnabled + " / available " + session.DoubleAvailable + " / in double " + session.InDoubleUp));
                    page.rows.Add(new BallyRow("Double rounds / stake", session.DoubleRounds + " / " + session.DoubleStake));
                    page.rows.Add(new BallyRow("Base / double max win", session.BaseMaximumWin + " / " + session.DoubleMaximumWin));
                    page.rows.Add(new BallyRow("Last double card", session.LastDoubleCard.ToString()));
                    return;
                }
                page.rows.Add(new BallyRow("Board session", "Unavailable on this platform or board offline"));
                return;
            }
            page.rows.Add(new BallyRow("Ready / status", s.Ready + " / " + s.Status));
            page.rows.Add(new BallyRow("Phase", s.Phase.ToString()));
            page.rows.Add(new BallyRow("Profile / math", s.Profile + " / " + (ballyHelloCaptured ? ballyHelloMathRevision.ToString() : "—")));
            page.rows.Add(new BallyRow("Revision", s.Revision.ToString()));
            page.rows.Add(new BallyRow("Credit / available", s.Credit + " / " + s.AvailableCredits));
            page.rows.Add(new BallyRow("Rounds / wins / double", s.Rounds + " / " + s.WinningRounds + " / " + s.DoubleRounds));
            page.rows.Add(new BallyRow("Wager / total bet", s.Wager + " / " + s.TotalBet));
            page.rows.Add(new BallyRow("Returns base / final", s.BaseReturn + " / " + s.FinalReturn));
            page.rows.Add(new BallyRow("Unpaid win", s.UnpaidWin.ToString()));
            page.rows.Add(new BallyRow("Winning pocket / suit", s.Pocket + " / " + s.Suit));
            page.rows.Add(new BallyRow("Win category", s.WinCategory.ToString()));
            page.rows.Add(new BallyRow("Active bets / can undo", (s.Bets != null ? s.Bets.Count : 0) + " / " + s.CanUndo));
            page.rows.Add(new BallyRow("Double", "can " + s.CanDouble + " / matched " + s.DoubleMatched));
            page.rows.Add(new BallyRow("Feature", "kind " + s.FeatureKind + " / prepared " + s.FeaturePrepared));
        }

        private void AddBallyLocalPrizeRows(BallyPage page, bool period)
        {
            page.rows.Add(new BallyRow("Source", "Local roulette session ledger"));
            BallyMeasuredValue wins = BallyLocalValueMeasured("wins", session.Wins, period);
            BallyMeasuredValue returned = BallyLocalValueMeasured("returned", session.Returned, period);
            BallyMeasuredValue wagered = BallyLocalValueMeasured("wagered", session.Wagered, period);
            BallyMeasuredValue rounds = BallyLocalValueMeasured("rounds", session.Rounds, period);
            page.rows.Add(new BallyRow("Winning Games", BallyAccountingRules.Format(wins)));
            page.rows.Add(new BallyRow("Money Returned", BallyAccountingRules.Format(returned)));
            page.rows.Add(new BallyRow("Money Wagered", BallyAccountingRules.Format(wagered)));
            page.rows.Add(new BallyRow("Prize Rate", wins.Available && rounds.Available && rounds.value > 0
                ? ((double)wins.value / rounds.value).ToString("0.0%") : "—"));
            page.rows.Add(new BallyRow("Average Return / Win", wins.Available && returned.Available && wins.value > 0
                ? ((double)returned.value / wins.value).ToString("0.00") : "—"));
            page.rows.Add(new BallyRow("Double Rounds", BallyAccountingRules.Format(BallyLocalValueMeasured("doubleRounds", session.DoubleRounds, period))));
            page.rows.Add(new BallyRow("Current Total Bet", session.TotalBet.ToString()));
            page.rows.Add(new BallyRow("Denomination / Chip", session.Denomination + " / " + session.Chip));
        }

        private void AddBallyLocalProtocolRows(BallyPage page)
        {
            var profile = session.Profile;
            page.rows.Add(new BallyRow("Source", "Local roulette session (SBox protocol meters unavailable)"));
            page.rows.Add(new BallyRow("Profile ID", profile != null ? profile.Id : "—"));
            page.rows.Add(new BallyRow("Paytable ID", profile != null ? profile.PaytableId : "—"));
            page.rows.Add(new BallyRow("Min / max RTP", profile != null ? profile.MinimumRtp.ToString("0.###") + " / " + profile.MaximumRtp.ToString("0.###") : "—"));
            page.rows.Add(new BallyRow("Max spot / total bet", profile != null ? profile.MaximumSpotBet + " / " + profile.MaximumTotalBet : "—"));
            page.rows.Add(new BallyRow("Denomination / Chip", session.Denomination + " / " + session.Chip));
            page.rows.Add(new BallyRow("Credit / Total bet", session.Credit + " / " + session.TotalBet));
            page.rows.Add(new BallyRow("Rounds / Wins", session.Rounds + " / " + session.Wins));
            page.rows.Add(new BallyRow("Wagered / Returned", session.Wagered + " / " + session.Returned));
            page.rows.Add(new BallyRow("Spin pending / Result", session.SpinPending + " / " + session.ResultPhase));
            page.rows.Add(new BallyRow("Double available / active", session.DoubleAvailable + " / " + session.InDoubleUp));
#if UNITY_ANDROID && !UNITY_EDITOR
            page.rows.Add(new BallyRow("Session level", cabinetLevel > 0 ? "Level " + cabinetLevel : "Not logged in"));
#else
            page.rows.Add(new BallyRow("Session level", "Editor preview"));
#endif
        }

        private void AddBallyGameSetupRows(BallyPage page)
        {
            if (session == null || session.Profile == null)
            {
                page.rows.Add(new BallyRow("Game profile", "Local roulette session profile unavailable"));
                return;
            }
            var profile = session.Profile;
            page.rows.Add(new BallyRow("Profile / paytable", profile.Id + " / " + profile.PaytableId));
            page.rows.Add(new BallyRow("Min / max RTP", profile.MinimumRtp.ToString("0.###") + " / " + profile.MaximumRtp.ToString("0.###")));
            page.rows.Add(new BallyRow("Max spot / total bet", profile.MaximumSpotBet + " / " + profile.MaximumTotalBet));
            page.rows.Add(new BallyRow("Denomination levels", profile.Denominations != null ? profile.Denominations.Length.ToString() : "—"));
            page.rows.Add(new BallyRow("Current denomination", session.Denomination.ToString()));
            page.rows.Add(new BallyRow("Current chip", session.Chip.ToString()));
            page.rows.Add(new BallyRow("Double enabled", session.DoubleEnabled.ToString()));
            page.rows.Add(new BallyRow("Double max rounds", session.DoubleMaximumRounds.ToString()));
            page.rows.Add(new BallyRow("Base / double max win", session.BaseMaximumWin + " / " + session.DoubleMaximumWin));
            page.rows.Add(new BallyRow("Double suit mode", session.DoubleSuitMode.ToString()));
        }

        private ulong? ReadMachineSlot(int index, bool period, BallyMeterStore.BaselineBatch batch)
        {
            ulong current;
            if (!TryBallyMeter(index, out current)) return null;
            var record = batch != null && batch.found
                ? batch.Find(BallyMeterStore.MeterBaselineSource, "meter." + index) : null;
            ulong? baseline = record != null && record.valid && record.rawValueParsed
                ? (ulong?)record.rawValueU64 : null;
            return BallyAccountingRules.Meter(current, period, baseline);
        }

        private BallyMachineMeters ReadBallyMachineMeters(bool period)
        {
            var batch = period ? BallyMeterStore.GetLatestBaseline(
                BallyMeterStore.MeterBaselineSource, ReportBaselineScope) : null;
            return new BallyMachineMeters {
                CoinIn = ReadMachineSlot(0, period, batch),
                CoinOut = ReadMachineSlot(1, period, batch),
                Games = ReadMachineSlot(5, period, batch),
                Bills = ReadMachineSlot(7, period, batch)
            };
        }

        private void AddBallyBoardRows(BallyPage page, bool period)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            bool valid = BoardFresh;
            if (valid)
            {
                var s = board.State;
                AddBallyBoardValue(page, "Credit", "credit", s.Credit, false);
                AddBallyBoardValue(page, "Rounds", "rounds", s.Rounds, period);
                AddBallyBoardValue(page, "Winning rounds", "winningRounds", s.WinningRounds, period);
                AddBallyBoardValue(page, "Round wager", "wager", s.Wager, false);
                page.rows.Add(new BallyRow("Winning number", s.Pocket.ToString()));
                AddBallyBoardValue(page, "Round base return", "baseReturn", s.BaseReturn, false);
                AddBallyBoardValue(page, "Current unpaid win", "unpaidWin", s.UnpaidWin, false);
                AddBallyBoardValue(page, "Round final return", "finalReturn", s.FinalReturn, false);
                AddBallyBoardValue(page, "Double rounds", "doubleRounds", s.DoubleRounds, period);
                return;
            }
#endif
            if (session != null)
            {
                page.rows.Add(new BallyRow("Source", "Local roulette session ledger"));
                AddBallyLocalValue(page, "Credit", "credit", session.Credit, false);
                AddBallyLocalValue(page, "Rounds", "rounds", session.Rounds, period);
                AddBallyLocalValue(page, "Wins", "wins", session.Wins, period);
                AddBallyLocalValue(page, "Wagered", "wagered", session.Wagered, period);
                AddBallyLocalValue(page, "Returned", "returned", session.Returned, period);
                AddBallyLocalValue(page, "Total bet", "totalBet", session.TotalBet, false);
                AddBallyLocalValue(page, "Double rounds", "doubleRounds", session.DoubleRounds, period);
                page.rows.Add(new BallyRow("Denomination / chip", session.Denomination + " / " + session.Chip));
                return;
            }
            page.rows.Add(new BallyRow("Board state", "SBox board and local session unavailable"));
        }

        private void AddBallyLocalValue(BallyPage page, string label, string key, long current, bool period)
        {
            page.rows.Add(new BallyRow(label, BallyAccountingRules.Format(BallyLocalValueMeasured(key, current, period))));
        }

        private long BallyLocalValue(string key, long current, bool period)
        {
            BallyMeasuredValue value = BallyLocalValueMeasured(key, current, period);
            return value.Available ? value.value : 0;
        }

        private BallyMeasuredValue BallyLocalValueMeasured(string key, long current, bool period)
        {
            if (!period) return BallyAccountingRules.Master(current, true);
            BallyMeterStore.BaselineRecord record = BallyLatestBaselineRecord(
                BallyMeterStore.SessionBaselineSource, key);
            bool has = record != null;
            bool valid = has && record.valid && record.rawValueParsed &&
                record.rawValueU64 <= (ulong)long.MaxValue;
            long baseline = valid ? (long)record.rawValueU64 : 0L;
            return BallyAccountingRules.Period(current, valid ? baseline : 0, has, valid, true);
        }

        private BallyMeasuredValue BallyLocalMoneyCentsMeasured(string key, long currentCents, bool period)
        {
            if (!period) return BallyAccountingRules.Master(currentCents, true);
            BallyMeterStore.BaselineRecord record = BallyLatestBaselineRecord(
                BallyMeterStore.SessionBaselineSource, key + "Cents");
            bool has = record != null;
            bool valid = has && record.valid && record.rawValueParsed &&
                record.rawValueU64 <= (ulong)long.MaxValue;
            long baseline = valid ? (long)record.rawValueU64 : 0L;
            return BallyAccountingRules.Period(currentCents, valid ? baseline : 0, has, valid, true);
        }

        // The newest baseline batch for the source is authoritative. Missing or
        // corrupt entries never fall back to older batches or PlayerPrefs.
        private static BallyMeterStore.BaselineRecord BallyLatestBaselineRecord(string source, string field)
        {
            BallyMeterStore.BaselineBatch batch = BallyMeterStore.GetLatestBaseline(
                source, BallyMeterStore.MachineScope);
            return batch.found ? batch.Find(source, field) : null;
        }

        private void AddBallyBoardValue(BallyPage page, string label, string key, uint current, bool period)
        {
            string display = current.ToString(CultureInfo.InvariantCulture);
            if (period)
            {
                BallyMeterStore.BaselineRecord record = BallyLatestBaselineRecord(
                    BallyMeterStore.BoardBaselineSource, key);
                bool has = record != null;
                bool valid = has && record.valid && record.rawValueParsed &&
                    record.rawValueU64 <= (ulong)uint.MaxValue;
                long baseline = valid ? (long)record.rawValueU64 : 0L;
                display = BallyAccountingRules.Format(BallyAccountingRules.Period(
                    current, baseline, has, valid, true));
            }
            page.rows.Add(new BallyRow(label, display));
        }

        // Clear Period scope follows configuration (hardware mode versus local /
        // skipped hardware), never live link status. A disconnected configured
        // source fails the clear instead of silently shrinking the scope.
        private BallyClearPeriodSource BallyClearPeriodConfiguredSources()
        {
            BallyClearPeriodSource required = BallyClearPeriodSource.Session;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!global::SBoxDevSkip.Enabled)
            {
                required |= BallyClearPeriodSource.Meter20509 |
                    BallyClearPeriodSource.Account20016 | BallyClearPeriodSource.Board;
                // The board-only engine has no local session counters to baseline.
                if (useBoardSession) required &= ~BallyClearPeriodSource.Session;
            }
#endif
            return required;
        }

        private BallyClearPeriodController BallyClearPeriodEngine
        {
            get
            {
                if (ballyClearPeriodController == null)
                {
#if UNITY_ANDROID && !UNITY_EDITOR
                    ballyClearPeriodController = new BallyClearPeriodController(
                        BallyClearPeriodSendReadRequest, BallyClearPeriodCommit);
#else
                    // The editor/preview has no hardware read channels, so the
                    // local-only transaction does not need a wait window.
                    ballyClearPeriodController = new BallyClearPeriodController(
                        BallyClearPeriodSendReadRequest, BallyClearPeriodCommit, 5f, 0f, 0f);
#endif
                }
                return ballyClearPeriodController;
            }
        }

        private bool BallyClearPeriodIsActive
        {
            get { return ballyClearPeriodController != null && ballyClearPeriodController.IsActive; }
        }

        private BallyClearPeriodPhase BallyClearPeriodCurrentPhase
        {
            get
            {
                return ballyClearPeriodController == null
                    ? BallyClearPeriodPhase.Idle : ballyClearPeriodController.Phase;
            }
        }

        private string BallyClearPeriodMessage
        {
            get
            {
                return ballyClearPeriodController == null
                    ? "" : (ballyClearPeriodController.Message ?? "");
            }
        }

        private bool BallyClearPeriodSendReadRequest(int command)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return CabinetClearPeriodSendReadRequest(command);
#else
            return false;
#endif
        }

        private void BallyClearPeriodNotifyReply(int command, int source, int target, int[] data)
        {
            if (ballyClearPeriodController == null || !ballyClearPeriodController.IsActive) return;
            float now = Time.unscaledTime;
            ballyClearPeriodController.NotifyReply(command, source, target, data, now, now);
        }

        private void BallyClearPeriodBegin()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (useBoardSession) { BeginReportClear(); return; }
#endif
            BallyClearPeriodController engine = BallyClearPeriodEngine;
            if (engine.IsActive) return;
            float now = Time.unscaledTime;
            bool meterPending = false, accountPending = false;
            float meterSentAt = 0f, accountSentAt = 0f;
#if UNITY_ANDROID && !UNITY_EDITOR
            meterPending = meterQueryPending;
            meterSentAt = lastMeterRequestAt;
            accountPending = localAccountingPending;
            accountSentAt = localAccountingRequestedAt;
#endif
            ballyClearPeriodResult = "";
            engine.Begin(BallyClearPeriodConfiguredSources(), now,
                meterPending, meterSentAt, accountPending, accountSentAt);
            ballyClearPeriodLastPhase = engine.Phase;
#if !UNITY_ANDROID || UNITY_EDITOR
            engine.Tick(now);
            ballyClearPeriodLastPhase = engine.Phase;
#endif
            DrawCabinetPage();
        }

        private void ServiceBallyClearPeriod()
        {
            if (ballyClearPeriodController == null) return;
            bool onClearPage = CabinetMenuActive &&
                cabinetPath == "/Accounting/Clear Period Accounting";
            if (ballyClearPeriodController.IsActive && onClearPage)
                ballyClearPeriodController.Tick(Time.unscaledTime);
            else if (ballyClearPeriodController.IsActive && !onClearPage)
                ballyClearPeriodController.Cancel("Clear Period cancelled: left Clear Period page");
            BallyClearPeriodPhase phase = ballyClearPeriodController.Phase;
            if (phase != ballyClearPeriodLastPhase)
            {
                ballyClearPeriodLastPhase = phase;
                if (onClearPage) DrawCabinetPage();
            }
        }

        private void BallyClearPeriodCancelIfActive(string reason)
        {
            if (ballyClearPeriodController == null) return;
            if (ballyClearPeriodController.Cancel(reason))
                ballyClearPeriodLastPhase = ballyClearPeriodController.Phase;
        }

        // Builds the complete baseline snapshot and commits it together with the
        // local PeriodBill clear and the Clear Period audit row in one SQLite
        // transaction. Any failure rolls everything back and returns the reason.
        private string BallyClearPeriodCommit(BallyClearPeriodSnapshot snapshot)
        {
            var entries = new List<BallyMeterStore.BaselineEntry>();
            if ((snapshot.required & BallyClearPeriodSource.Session) != 0)
            {
                if (session == null)
                    return "Clear Period failed: local roulette session ledger is unavailable";
                long[] values =
                {
                    session.Credit, session.Rounds, session.Wins, session.Wagered,
                    session.Returned, session.WageredCents, session.ReturnedCents, session.DoubleRounds
                };
                string[] fields =
                {
                    "credit", "rounds", "wins", "wagered", "returned",
                    "wageredCents", "returnedCents", "doubleRounds"
                };
                for (int i = 0; i < fields.Length; ++i)
                {
                    if (values[i] < 0)
                        return "Clear Period failed: local session counter " + fields[i] + " is negative";
                    entries.Add(new BallyMeterStore.BaselineEntry(
                        BallyMeterStore.SessionBaselineSource, fields[i], (ulong)values[i], true));
                }
            }
            if ((snapshot.required & BallyClearPeriodSource.Meter20509) != 0)
            {
                ulong[] values;
                if (!BallyClearPeriodRules.TryParseMeterValues(snapshot.meterData, out values))
                    return "Clear Period failed: 20509 snapshot is incomplete or invalid";
                for (int i = 0; i < values.Length; ++i)
                    entries.Add(new BallyMeterStore.BaselineEntry(
                        BallyMeterStore.MeterBaselineSource, "meter." + i, values[i], true));
            }
            if ((snapshot.required & BallyClearPeriodSource.Account20016) != 0)
            {
                ulong[] totals;
                if (!BallyClearPeriodRules.TryParseAccountTotals(snapshot.accountData, out totals))
                    return "Clear Period failed: 20016 snapshot is incomplete or invalid";
                string[] fields = { "coinIn", "coinOut", "scoreIn", "scoreOut", "bets", "wins" };
                for (int i = 0; i < fields.Length; ++i)
                    entries.Add(new BallyMeterStore.BaselineEntry(
                        BallyMeterStore.AccountBaselineSource, fields[i], totals[i], true));
            }
            if ((snapshot.required & BallyClearPeriodSource.Board) != 0)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                SBoxRouletteState state;
                if (!TryBallyBoardState(out state) || state == null || board.Busy || cabinetIntent != null ||
                    !state.Ready || state.Status != 0)
                    return "Clear Period failed: board state is unavailable or not ready";
                ulong[] values =
                {
                    state.Rounds, state.WinningRounds, state.DoubleRounds
                };
                string[] fields =
                {
                    "rounds", "winningRounds", "doubleRounds"
                };
                for (int i = 0; i < fields.Length; ++i)
                    entries.Add(new BallyMeterStore.BaselineEntry(
                        BallyMeterStore.BoardBaselineSource, fields[i], values[i], true));
#else
                return "Clear Period failed: board source is not configured on this platform";
#endif
            }

            if (entries.Count == 0)
                return "Clear Period failed: no baseline entries were prepared";
            if (!BallyMeterStore.Available)
                return "Clear Period failed: database unavailable (" + BallyMeterStore.Status + ")";

            string baselineScope = BallyMeterStore.MachineScope;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (useBoardSession)
            {
                if (!pageClearing || string.IsNullOrEmpty(pageScope)) return "Missing card scope";
                baselineScope = pageScope;
            }
#endif
            string batchId = BallyMeterStore.NewBaselineBatchId();
            long savedVersion = 0L;
            string detail = "";
            long nowTicks = DateTime.UtcNow.Ticks;
            bool committed = BallyMeterStore.ExecuteInTransaction(() =>
            {
                long version;
                if (!BallyMeterStore.SaveBaselineBatchInTransaction(
                    baselineScope, batchId, entries, nowTicks, out version))
                    return false;
                if (!BallyMeterStore.ClearBillPeriodInTransaction(baselineScope))
                    return false;
                detail = "scope=" + baselineScope +
                    ";sources=" + BallyClearPeriodRules.DescribeSources(snapshot.required) +
                    ";batch=" + batchId + ";version=" + version;
                if (!BallyMeterStore.AddTransactionInTransaction(
                    "Clear Period", "Complete", 0L, detail))
                    return false;
                savedVersion = version;
                return true;
            });
            if (!committed)
            {
                ballyClearPeriodResult = "Clear Period failed; previous baseline and PeriodBill kept · " +
                    BallyMeterStore.Status;
                return ballyClearPeriodResult;
            }
            ballyClearPeriodResult = "Clear Period committed · batch " + batchId +
                " · version " + savedVersion + " · " +
                BallyClearPeriodRules.DescribeSources(snapshot.required);
            return null;
        }

        private void AdjustBallyVolume(int delta)
        {
            cabinetMasterVolume = Mathf.Clamp(CabinetVolumeLevel() + delta, 1, 10);
            PlayerPrefs.SetInt("CabinetMasterVolume", cabinetMasterVolume);
            PlayerPrefs.Save();
            ApplyPcPlayerVolume();
            DrawCabinetPage();
        }

        private const string BallyPlayerVolumeDisabledKey = "CabinetBally.PlayerVolumeDisabled";

        private bool BallyPlayerVolumeDisabled()
        {
            return PlayerPrefs.GetInt(BallyPlayerVolumeDisabledKey, 0) == 1;
        }

        private void SetBallyPlayerVolumeDisabled(bool disabled)
        {
            PlayerPrefs.SetInt(BallyPlayerVolumeDisabledKey, disabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void PlayBallyTestSound()
        {
            var sound = Resources.Load<AudioClip>(CabinetResource + "test-sound");
            if (sound != null && audioSource != null) audioSource.PlayOneShot(sound);
            ballyNotice = sound == null ? "Test sound resource unavailable."
                        : audioSource == null ? "Audio source unavailable."
                        : "Played test sound.";
            DrawCabinetPage();
        }

        // Bally cascade: column 0 is always the root menu (Accounting, Diagnostics...),
        // column 1 lists children of the first category, column 2 children of the next,
        // and so on. Every column is a live button column; clicking an item in any
        // column navigates from that level (paths are absolute).
        private void DrawBallyCascade()
        {
            string[] levels = cabinetPath.Split(new[] {'/'}, StringSplitOptions.RemoveEmptyEntries);
            int capacity = Mathf.Max(1, Mathf.FloorToInt((cabinetScreen.rect.height - 61) / 60) + 1);
            int column = 0;
            string parent = "";
            for (int depth = 0; ; depth++)
            {
                var nodes = cabinetNodes.Values.Where(n => MenuParent(n.path) == parent).ToList();
                int expanded;
                cabinetMore.TryGetValue(parent, out expanded);
                for (int group = 0; group <= expanded; group++, column++)
                {
                    float x = 5 + 120 * column;
                    foreach (var item in nodes.Skip(group * capacity).Take(capacity).Select((node, row) => new { node, row }))
                    {
                        string target = item.node.path;
                        if (IsBallyNoopPath(target) && !BallyHistoryLeafRestored(target))
                            CabinetButton(new Rect(x, 1 + 60 * item.row, 120, 60), item.node.title, item.node.image, () => { });
                        else
                            CabinetButton(new Rect(x, 1 + 60 * item.row, 120, 60), item.node.title, item.node.image, () => OpenCabinetPath(target));
                    }
                    if ((group + 1) * capacity < nodes.Count)
                    {
                        string branch = parent;
                        int next = group + 1;
                        CabinetButton(new Rect(x, 1 + 60 * capacity, 120, 60), "More", "gold-120x60", () =>
                        {
                            cabinetMore[branch] = next;
                            OpenCabinetPath(cabinetPath);
                        });
                    }
                }
                if (depth >= levels.Length) break;
                parent += "/" + levels[depth];
            }
        }

    }
}
