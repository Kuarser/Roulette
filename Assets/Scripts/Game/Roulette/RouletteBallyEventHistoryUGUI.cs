using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    // Full-screen Bally History list pages for Event History and Game Event
    // History. They replace the generic BallyPage text list so the blue list
    // panel, centered title, timestamp/event/detail rows and yellow/red
    // footer buttons match the reference screenshots.
    public sealed partial class RouletteGame
    {
        private sealed class BallyEventRow
        {
            public long ticks;
            public string timestamp, label, detail;
        }

        private int ballyEventPage;
        private static Texture2D ballyEventBackgroundTexture;
        private Canvas ballyForeignOverlayCanvas;
        private bool ballyForeignOverlayHidden;
#if UNITY_EDITOR
        private readonly List<Camera> ballyForeignOverlayCameras = new List<Camera>();
#endif

        private static bool BallyHistoryLeafRestored(string path)
        {
            return path == "/History/Card History" ||
                path == "/History/Take 'n Play History" ||
                path == "/History/Certificate History" ||
                path == "/History/Forensic Capture History" ||
                path == "/History/PrizeSaver History" ||
                path == "/History/Scheduler History" ||
                path == "/Setup/Comm Setup/Ip Setup" ||
                path == "/Setup/Machine Setup/Coin Acceptor Setup" ||
                path == "/Setup/Comm Setup/DHCP Extension Setup" ||
                path == "/Setup/Machine Setup/Power Save" ||
                path == "/Diagnostics/RNG" ||
                path == "/Setup/Comm Setup/BNG Setup" ||
                path == "/Setup/Comm Setup/Certificate Setup" ||
                path == "/Setup/Take 'n Play Setup" ||
                path == "/Diagnostics/Memory Diagnostics" ||
                path == "/Diagnostics/Com Port Diagnostics" ||
                path == "/Diagnostics/License Management" ||
                path == "/Diagnostics/Export Data";
        }
        private const string BallyEventLogKey = "CabinetBally.EventLog.v1";
        private const int BallyEventLogMax = 80;

        private void HideBallyForeignOverlay()
        {
            if (ballyForeignOverlayHidden) return;
            ballyForeignOverlayCanvas = null;
            foreach (Canvas canvas in UnityEngine.Object.FindObjectsOfType<Canvas>(true))
            {
                if (canvas == null || !canvas.gameObject.activeInHierarchy ||
                    canvas.name != "macInfo(Clone)") continue;
                ballyForeignOverlayCanvas = canvas;
#if UNITY_EDITOR
                // DoubleScreenControll(Clone) owns MyTouchComponent and is parented
                // under macInfo(Clone). Deactivating the root would also disable
                // editor mouse forwarding and RightAlt display switching; hide
                // only the overlay's rendering while the cabinet menu is open.
                ballyForeignOverlayCameras.Clear();
                foreach (Camera camera in canvas.GetComponentsInChildren<Camera>(true))
                {
                    if (!camera.enabled) continue;
                    camera.enabled = false;
                    ballyForeignOverlayCameras.Add(camera);
                }
                canvas.enabled = false;
#else
                canvas.gameObject.SetActive(false);
#endif
                ballyForeignOverlayHidden = true;
                return;
            }
        }

        private void RestoreBallyForeignOverlay()
        {
            if (ballyForeignOverlayHidden && ballyForeignOverlayCanvas != null)
            {
#if UNITY_EDITOR
                ballyForeignOverlayCanvas.enabled = true;
                foreach (Camera camera in ballyForeignOverlayCameras)
                    if (camera != null) camera.enabled = true;
                ballyForeignOverlayCameras.Clear();
#else
                ballyForeignOverlayCanvas.gameObject.SetActive(true);
#endif
            }
            ballyForeignOverlayCanvas = null;
            ballyForeignOverlayHidden = false;
        }

        private static void BallyAppendEvent(string label, string detail)
        {
            label = (label ?? "").Replace("|", "/").Replace("\n", " ").Replace("\r", "");
            detail = (detail ?? "").Replace("|", "/").Replace("\n", " ").Replace("\r", "");
            List<string> lines = new List<string>();
            string raw = PlayerPrefs.GetString(BallyEventLogKey, "");
            if (!string.IsNullOrEmpty(raw))
            {
                string[] existing = raw.Split('\n');
                for (int i = 0; i < existing.Length; ++i)
                    if (!string.IsNullOrEmpty(existing[i])) lines.Add(existing[i]);
            }
            lines.Add(DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) +
                "|" + label + "|" + detail);
            if (lines.Count > BallyEventLogMax)
                lines.RemoveRange(0, lines.Count - BallyEventLogMax);
            PlayerPrefs.SetString(BallyEventLogKey, string.Join("\n", lines.ToArray()));
            PlayerPrefs.Save();
        }

        private static List<BallyEventRow> BallyReadEventLog()
        {
            List<BallyEventRow> rows = new List<BallyEventRow>();
            string raw = PlayerPrefs.GetString(BallyEventLogKey, "");
            if (string.IsNullOrEmpty(raw)) return rows;
            string[] lines = raw.Split('\n');
            for (int i = 0; i < lines.Length; ++i)
            {
                string[] parts = lines[i].Split('|');
                long ticks;
                if (parts.Length < 3 ||
                    !long.TryParse(parts[0], NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out ticks) ||
                    ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
                    continue;
                rows.Add(new BallyEventRow {
                    ticks = ticks, label = parts[1], detail = parts[2]
                });
            }
            return rows;
        }

        private void BallyLogMenuTransition(string previousPath, string nextPath)
        {
            if (string.IsNullOrEmpty(nextPath) || previousPath == nextPath) return;
            bool previousHistory = !string.IsNullOrEmpty(previousPath) &&
                previousPath.StartsWith("/History/", StringComparison.Ordinal);
            bool nextHistory = nextPath.StartsWith("/History/", StringComparison.Ordinal);
            bool previousSetup = !string.IsNullOrEmpty(previousPath) &&
                previousPath.StartsWith("/Setup/", StringComparison.Ordinal);
            bool nextSetup = nextPath.StartsWith("/Setup/", StringComparison.Ordinal);
            if (nextHistory)
                BallyAppendEvent(BallyLeafName(nextPath) + " Entered", "");
            if (previousHistory && nextPath == "/History")
                BallyAppendEvent(BallyLeafName(previousPath) + " Exited", "");
            if (nextSetup) BallyAppendEvent("Setup Menu Entered", "");
            else if (previousSetup) BallyAppendEvent("Setup Menu Exited", "");
        }

        private static Texture2D BallyEventBackgroundTexture()
        {
            if (ballyEventBackgroundTexture != null) return ballyEventBackgroundTexture;
            Texture2D texture = new Texture2D(1, 128, TextureFormat.RGBA32, false);
            texture.name = "Bally event history gradient";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Color top = new Color32(143, 145, 181, 255);
            Color mid = new Color32(73, 77, 126, 255);
            Color bottom = new Color32(12, 14, 32, 255);
            for (int y = 0; y < 128; ++y)
            {
                float t = y / 127f;
                Color c = t < 0.48f ? Color.Lerp(bottom, mid, t / 0.48f) :
                    Color.Lerp(mid, top, (t - 0.48f) / 0.52f);
                texture.SetPixel(0, y, c);
            }
            texture.Apply(false, true);
            ballyEventBackgroundTexture = texture;
            return texture;
        }

        private static long BallyEventReadTicks(string key)
        {
            long ticks;
            return long.TryParse(PlayerPrefs.GetString(key, ""), out ticks) &&
                ticks > 0 && ticks <= DateTime.MaxValue.Ticks ? ticks : 0;
        }

        private List<BallyEventRow> CollectBallyEventRows(bool gameEvents)
        {
            List<BallyEventRow> rows = new List<BallyEventRow>();
            if (recordedRoundPages != null)
            {
                for (int i = 0; i < recordedRoundPages.Count; ++i)
                {
                    RecordedRound round = recordedRoundPages[i];
                    if (round == null || !round.present) continue;
                    long endTicks = round.gameEndedAtUtcTicks > 0
                        ? round.gameEndedAtUtcTicks : round.gameStartedAtUtcTicks;
                    string outcome = "Pocket " + round.pocket +
                        (round.returned > 0 ? " WIN" : " NO WIN") +
                        "  Wager " + round.wager + "  Returned " + round.returned;
                    if (round.gameStartedAtUtcTicks > 0)
                    {
                        rows.Add(new BallyEventRow {
                            ticks = round.gameStartedAtUtcTicks,
                            label = gameEvents ? "Game Play Started" : "Start of Game"
                        });
                    }
                    if (endTicks > 0)
                    {
                        long endingCash = checked(round.creditAfter * round.denomination +
                            round.moneyRemainderCents);
                        rows.Add(new BallyEventRow {
                            ticks = endTicks,
                            label = gameEvents ? "Game Play Completed" : "End of Game",
                            detail = gameEvents ? outcome :
                                "Cash = " + BallyHistoryMoney(endingCash, true) + "  " + outcome
                        });
                    }
                    else
                    {
                        rows.Add(new BallyEventRow {
                            ticks = 0,
                            label = gameEvents ? "Spin " + (i + 1) : "Game " + (i + 1),
                            detail = outcome
                        });
                    }
                    if (gameEvents)
                    {
                        rows.Add(new BallyEventRow {
                            ticks = endTicks > 0 ? endTicks : 0,
                            label = "Spin " + (i + 1),
                            detail = outcome
                        });
                        if (round.hasDoubleUp && round.doubleUp != null)
                        {
                            int steps = round.doubleUp.steps != null ? round.doubleUp.steps.Length : 0;
                            long doubleTicks = endTicks > 0 && endTicks < long.MaxValue ? endTicks + 1 : endTicks;
                            rows.Add(new BallyEventRow {
                                ticks = doubleTicks,
                                label = "Double " + (i + 1),
                                detail = "Win " + round.doubleUp.finalWin + "  Steps " + steps +
                                    "  Complete " + round.doubleUp.complete +
                                    "  Took " + round.doubleUp.tookWin
                            });
                        }
                    }
                }
            }
            if (!gameEvents)
            {
                bool hasLoginFromLog = false;
                List<BallyEventRow> persisted = BallyReadEventLog();
                for (int i = 0; i < persisted.Count; ++i)
                {
                    rows.Add(persisted[i]);
                    if (persisted[i].label == "Attendant Menu Entered")
                        hasLoginFromLog = true;
                }
                long loginTicks = BallyEventReadTicks("CabinetBally.Audit.LastLoginAtTicks");
                if (loginTicks > 0 && !hasLoginFromLog)
                {
                    rows.Add(new BallyEventRow {
                        ticks = loginTicks,
                        label = "Attendant Menu Entered",
                        detail = "Level " + PlayerPrefs.GetInt("CabinetBally.Audit.LastLoginLevel", 0)
                    });
                }
                long oosTicks = BallyEventReadTicks("CabinetBally.OutOfServiceChangedAtTicks");
                if (oosTicks > 0)
                {
                    rows.Add(new BallyEventRow {
                        ticks = oosTicks,
                        label = "Out Of Service Changed",
                        detail = PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) != 0 ?
                            "Out Of Service" : "In Service"
                    });
                }
                long errorTicks = BallyEventReadTicks("CabinetBally.Errors.LastAtTicks");
                if (errorTicks > 0)
                {
                    rows.Add(new BallyEventRow {
                        ticks = errorTicks,
                        label = "Error Logged",
                        detail = PlayerPrefs.GetString("CabinetBally.Errors.LastMessage", "")
                    });
                }
            }
            rows.Sort((a, b) => a.ticks.CompareTo(b.ticks));
            for (int i = 0; i < rows.Count; ++i)
                rows[i].timestamp = BallyHistoryTime(rows[i].ticks);
            return rows;
        }

        private void DrawBallyEventHistoryPage(bool gameEvents, float h)
        {
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyEventBackgroundTexture(), "Bally event history background");
            background.raycastTarget = false;
            RawImage footer = UiImage(cabinetScreen, new Rect(0, h - 70, width, 70),
                Texture2D.whiteTexture, "Bally event history footer");
            footer.color = new Color32(8, 8, 10, 255);
            footer.raycastTarget = false;

            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38),
                gameEvents ? "Game Event History" : "Event History", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow titleShadow = title.gameObject.AddComponent<Shadow>();
            titleShadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            titleShadow.effectDistance = new Vector2(2f, -2f);

            List<BallyEventRow> rows = CollectBallyEventRows(gameEvents);
            const int perPage = 20;
            int totalPages = Mathf.Max(1, Mathf.CeilToInt(rows.Count / (float)perPage));
            ballyEventPage = Mathf.Clamp(ballyEventPage, 0, totalPages - 1);
            int start = ballyEventPage * perPage;
            if (rows.Count == 0)
            {
                Text empty = UiText(cabinetScreen, new Rect(58, 70, width - 116, 30),
                    "No recorded events", 17, new Color(1f, 1f, 1f, 0.78f));
                empty.alignment = TextAnchor.MiddleLeft;
            }
            for (int i = 0; i < perPage && start + i < rows.Count; ++i)
            {
                BallyEventRow row = rows[start + i];
                float y = 56 + i * 27f;
                Text when = UiText(cabinetScreen, new Rect(58, y, 174, 23),
                    row.timestamp, 16, Color.white);
                when.alignment = TextAnchor.MiddleLeft;
                when.fontStyle = FontStyle.Bold;
                Text label = UiText(cabinetScreen, new Rect(232, y, 590, 23),
                    row.label, 16, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                if (!string.IsNullOrEmpty(row.detail))
                {
                    Text detail = UiText(cabinetScreen, new Rect(810, y, 218, 23),
                        row.detail, 16, Color.white);
                    detail.alignment = TextAnchor.MiddleRight;
                    detail.fontStyle = FontStyle.Bold;
                }
            }

            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            if (!gameEvents || totalPages > 1)
            {
                Button previous = CabinetButton(new Rect(296, h - 64, 140, 56),
                    "Previous\npage", "red-120x60", () => {
                        if (ballyEventPage > 0) { ballyEventPage--; DrawCabinetPage(); }
                    });
                previous.interactable = ballyEventPage > 0;
                if (ballyEventPage + 1 < totalPages)
                {
                    Button next = CabinetButton(new Rect(444, h - 64, 140, 56),
                        "Next\npage", "red-120x60", () => {
                            if (ballyEventPage + 1 < totalPages) {
                                ballyEventPage++; DrawCabinetPage();
                            }
                        });
                    next.interactable = true;
                }
            }
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", () => OpenCabinetPath("/History"));
        }

        private void DrawBallyNoHistoryPage(string titleText, float h,
            string detailLine1 = null, string detailLine2 = null,
            string emptyTitle = "No History Available")
        {
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyEventBackgroundTexture(), "Bally history empty background");
            background.raycastTarget = false;
            RawImage footer = UiImage(cabinetScreen, new Rect(0, h - 70, width, 70),
                Texture2D.whiteTexture, "Bally history empty footer");
            footer.color = new Color32(8, 8, 10, 255);
            footer.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), titleText, 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            if (!string.IsNullOrEmpty(detailLine1))
            {
                Text detail = UiText(cabinetScreen, new Rect(0, 32, width, 22), detailLine1, 17, Color.white);
                detail.alignment = TextAnchor.MiddleCenter;
            }
            if (!string.IsNullOrEmpty(detailLine2))
            {
                Text detail = UiText(cabinetScreen, new Rect(0, 54, width, 22), detailLine2, 17, Color.white);
                detail.alignment = TextAnchor.MiddleCenter;
            }
            Text empty = UiText(cabinetScreen, new Rect(0, 468, width, 40),
                emptyTitle, 20, new Color(1f, 1f, 1f, 0.95f));
            empty.alignment = TextAnchor.MiddleCenter;
            empty.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }
    }
}
