using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    // Setup screens in the Alpha2 reference use an orange-to-dark-brown
    // gradient. Language Setup is implemented with the real local language
    // availability; no SBox setup write is issued.
    public sealed partial class RouletteGame
    {
        private static Texture2D ballySetupBackgroundTexture;
        private float ballyLanguageScrollOffset;
        private string ballyLanguageScrollPath;
        private float ballyGameScrollOffset;
        private string ballyGameScrollPath;
        private const string BallyClockOffsetKey = "bally.clock.offset_ticks.v1";
        private const string BallyClockTimeZoneKey = "bally.clock.timezone_index.v1";
        private const string BallyClockSettingKey = "bally.clock.setting.v2";
        private BallyClockZoneCatalog ballyClockCatalog;
        private BallyClockSetupState ballyClockSetupState;
        private bool ballyClockSetupLoaded;
        private string ballyClockPersistError = "";
        private bool ballyClockHasPending;
        private int ballyClockEditingField = -1;
        private int ballyClockSelectedField = -1;
        private string ballyClockKeypadBuffer = "";
        private bool ballyClockShowTimeZones;
        private int ballyClockTimeZoneSelection = -1;
        private int ballyClockPendingZoneIndex = -1;
        private bool ballyClockTimeEdited;
        private Text[] ballyClockTimeTexts = new Text[3];
        private Text[] ballyClockDateTexts = new Text[3];
        private Text ballyClockDayText;
        private Text ballyClockZoneText;
        private Text ballyClockZoneKindText;

        private static Texture2D BallySetupBackgroundTexture()
        {
            if (ballySetupBackgroundTexture != null) return ballySetupBackgroundTexture;
            Texture2D texture = new Texture2D(1, 128, TextureFormat.RGBA32, false);
            texture.name = "Bally setup orange gradient";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Color top = new Color32(204, 95, 0, 255);
            Color mid = new Color32(132, 58, 0, 255);
            Color bottom = new Color32(16, 7, 0, 255);
            for (int y = 0; y < 128; ++y)
            {
                float t = y / 127f;
                Color c = t < 0.6f ? Color.Lerp(bottom, mid, t / 0.6f) :
                    Color.Lerp(mid, top, (t - 0.6f) / 0.4f);
                texture.SetPixel(0, y, c);
            }
            texture.Apply(false, true);
            ballySetupBackgroundTexture = texture;
            return texture;
        }

        private void DrawBallyLanguageSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Language Setup: local language list/preview only; no verified algorithm-card language read or write reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Language setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Language Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            const string languageLabel = "English - United States";
            Text enabledHeading = UiText(cabinetScreen, new Rect(60f, 132f, 450f, 26f),
                "Enabled Languages", 15, Color.white);
            enabledHeading.alignment = TextAnchor.MiddleCenter;
            enabledHeading.fontStyle = FontStyle.Bold;

            float listX = 34f, listY = 180f, rowW = 508f, rowH = 52f;
            string[] enabledLanguages = { languageLabel };
            int selectedLanguageIndex = 0;
            int rowCount = Mathf.Max(11, enabledLanguages.Length);
            const float viewportHeight = 11 * 52f;
            float contentExtent = rowCount * rowH;
            float maxOffset = Mathf.Max(0f, contentExtent - viewportHeight);
            if (ballyLanguageScrollPath != cabinetPath)
            {
                ballyLanguageScrollPath = cabinetPath;
                ballyLanguageScrollOffset = 0f;
            }
            ballyLanguageScrollOffset = Mathf.Clamp(ballyLanguageScrollOffset, 0f, maxOffset);
            RectTransform viewport = UiRect(cabinetScreen, new Rect(listX, listY, rowW, viewportHeight),
                "Language scroll viewport");
            RawImage[] rowBars = new RawImage[rowCount];
            Text[] rowTexts = new Text[rowCount];
            for (int i = 0; i < rowCount; ++i)
            {
                RawImage row;
                if (i == selectedLanguageIndex && i < enabledLanguages.Length)
                {
                    RawImage selected = UiImage(viewport, new Rect(0f, 0f, rowW, rowH),
                        Texture2D.whiteTexture, "Enabled language selected row");
                    selected.color = new Color32(43, 152, 32, 255);
                    selected.raycastTarget = false;
                    row = selected;
                    Text language = UiText(viewport, new Rect(0f, 0f, rowW, rowH),
                        enabledLanguages[i], 16, Color.white);
                    language.alignment = TextAnchor.MiddleCenter;
                    language.fontStyle = FontStyle.Bold;
                    rowTexts[i] = language;
                }
                else
                {
                    row = UiImage(viewport, new Rect(0f, 0f, rowW, rowH),
                        BallyDiagnosticsRowTexture(i % 2 == 0), "Enabled language blank row");
                    row.raycastTarget = false;
                    if (i < enabledLanguages.Length)
                    {
                        Text language = UiText(viewport, new Rect(0f, 0f, rowW, rowH),
                            enabledLanguages[i], 16, Color.white);
                        language.alignment = TextAnchor.MiddleCenter;
                        language.fontStyle = FontStyle.Bold;
                        rowTexts[i] = language;
                    }
                }
                rowBars[i] = row;
            }
            Action<float> applyScroll = offset => {
                for (int i = 0; i < rowBars.Length; ++i)
                {
                    float rowTop = i * rowH - offset;
                    float visTop = Mathf.Max(rowTop, 0f);
                    float visBottom = Mathf.Min(rowTop + rowH, viewportHeight);
                    bool visible = visBottom > visTop;
                    rowBars[i].gameObject.SetActive(visible);
                    if (visible)
                    {
                        rowBars[i].rectTransform.anchoredPosition = new Vector2(0f, -visTop);
                        rowBars[i].rectTransform.sizeDelta = new Vector2(rowW, visBottom - visTop);
                    }
                    bool full = rowTop >= 0f && rowTop + rowH <= viewportHeight;
                    if (rowTexts[i] != null)
                    {
                        rowTexts[i].gameObject.SetActive(full);
                        if (full) rowTexts[i].rectTransform.anchoredPosition = new Vector2(0f, -rowTop);
                    }
                }
            };
            applyScroll(ballyLanguageScrollOffset);
            const float thumbTop = 180f;
            const float thumbBottom = 742f;
            float progress = maxOffset > 0f ? ballyLanguageScrollOffset / maxOffset : 0f;
            RawImage thumb = UiImage(cabinetScreen, new Rect(548f, Mathf.Lerp(thumbTop, thumbBottom, progress), 16f, 26f),
                Texture2D.whiteTexture, "Language list scroll thumb");
            thumb.color = new Color32(255, 205, 0, 255);
            thumb.raycastTarget = false;
            RawImage track = UiImage(cabinetScreen, new Rect(552f, 208f, 8f, 560f),
                Texture2D.whiteTexture, "Language list scroll track");
            track.color = new Color32(190, 16, 16, 255);
            track.raycastTarget = false;
            Button dragSurface = UiButton(cabinetScreen, new Rect(536f, 170f, 40f, 604f), () => { });
            dragSurface.gameObject.name = "Language list scroll drag surface";
            dragSurface.transform.SetAsLastSibling();
            dragSurface.gameObject.AddComponent<RouletteVerticalSliderDrag>().Configure(
                dragSurface, (RectTransform)dragSurface.transform, normalized => {
                    if (PcGameOrdinaryInputBlocked) return;
                    ballyLanguageScrollOffset = Mathf.Clamp((1f - normalized) * maxOffset, 0f, maxOffset);
                    applyScroll(ballyLanguageScrollOffset);
                    float dragProgress = maxOffset > 0f ? ballyLanguageScrollOffset / maxOffset : 0f;
                    thumb.rectTransform.anchoredPosition = new Vector2(
                        548f, -Mathf.Lerp(thumbTop, thumbBottom, dragProgress));
                });

            Text defaultHeading = UiText(cabinetScreen, new Rect(610f, 190f, 380f, 26f),
                "Default Language", 15, Color.white);
            defaultHeading.alignment = TextAnchor.MiddleCenter;
            defaultHeading.fontStyle = FontStyle.Bold;
            RawImage defaultBox = UiImage(cabinetScreen, new Rect(600f, 248f, 360f, 32f),
                Texture2D.whiteTexture, "Default language field");
            defaultBox.color = new Color32(0, 0, 0, 255);
            defaultBox.raycastTarget = false;
            Text defaultValue = UiText(cabinetScreen, new Rect(610f, 248f, 340f, 32f),
                languageLabel, 16, Color.white);
            defaultValue.alignment = TextAnchor.MiddleLeft;
            defaultValue.fontStyle = FontStyle.Bold;
            Text idleHeading = UiText(cabinetScreen, new Rect(610f, 474f, 380f, 26f),
                "Idle Timeout", 15, Color.white);
            idleHeading.alignment = TextAnchor.MiddleCenter;
            idleHeading.fontStyle = FontStyle.Bold;
            RawImage idleBox = UiImage(cabinetScreen, new Rect(600f, 530f, 360f, 32f),
                Texture2D.whiteTexture, "Idle timeout field");
            idleBox.color = new Color32(0, 0, 0, 255);
            idleBox.raycastTarget = false;
            Text idleValue = UiText(cabinetScreen, new Rect(610f, 530f, 340f, 32f),
                "2 minutes", 16, Color.white);
            idleValue.alignment = TextAnchor.MiddleLeft;
            idleValue.fontStyle = FontStyle.Bold;
            if (!string.IsNullOrEmpty(ballyNotice))
            {
                Text notice = UiText(cabinetScreen, new Rect(60f, 822f, 860f, 20f),
                    ballyNotice, 13, new Color(1f, 0.86f, 0.3f, 1f));
                notice.alignment = TextAnchor.MiddleLeft;
            }
            else
            {
                UiText(cabinetScreen, new Rect(60f, 822f, 920f, 20f),
                    "Read-only local language catalog; SBox language setup is not modified.", 12,
                    new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            }
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Language unchanged: only English - United States is available locally.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void BallyClockNow(out DateTime deviceUtcNow, out long monotonicTicks)
        {
            deviceUtcNow = DateTime.UtcNow;
            double seconds = System.Diagnostics.Stopwatch.GetTimestamp() /
                (double)System.Diagnostics.Stopwatch.Frequency;
            monotonicTicks = (long)Math.Round(seconds * (double)TimeSpan.TicksPerSecond);
        }

        private void EnsureBallyClockLoaded()
        {
            if (ballyClockSetupLoaded) return;
            ballyClockSetupLoaded = true;
            ballyClockCatalog = BallyClockZoneCatalog.CreateSystem();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            BallyClockSetting setting = null;
            string raw = PlayerPrefs.GetString(BallyClockSettingKey, "");
            if (!BallyClockSetting.TryParse(raw, out setting))
            {
                // One-time legacy interpretation: v1 stored local-wall offset
                // with the zone already baked in. Migration converts it to a
                // UTC skew plus zone id without writing either preference.
                setting = BallyClockMigration.FromLegacyV1(
                    PlayerPrefs.GetString(BallyClockOffsetKey, "0"),
                    PlayerPrefs.GetInt(BallyClockTimeZoneKey, -1),
                    ballyClockCatalog, deviceUtcNow);
            }
            IBallyClockZone savedZone = ballyClockCatalog.Resolve(setting.zoneId);
            if (savedZone == null || !savedZone.Available)
            {
                ballyClockPersistError = "Saved time zone is unavailable on this runtime; local clock scope used.";
                setting = new BallyClockSetting(0L, ballyClockCatalog.Local.Id);
            }
            ballyClockSetupState = new BallyClockSetupState(ballyClockCatalog, setting);
            ballyClockHasPending = ballyClockSetupState.DraftActive;
            ballyClockPendingZoneIndex = ballyClockCatalog.IndexOf(setting.zoneId);
        }

        private BallyClockPreview BallyClockPreviewNow()
        {
            EnsureBallyClockLoaded();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            return ballyClockSetupState.Preview(deviceUtcNow, monotonicTicks);
        }

        private DateTime BallyClockLiveNow()
        {
            return BallyClockPreviewNow().WallTime;
        }

        private DateTime BallyClockShownNow()
        {
            return BallyClockPreviewNow().WallTime;
        }

        private bool BallyPersistClockSetting(BallyClockSetting setting)
        {
            string encoded = setting.Serialize();
            bool hadPrevious = PlayerPrefs.HasKey(BallyClockSettingKey);
            string previous = PlayerPrefs.GetString(BallyClockSettingKey, "");
            ballyClockPersistError = "";
            try
            {
                PlayerPrefs.SetString(BallyClockSettingKey, encoded);
                PlayerPrefs.Save();
                if (PlayerPrefs.GetString(BallyClockSettingKey, "") == encoded) return true;
                ballyClockPersistError = "read-back mismatch";
            }
            catch (Exception e)
            {
                ballyClockPersistError = e.Message;
            }
            try
            {
                if (hadPrevious) PlayerPrefs.SetString(BallyClockSettingKey, previous);
                else PlayerPrefs.DeleteKey(BallyClockSettingKey);
                PlayerPrefs.Save();
            }
            catch (Exception)
            {
                // The caller still reports failure; the original draft remains.
            }
            return false;
        }

        private void BallySyncClockSetupDraft()
        {
            EnsureBallyClockLoaded();
            ballyClockHasPending = ballyClockSetupState.DraftActive;
            ballyClockPendingZoneIndex = ballyClockCatalog.IndexOf(ballyClockSetupState.DraftZoneId);
            BallyMarkGameSetupDirty(BallyClockSetupPagePath, ballyClockSetupState.GetChangedFields());
        }

        private void BallySyncBallyClockUiState()
        {
            EnsureBallyClockLoaded();
            ballyClockHasPending = ballyClockSetupState.DraftActive;
            ballyClockPendingZoneIndex = ballyClockCatalog.IndexOf(ballyClockSetupState.DraftZoneId);
        }

        private BallyClockDiscardResult BallyDiscardBallyClockDraftForLeave()
        {
            if (!ballyClockSetupLoaded || ballyClockSetupState == null)
                return new BallyClockDiscardResult();
            BallyClockDiscardResult result = ballyClockSetupState.DiscardDraft();
            ballyClockHasPending = false;
            ballyClockPendingZoneIndex = -1;
            ballyClockTimeEdited = false;
            ballyClockEditingField = -1;
            ballyClockSelectedField = -1;
            ballyClockKeypadBuffer = "";
            return result;
        }

        private void UpdateBallyClockLabels(DateTime shown)
        {
            if (ballyClockTimeTexts != null)
            {
                for (int i = 0; i < ballyClockTimeTexts.Length && i < 3; ++i)
                {
                    if (ballyClockTimeTexts[i] == null) continue;
                    string value = i == 0 ? shown.Hour.ToString("D2", CultureInfo.InvariantCulture)
                        : i == 1 ? shown.Minute.ToString("D2", CultureInfo.InvariantCulture)
                        : shown.Second.ToString("D2", CultureInfo.InvariantCulture);
                    if (ballyClockTimeTexts[i].text != value) ballyClockTimeTexts[i].text = value;
                }
            }
            if (ballyClockDateTexts != null)
            {
                for (int i = 0; i < ballyClockDateTexts.Length && i < 3; ++i)
                {
                    if (ballyClockDateTexts[i] == null) continue;
                    string value = i == 0 ? shown.Day.ToString("D2", CultureInfo.InvariantCulture)
                        : i == 1 ? shown.Month.ToString("D2", CultureInfo.InvariantCulture)
                        : shown.Year.ToString("D4", CultureInfo.InvariantCulture);
                    if (ballyClockDateTexts[i].text != value) ballyClockDateTexts[i].text = value;
                }
            }
            if (ballyClockDayText != null)
            {
                string value = shown.DayOfWeek + "    " + shown.DayOfYear.ToString(CultureInfo.InvariantCulture);
                if (ballyClockDayText.text != value) ballyClockDayText.text = value;
            }
        }

        internal void TickBallyClockSetup()
        {
            if (ballyHistoryMode || cabinetPath != "/Setup/Clock Setup" || ballyClockShowTimeZones) return;
            if (ballyClockTimeTexts == null || ballyClockTimeTexts.Length == 0 || ballyClockTimeTexts[0] == null) return;
            BallyClockPreview preview = BallyClockPreviewNow();
            UpdateBallyClockLabels(preview.WallTime);
            if (ballyClockZoneText != null)
            {
                string zone = preview.ZoneDisplayName;
                if (ballyClockZoneText.text != zone) ballyClockZoneText.text = zone;
            }
            if (ballyClockZoneKindText != null &&
                ballyClockZoneKindText.text != preview.ZoneKindLabel)
                ballyClockZoneKindText.text = preview.ZoneKindLabel;
        }

        private void OpenBallyClockField(int field)
        {
            if (field < 0 || field > 5) return;
            EnsureBallyClockLoaded();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            ballyClockSetupState.BeginDraft(deviceUtcNow, monotonicTicks);
            BallySyncBallyClockUiState();
            // Merely opening a field/redrawing creates an empty draft, not a
            // modification, so no audit mark or event is produced here.
            ballyClockEditingField = field;
            ballyClockSelectedField = field;
            ballyClockKeypadBuffer = "";
            ballyNotice = "";
            DrawCabinetPage();
        }

        private void BallyClockKeypadAppend(string digit)
        {
            int maxDigits = ballyClockEditingField == 5 ? 4 : 2;
            if (string.IsNullOrEmpty(digit) || ballyClockKeypadBuffer.Length >= maxDigits) return;
            ballyClockKeypadBuffer += digit;
            ballyNotice = "";
            DrawCabinetPage();
        }

        private void BallyClockKeypadBackspace()
        {
            if (ballyClockKeypadBuffer.Length > 0)
                ballyClockKeypadBuffer = ballyClockKeypadBuffer.Substring(0, ballyClockKeypadBuffer.Length - 1);
            ballyNotice = "";
            DrawCabinetPage();
        }

        private void BallyClockKeypadClear()
        {
            ballyClockKeypadBuffer = "";
            ballyNotice = "";
            DrawCabinetPage();
        }

        private void BallyClockKeypadCancel()
        {
            ballyClockEditingField = -1;
            ballyClockSelectedField = -1;
            ballyClockKeypadBuffer = "";
            ballyClockHasPending = ballyClockSetupState != null && ballyClockSetupState.DraftActive;
            ballyNotice = "";
            DrawCabinetPage();
        }

        private void BallyClockKeypadEnter()
        {
            int field = ballyClockEditingField;
            if (field < 0 || field > 5) return;
            int value;
            if (ballyClockKeypadBuffer.Length == 0 ||
                !int.TryParse(ballyClockKeypadBuffer, NumberStyles.None, CultureInfo.InvariantCulture, out value))
            {
                ballyNotice = "Enter a numeric value before pressing Enter.";
                DrawCabinetPage();
                return;
            }
            EnsureBallyClockLoaded();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            string error;
            if (!ballyClockSetupState.EditField(deviceUtcNow, monotonicTicks, field, value, out error))
            {
                ballyNotice = error;
                DrawCabinetPage();
                return;
            }
            BallySyncBallyClockUiState();
            ballyClockTimeEdited = ballyClockSetupState.HasUnsavedChanges;
            BallySyncClockSetupDraft();
            ballyClockSelectedField = field;
            ballyClockEditingField = -1;
            ballyClockKeypadBuffer = "";
            ballyNotice = "";
            DrawCabinetPage();
        }

        private void ConfirmBallyClockSet()
        {
            EnsureBallyClockLoaded();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            BallySyncClockSetupDraft();
            ballyClockPersistError = "";
            BallyClockCommitResult result = ballyClockSetupState.Commit(
                deviceUtcNow, monotonicTicks, BallyPersistClockSetting);
            if (result.status == BallyClockCommitStatus.Failed)
            {
                // Persistence failed: committed clock and zone did not change,
                // draft stays dirty and no Completed event is recorded.
                ballyNotice = result.message +
                    (string.IsNullOrEmpty(ballyClockPersistError) ? "" : " · " + ballyClockPersistError) +
                    " · draft kept.";
                BallySyncBallyClockUiState();
                DrawCabinetPage();
                return;
            }
            if (result.status == BallyClockCommitStatus.NoChange)
            {
                BallySyncBallyClockUiState();
                ballyClockTimeEdited = false;
                ballyNotice = "Set: no pending clock changes.";
                DrawCabinetPage();
                return;
            }
            BallyClockPreview savedPreview = BallyClockPreviewNow();
            BallySyncBallyClockUiState();
            ballyClockTimeEdited = false;
            ballyClockEditingField = -1;
            ballyClockSelectedField = -1;
            ballyClockKeypadBuffer = "";
            // Only after the single preference value persisted successfully do
            // we emit one Game Setup Completed for the changed fields.
            BallySaveGameSetupCompleted(BallyClockSetupPagePath, result.fields);
            ballyNotice = "Clock and time zone saved  ·  " +
                savedPreview.WallTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) +
                "  " + savedPreview.ZoneDisplayName + " · " + savedPreview.ZoneKindLabel;            DrawCabinetPage();
        }

        private void ResetBallyClockSeconds()
        {
            EnsureBallyClockLoaded();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            string error;
            if (!ballyClockSetupState.ResetSeconds(deviceUtcNow, monotonicTicks, out error))
            {
                ballyNotice = error;
                DrawCabinetPage();
                return;
            }
            // Reset Seconds is a draft-only edit now (even when no field was
            // open). Nothing is persisted until Set succeeds.
            BallySyncBallyClockUiState();
            ballyClockTimeEdited = ballyClockSetupState.HasUnsavedChanges;
            BallySyncClockSetupDraft();
            ballyNotice = "Seconds reset to 00 in the pending clock; press Set to confirm.";
            ballyClockEditingField = -1;
            ballyClockSelectedField = -1;
            ballyClockKeypadBuffer = "";
            DrawCabinetPage();
        }

        private void SelectBallyClockZone(int index)
        {
            EnsureBallyClockLoaded();
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            string error;
            if (!ballyClockSetupState.SelectZone(deviceUtcNow, monotonicTicks, index, out error))
            {
                ballyNotice = error;
                DrawCabinetPage();
                return;
            }
            // Changing zone only moves the draft's zone identity; the preview
            // converts the anchored UTC instant, never adds the offset twice.
            BallySyncBallyClockUiState();
            ballyClockTimeEdited = ballyClockSetupState.HasUnsavedChanges;
            BallySyncClockSetupDraft();
            ballyClockEditingField = -1;
            ballyClockSelectedField = -1;
            ballyClockKeypadBuffer = "";
            ballyNotice = "";
            DrawCabinetPage();
        }
        private void DrawBallyClockKeypad()
        {
            int field = ballyClockEditingField;
            if (field < 0 || field > 5) return;
            string[] titles = { "HOUR", "MINUTE", "SECOND", "DAY", "MONTH", "YEAR" };
            RawImage border = UiImage(cabinetScreen, new Rect(88f, 212f, 360f, 266f),
                Texture2D.whiteTexture, "Clock keypad border");
            border.color = new Color32(255, 226, 0, 255);
            border.raycastTarget = false;
            RawImage header = UiImage(cabinetScreen, new Rect(96f, 220f, 344f, 32f),
                Texture2D.whiteTexture, "Clock keypad title bar");
            header.color = new Color32(48, 92, 210, 255);
            header.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(96f, 220f, 344f, 32f), titles[field], 22, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            RawImage entryBg = UiImage(cabinetScreen, new Rect(96f, 254f, 344f, 28f),
                Texture2D.whiteTexture, "Clock keypad entry background");
            entryBg.color = new Color32(190, 218, 54, 255);
            entryBg.raycastTarget = false;
            Text entry = UiText(cabinetScreen, new Rect(106f, 254f, 324f, 28f), ballyClockKeypadBuffer, 20,
                new Color32(20, 20, 20, 255));
            entry.alignment = TextAnchor.MiddleLeft;
            entry.fontStyle = FontStyle.Bold;
            Action<Rect, string, Action> key = (rect, caption, action) => {
                Button button = UiButton(cabinetScreen, rect, action, null);
                RawImage graphic = (RawImage)button.targetGraphic;
                graphic.texture = Texture2D.whiteTexture;
                graphic.color = new Color32(206, 22, 24, 255);
                Text label = UiText((RectTransform)button.transform, new Rect(0f, 0f, rect.width, rect.height),
                    caption, caption.Length > 1 ? 14 : 20, new Color32(24, 10, 10, 255));
                label.alignment = TextAnchor.MiddleCenter;
                label.fontStyle = FontStyle.Bold;
            };
            const float x = 92f;
            const float y = 284f;
            const float w = 82f;
            const float h = 42f;
            const float dx = 86f;
            const float dy = 46f;
            key(new Rect(x, y, w, h), "7", () => BallyClockKeypadAppend("7"));
            key(new Rect(x + dx, y, w, h), "8", () => BallyClockKeypadAppend("8"));
            key(new Rect(x + dx * 2f, y, w, h), "9", () => BallyClockKeypadAppend("9"));
            key(new Rect(x + dx * 3f, y, w, h), "Back", BallyClockKeypadBackspace);
            key(new Rect(x, y + dy, w, h), "4", () => BallyClockKeypadAppend("4"));
            key(new Rect(x + dx, y + dy, w, h), "5", () => BallyClockKeypadAppend("5"));
            key(new Rect(x + dx * 2f, y + dy, w, h), "6", () => BallyClockKeypadAppend("6"));
            key(new Rect(x + dx * 3f, y + dy, w, h), "Clear", BallyClockKeypadClear);
            key(new Rect(x, y + dy * 2f, w, h), "1", () => BallyClockKeypadAppend("1"));
            key(new Rect(x + dx, y + dy * 2f, w, h), "2", () => BallyClockKeypadAppend("2"));
            key(new Rect(x + dx * 2f, y + dy * 2f, w, h), "3", () => BallyClockKeypadAppend("3"));
            key(new Rect(x + dx * 3f, y + dy * 2f, w, h), "Cancel", BallyClockKeypadCancel);
            key(new Rect(x, y + dy * 3f, w, h), "", () => { });
            key(new Rect(x + dx, y + dy * 3f, w, h), "0", () => BallyClockKeypadAppend("0"));
            key(new Rect(x + dx * 2f, y + dy * 3f, w, h), ".", () => { });
            key(new Rect(x + dx * 3f, y + dy * 3f, w, h), "Enter", BallyClockKeypadEnter);
        }

        private void DrawBallyClockSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Clock Setup: local device clock and pending edits only; no verified algorithm-card RTC read/set reply.
            EnsureBallyClockLoaded();
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Clock setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Clock Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            DateTime deviceUtcNow;
            long monotonicTicks;
            BallyClockNow(out deviceUtcNow, out monotonicTicks);
            BallyClockPreview preview = ballyClockSetupState.Preview(deviceUtcNow, monotonicTicks);
            DateTime shown = preview.WallTime;
            ballyClockTimeTexts = new Text[3];
            ballyClockDateTexts = new Text[3];
            float[] timeX = { 88f, 154f, 220f };
            for (int i = 0; i < 3; ++i)
            {
                RawImage box = UiImage(cabinetScreen, new Rect(timeX[i], 96f, 56f, 38f),
                    Texture2D.whiteTexture, "Clock time field");
                if (ballyClockSelectedField == i) box.color = new Color32(198, 30, 26, 255);
                else box.color = new Color32(0, 0, 0, 255);
                box.raycastTarget = false;
                Text value = UiText(cabinetScreen, new Rect(timeX[i], 96f, 56f, 38f), "", 20, Color.white);
                value.alignment = TextAnchor.MiddleCenter;
                value.fontStyle = FontStyle.Bold;
                ballyClockTimeTexts[i] = value;
                int field = i;
                UiButton(cabinetScreen, new Rect(timeX[i], 96f, 56f, 38f),
                    () => OpenBallyClockField(field), null).gameObject.name = "Clock time field button " + i;
            }
            UiText(cabinetScreen, new Rect(145f, 96f, 10f, 38f), ":", 20, Color.white)
                .alignment = TextAnchor.MiddleCenter;
            UiText(cabinetScreen, new Rect(211f, 96f, 10f, 38f), ":", 20, Color.white)
                .alignment = TextAnchor.MiddleCenter;
            int shownZone = ballyClockCatalog.IndexOf(preview.ZoneId);
            string zone = preview.ZoneDisplayName;
            ballyClockZoneText = UiText(cabinetScreen, new Rect(300f, 96f, 160f, 38f), zone, 17, Color.white);
            ballyClockZoneText.alignment = TextAnchor.MiddleLeft;
            ballyClockZoneKindText = UiText(cabinetScreen, new Rect(322f, 188f, 540f, 30f),
                preview.ZoneKindLabel, 13, new Color(1f, 0.92f, 0.55f, 1f));
            ballyClockZoneKindText.alignment = TextAnchor.MiddleLeft;
            float[] dateX = { 88f, 154f, 220f };
            float[] dateW = { 56f, 56f, 88f };
            for (int i = 0; i < 3; ++i)
            {
                RawImage box = UiImage(cabinetScreen, new Rect(dateX[i], 146f, dateW[i], 38f),
                    Texture2D.whiteTexture, "Clock date field");
                if (ballyClockSelectedField == 3 + i) box.color = new Color32(198, 30, 26, 255);
                else box.color = new Color32(0, 0, 0, 255);
                box.raycastTarget = false;
                Text value = UiText(cabinetScreen, new Rect(dateX[i], 146f, dateW[i], 38f), "", 20, Color.white);
                value.alignment = TextAnchor.MiddleCenter;
                value.fontStyle = FontStyle.Bold;
                ballyClockDateTexts[i] = value;
                int dateField = 3 + i;
                UiButton(cabinetScreen, new Rect(dateX[i], 146f, dateW[i], 38f),
                    () => OpenBallyClockField(dateField), null).gameObject.name = "Clock date field button " + i;
            }
            UiText(cabinetScreen, new Rect(145f, 146f, 10f, 38f), "/", 19, Color.white)
                .alignment = TextAnchor.MiddleCenter;
            UiText(cabinetScreen, new Rect(211f, 146f, 10f, 38f), "/", 19, Color.white)
                .alignment = TextAnchor.MiddleCenter;
            ballyClockDayText = UiText(cabinetScreen, new Rect(322f, 146f, 360f, 38f), "", 19, Color.white);
            ballyClockDayText.alignment = TextAnchor.MiddleLeft;
            UpdateBallyClockLabels(shown);

            Text hint = UiText(cabinetScreen, new Rect(88f, 510f, 360f, 30f),
                "Touch any highlighted field to change", 16, Color.white);
            hint.alignment = TextAnchor.MiddleLeft;
            hint.fontStyle = FontStyle.Bold;
            Text zoneHeading = UiText(cabinetScreen, new Rect(660f, 68f, 300f, 34f), "Time Zone List", 22, Color.white);
            zoneHeading.alignment = TextAnchor.MiddleLeft;
            zoneHeading.fontStyle = FontStyle.Bold;
            int zoneCount = ballyClockCatalog.Count;
            float listX = 660f, listY = 118f, rowW = 300f, rowH = 42f, rowStep = 44f;
            for (int i = 0; i < zoneCount; ++i)
            {
                IBallyClockZone zoneEntry = ballyClockCatalog.At(i);
                string zoneLabel = zoneEntry.Available ? zoneEntry.Label : zoneEntry.Label + " (unavailable)";
                float y = listY + i * rowStep;
                RawImage row = UiImage(cabinetScreen, new Rect(listX, y, rowW, rowH),
                    Texture2D.whiteTexture, "Time zone region row");
                row.color = shownZone == i ? new Color32(0, 195, 170, 255) : new Color32(0, 152, 138, 255);
                row.raycastTarget = false;
                Color rowTextColor = shownZone == i ? Color.white
                    : zoneEntry.Kind == BallyClockZoneKind.FixedOffset ? Color.white
                    : (Color)new Color32(190, 232, 62, 255);
                if (!zoneEntry.Available) rowTextColor = new Color(1f, 0.55f, 0.55f, 1f);
                Text label = UiText(cabinetScreen, new Rect(listX + 8f, y, rowW - 16f, rowH),
                    zoneLabel, 15, rowTextColor);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                int zoneIndex = i;
                UiButton(cabinetScreen, new Rect(listX, y, rowW, rowH),
                    () => SelectBallyClockZone(zoneIndex), null).gameObject.name = "Time zone region " + zoneEntry.Label;
            }
            Text zoneHint = UiText(cabinetScreen, new Rect(660f, 620f, 300f, 28f),
                "Touch any field to select", 16, Color.white);
            zoneHint.alignment = TextAnchor.MiddleLeft;
            zoneHint.fontStyle = FontStyle.Bold;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Local clock scope only  ·  Region zones use DST rules; fixed offsets do not  ·  Set saves time and time zone together; Exit discards changes.";
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            DrawBallyClockKeypad();
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", BallyCloseBallyClockSetupFromMenu);
            CabinetButton(new Rect(400, h - 64, 118, 56), "Set",
                "red-120x60", ConfirmBallyClockSet);
            CabinetButton(new Rect(530, h - 64, 150, 56), "Reset\nSeconds",
                "red-120x60", ResetBallyClockSeconds);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallySoundSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Sound Setup: local test audio resource only; no verified algorithm-card audio configuration read/reply.
            if (ballyMixerView)
            {
                DrawBallyMixerSettingsPage(h);
                return;
            }
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Sound setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Sound Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text heading = UiText(cabinetScreen, new Rect(0, 64f, width, 30f),
                "Master Volume", 20, Color.white);
            heading.alignment = TextAnchor.MiddleCenter;
            heading.fontStyle = FontStyle.Bold;

            int level = Mathf.Clamp(CabinetVolumeLevel(), 1, 10);
            RawImage sliderPanel = UiImage(cabinetScreen, new Rect(470f, 300f, 144f, 330f),
                Texture2D.whiteTexture, "Master volume slider background");
            sliderPanel.color = new Color32(255, 244, 78, 255);
            sliderPanel.raycastTarget = true;
            RawImage bar = UiImage(cabinetScreen, new Rect(540f, 326f, 10f, 282f),
                Texture2D.whiteTexture, "Master volume slider bar");
            bar.color = new Color32(0, 0, 0, 255);
            bar.raycastTarget = false;
            // Labels, tick dots and the Slider handle share these value centers.
            const float volumeCenterTop = 333f;
            const float volumeCenterStep = 30f;
            const float knobHeight = 16f;
            for (int value = 10; value >= 1; --value)
            {
                float centerY = volumeCenterTop + (10 - value) * volumeCenterStep;
                Text number = UiText(cabinetScreen, new Rect(480f, centerY - 11f, 28f, 22f),
                    value.ToString(CultureInfo.InvariantCulture), 14, Color.black);
                number.alignment = TextAnchor.MiddleRight;
                number.fontStyle = FontStyle.Bold;
                RawImage dots = UiImage(cabinetScreen, new Rect(514f, centerY - 1f, 24f, 2f),
                    Texture2D.whiteTexture, "Master volume dotted scale");
                dots.color = new Color32(30, 30, 30, 170);
                dots.raycastTarget = false;
                RawImage rightDots = UiImage(cabinetScreen, new Rect(554f, centerY - 1f, 24f, 2f),
                    Texture2D.whiteTexture, "Master volume right dotted scale");
                rightDots.color = new Color32(30, 30, 30, 170);
                rightDots.raycastTarget = false;
            }
            // Must be a late sibling of cabinetScreen (after the black bar), not a
            // child of sliderPanel: uGUI renders an entire child subtree at its
            // own sibling order, which would put the later black bar over the knob.
            RectTransform handleArea = UiRect(cabinetScreen,
                new Rect(532f, 333f, 26f, 270f), "Master volume slider handle area");
            RawImage knob = UiImage(handleArea, new Rect(0f, 0f, 26f, 16f),
                Texture2D.whiteTexture, "Master volume knob");
            knob.color = new Color32(206, 30, 24, 255);
            knob.raycastTarget = false;
            knob.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            knob.rectTransform.sizeDelta = new Vector2(0f, knobHeight);
            knob.rectTransform.anchoredPosition = Vector2.zero;
            float knobCenterY = volumeCenterTop + (10 - level) * volumeCenterStep;
            Text knobValue = UiText(cabinetScreen, new Rect(582f, knobCenterY - 9f, 28f, 18f),
                level.ToString(CultureInfo.InvariantCulture), 12, Color.black);
            knobValue.alignment = TextAnchor.MiddleLeft;
            Slider masterVolume = sliderPanel.gameObject.AddComponent<Slider>();
            masterVolume.direction = Slider.Direction.BottomToTop;
            masterVolume.targetGraphic = sliderPanel;
            masterVolume.transition = Selectable.Transition.None;
            masterVolume.navigation = new Navigation { mode = Navigation.Mode.None };
            masterVolume.handleRect = knob.rectTransform;
            masterVolume.minValue = 1f;
            masterVolume.maxValue = 10f;
            masterVolume.wholeNumbers = true;
            masterVolume.value = level;

            RawImage check = UiImage(cabinetScreen, new Rect(720f, 354f, 28f, 28f),
                Texture2D.whiteTexture, "Disable player volume checkbox");
            check.color = Color.white;
            bool playerVolumeDisabled = BallyPlayerVolumeDisabled();
            if (playerVolumeDisabled)
            {
                RawImage checkedMark = UiImage(cabinetScreen, new Rect(727f, 361f, 14f, 14f),
                    Texture2D.whiteTexture, "Disable player volume checked mark");
                checkedMark.color = new Color32(206, 30, 24, 255);
                checkedMark.raycastTarget = false;
            }
            Text checkLabel = UiText(cabinetScreen, new Rect(758f, 352f, 270f, 32f),
                "Disable Player Volume", 14, Color.white);
            checkLabel.alignment = TextAnchor.MiddleLeft;
            checkLabel.fontStyle = FontStyle.Bold;
            UiButton(cabinetScreen, new Rect(720f, 344f, 330f, 48f), () => {
                bool previousDisabled = BallyPlayerVolumeDisabled();
                bool nextDisabled = !previousDisabled;
                bool stored = false;
                string persistError = "";
                try
                {
                    SetBallyPlayerVolumeDisabled(nextDisabled);
                    stored = BallyPlayerVolumeDisabled() == nextDisabled;
                    if (!stored) persistError = "read-back mismatch";
                }
                catch (Exception e)
                {
                    persistError = e.Message;
                }
                if (!stored)
                {
                    try { SetBallyPlayerVolumeDisabled(previousDisabled); }
                    catch (Exception) { }
                    ballyNotice = "Player volume setting was not saved" +
                        (string.IsNullOrEmpty(persistError) ? "" : ": " + persistError) +
                        ". Previous value kept.";
                    DrawCabinetPage();
                    return;
                }
                ballyNotice = nextDisabled
                    ? "Player volume control disabled locally; master volume remains adjustable here."
                    : "Player volume control enabled locally.";
                // Immediate-effect setting: the actual local store commit is
                // its save, so record Completed here and not again on exit.
                BallySaveGameSetupImmediate("/Setup/Sound Setup", "Disable Player Volume",
                    previousDisabled ? "Disabled" : "Enabled",
                    nextDisabled ? "Disabled" : "Enabled");
                DrawCabinetPage();
            }).gameObject.name = "Disable player volume toggle";
            CabinetButton(new Rect(720f, 480f, 126f, 56f), "Play\nTest Sound",
                "gold-120x60", PlayBallyTestSound);
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : playerVolumeDisabled
                    ? "Master volume controls local audio gain  ·  Player Volume is disabled locally"
                    : "Master volume controls local audio gain  ·  Disable Player Volume locks the local player volume control";
            Text noteText = UiText(cabinetScreen, new Rect(60f, 822f, 940f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f));
            noteText.alignment = TextAnchor.MiddleLeft;
            masterVolume.onValueChanged.AddListener(value => {
                int nextLevel = Mathf.Clamp(Mathf.RoundToInt(value), 1, 10);
                int previousLevel = Mathf.Clamp(CabinetVolumeLevel(), 1, 10);
                if (nextLevel == previousLevel) return;
                int previousStored = PlayerPrefs.GetInt("CabinetMasterVolume", 10);
                bool stored = false;
                string persistError = "";
                try
                {
                    cabinetMasterVolume = nextLevel;
                    PlayerPrefs.SetInt("CabinetMasterVolume", cabinetMasterVolume);
                    PlayerPrefs.Save();
                    stored = PlayerPrefs.GetInt("CabinetMasterVolume", previousStored) == nextLevel;
                    if (!stored) persistError = "read-back mismatch";
                }
                catch (Exception e)
                {
                    persistError = e.Message;
                }
                if (!stored)
                {
                    cabinetMasterVolume = previousLevel;
                    try
                    {
                        PlayerPrefs.SetInt("CabinetMasterVolume", previousStored);
                        PlayerPrefs.Save();
                    }
                    catch (Exception) { }
                    masterVolume.SetValueWithoutNotify((float)previousLevel);
                    knobValue.text = previousLevel.ToString(CultureInfo.InvariantCulture);
                    knobValue.rectTransform.anchoredPosition =
                        new Vector2(582f, -(volumeCenterTop + (10 - previousLevel) * volumeCenterStep - 9f));
                    ballyNotice = "Master volume was not saved" +
                        (string.IsNullOrEmpty(persistError) ? "" : ": " + persistError) +
                        ". Previous level kept.";
                    noteText.text = ballyNotice;
                    return;
                }
                ApplyPcPlayerVolume();
                knobValue.text = nextLevel.ToString(CultureInfo.InvariantCulture);
                knobValue.rectTransform.anchoredPosition =
                    new Vector2(582f, -(volumeCenterTop + (10 - nextLevel) * volumeCenterStep - 9f));
                ballyNotice = "Master volume set to " + nextLevel +
                    " (local audio gain applied; stored locally; SBox audio mixer is not modified).";
                noteText.text = ballyNotice;
                // Immediate-effect setting: successful commit records one
                // Completed for this page/field; redraws do not add events.
                BallySaveGameSetupImmediate("/Setup/Sound Setup", "Master Volume",
                    previousLevel.ToString(CultureInfo.InvariantCulture),
                    nextLevel.ToString(CultureInfo.InvariantCulture));
            });
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Mixer\nSettings",
                "gold-120x60", () => {
                    ballyMixerView = true;
                    ballyNotice = "";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyMixerSettingsPage(float h)
        {

            // [NO_SBOX_SOURCE] Mixer Settings: local preview controls only; no verified algorithm-card mixer/audio state source.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Mixer settings orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Sound Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text heading = UiText(cabinetScreen, new Rect(0, 64f, width, 30f), "Mixer Settings", 20, Color.white);
            heading.alignment = TextAnchor.MiddleCenter;
            heading.fontStyle = FontStyle.Bold;

            string[] labels =
            {
                "Master Volume Setting",
                "Player Volume Setting",
                "Player Volume Control",
                "Game Sounds",
                "Unity Audio Gain"
            };
            string[] values =
            {
                Mathf.Clamp(CabinetVolumeLevel(), 1, 10) + " / 10",
                pcPlayerVolumeValue + " (0 / 5 / 10)",
                BallyPlayerVolumeDisabled() ? "Disabled locally" : "Enabled locally",
                pcGameSoundsMuted ? "Muted locally" : "Audible locally",
                Mathf.RoundToInt(Mathf.Clamp01(AudioListener.volume) * 100f) + "%"
            };
            for (int i = 0; i < labels.Length; ++i)
            {
                float rowY = 190f + i * 106f;
                Text label = UiText(cabinetScreen, new Rect(140f, rowY, 460f, 42f), labels[i], 20,
                    new Color(1f, 0.92f, 0.25f, 1f));
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(610f, rowY, 330f, 42f), values[i], 20, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                RawImage divider = UiImage(cabinetScreen, new Rect(140f, rowY + 70f, 800f, 2f),
                    Texture2D.whiteTexture, "Mixer settings row divider");
                divider.color = new Color(1f, 1f, 1f, 0.24f);
                divider.raycastTarget = false;
            }
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f),
                "Read-only local audio state  ·  SBox audio mixer is not modified",
                12, new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Master\nVolume",
                "gold-120x60", () => {
                    ballyMixerView = false;
                    ballyNotice = "";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyHardMeterSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Hard Meter Setup: 20509 supplies live status/valid slots, but the static meter layout, increment and edit fields have no verified setup read/write reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Hard meter setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Hard Meter Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            UiText(cabinetScreen, new Rect(60f, 94f, 960f, 24f),
                "Algorithm card · " + BallyMeterSourceStatus(), 14, Color.white).alignment = TextAnchor.MiddleCenter;
            Text incrementHeading = UiText(cabinetScreen, new Rect(0, 132f, width, 28f),
                "Hard Meter Increment", 19, new Color(1f, 0.9f, 0.08f, 1f));
            incrementHeading.alignment = TextAnchor.MiddleCenter;
            incrementHeading.fontStyle = FontStyle.Bold;
            Text incrementValue = UiText(cabinetScreen, new Rect(0, 158f, width, 30f),
                useBoardSession ? "—" : "RM1.00", 20, Color.white);
            incrementValue.alignment = TextAnchor.MiddleCenter;
            incrementValue.fontStyle = FontStyle.Bold;
            Text layoutHeading = UiText(cabinetScreen, new Rect(0, 218f, width, 28f),
                "Meter Layout", 19, new Color(1f, 0.9f, 0.08f, 1f));
            layoutHeading.alignment = TextAnchor.MiddleCenter;
            layoutHeading.fontStyle = FontStyle.Bold;
            string[] headers = { "Meter 1", "Meter 2", "Meter 3", "Meter 4", "Meter 5", "Meter 6" };
            string[] meters = { "Total Played", "Total Won", "Total Drop", "Total Bills", "Total Jackpot", "UNUSED" };
            if (useBoardSession) for (int i=0;i<meters.Length;i++) meters[i]="—";
            float tableX = 170f, colW = 122f, headerY = 264f, valueY = 288f;
            for (int i = 0; i < 6; ++i)
            {
                float x = tableX + i * colW;
                RawImage head = UiImage(cabinetScreen, new Rect(x, headerY, colW - 2f, 24f),
                    Texture2D.whiteTexture, "Hard meter layout header");
                head.color = i < 5 ? new Color32(205, 73, 73, 255) : new Color32(160, 160, 160, 255);
                head.raycastTarget = false;
                Text headText = UiText(cabinetScreen, new Rect(x, headerY, colW - 2f, 24f), headers[i], 12, Color.white);
                headText.alignment = TextAnchor.MiddleCenter;
                headText.fontStyle = FontStyle.Bold;
                RawImage cell = UiImage(cabinetScreen, new Rect(x, valueY, colW - 2f, 26f),
                    Texture2D.whiteTexture, "Hard meter layout cell");
                cell.color = i < 5 ? new Color32(24, 153, 35, 255) : new Color32(190, 190, 190, 255);
                cell.raycastTarget = false;
                Text cellText = UiText(cabinetScreen, new Rect(x, valueY, colW - 2f, 26f), meters[i], 12,
                    i < 5 ? Color.black : (Color)new Color32(110, 110, 110, 255));
                cellText.alignment = TextAnchor.MiddleCenter;
                cellText.fontStyle = FontStyle.Bold;
            }
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Read-only hard meter layout  ·  Set awaits SBox API; SBox hard meters are not modified";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Set",
                "red-120x60", () => {
                    ballyNotice = "Hard meter setup is read-only; SBox hard meters are not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyDeviceSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Device Setup: static reference labels only; SBox serial/device setup fields have no verified algorithm-card source.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Device config orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Device Config", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels =
            {
                "Voucher Printer", "Coin Acceptor", "Hopper", "Bill Validator", "Button Panel", "Card Reader"
            };
            string[] values =
            {
                "No Printer", "No Comparator", "No Hopper", "No Billval", "iDeck", "No CardReader"
            };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null)
                values = new[] {"Print mode " + CardWords(20002)[24], "—", "—", "—", "iDeck", "—"};
#endif
            float y = 80f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(70f, y, 220f, 32f), labels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(290f, y, 420f, 32f), values[i], 18, Color.white);
                value.alignment = TextAnchor.MiddleLeft;
                value.fontStyle = FontStyle.Bold;
                y += 52f;
            }
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Read-only device configuration  ·  SBox device setup and voucher printing await integration";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Device configuration is read-only; SBox device setup is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(610, h - 64, 138, 56), "Print Valid\nVoucher",
                "red-120x60", () => {
                    ballyNotice = "Voucher printing is unavailable: SBox voucher printer is not configured.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyProtocolSelectPage(float h)
        {

            // [NO_SBOX_SOURCE] Protocol Select: local roulette profile/hello only; SBox host/protocol configuration has no verified reply or write command.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Protocol select orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Protocol Select", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels = { "Host Comm I", "Host Comm II", "G2S Protocol", "NTP" };
            float y = 84f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(70f, y, 260f, 32f), labels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(380f, y, 180f, 32f), "Not Set", 18, Color.white);
                value.alignment = TextAnchor.MiddleLeft;
                Text config = UiText(cabinetScreen, new Rect(820f, y, 140f, 32f), "CONFIG", 18, Color.white);
                config.alignment = TextAnchor.MiddleLeft;
                config.fontStyle = FontStyle.Bold;
                y += 54f;
            }
            var localProfile = session != null ? session.Profile : null;
            string profileText = localProfile != null
                ? localProfile.Id + " / " + localProfile.PaytableId : "—";
            string rtpText = localProfile != null
                ? localProfile.MinimumRtp.ToString("0.###", CultureInfo.InvariantCulture) + " / " +
                    localProfile.MaximumRtp.ToString("0.###", CultureInfo.InvariantCulture)
                : "—";
            string limitText = localProfile != null
                ? localProfile.MaximumSpotBet.ToString(CultureInfo.InvariantCulture) + " / " +
                    localProfile.MaximumTotalBet.ToString(CultureInfo.InvariantCulture)
                : "—";
            UiText(cabinetScreen, new Rect(60f, 650f, 964f, 22f),
                "Active profile / paytable: " + profileText, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(60f, 678f, 964f, 22f),
                "Min / max RTP: " + rtpText + "  ·  Max spot / total bet: " + limitText, 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(60f, 706f, 964f, 22f),
                "SBox hello: " + (ballyHelloCaptured
                    ? "Profile " + ballyHelloProfile + "  ·  MathRev " + ballyHelloMathRevision +
                        "  ·  Cap 0x" + ballyHelloCapabilities.ToString("X8")
                    : "Not captured"), 14,
                new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(60f, 734f, 964f, 22f),
                "Local protocol data source: roulette session profile and captured hello  ·  SBox host configuration not set",
                13, new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(380f, 520f, 280f, 40f), "Device Owner Setup",
                "red-120x60", () => {
                    ballyNotice = "Device owner setup is read-only; SBox protocol configuration is not modified.";
                    DrawCabinetPage();
                });
            Text disabledHint = UiText(cabinetScreen, new Rect(0f, 610f, width, 28f),
                "Menu Disabled when machine has credits", 18, Color.white);
            disabledHint.alignment = TextAnchor.MiddleCenter;
            disabledHint.fontStyle = FontStyle.Bold;
            if (!string.IsNullOrEmpty(ballyNotice))
            {
                UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), ballyNotice, 12,
                    new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            }
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Protocol configuration is not set locally; SBox comm setup is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyCreditSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Credit Setup: local session denomination only; no verified algorithm-card credit configuration read/reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Credit limits orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Credit Limits", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string denom = session != null ? BallyAccountingMoney(session.Denomination) : "—";
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null && TryBallyBoardState(out var current))
                denom = "Index " + current.DenominationIndex + " / coin " + CardWords(20100)[8];
#endif
            Text coinDenom = UiText(cabinetScreen, new Rect(24f, 74f, 220f, 30f), "Coin Denom", 18, Color.white);
            coinDenom.alignment = TextAnchor.MiddleLeft;
            coinDenom.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(400f, 74f, 220f, 30f), denom, 18, Color.white)
                .alignment = TextAnchor.MiddleCenter;
            Text inputHeading = UiText(cabinetScreen, new Rect(190f, 122f, 240f, 28f),
                "Input Limits", 18, new Color(1f, 0.9f, 0.08f, 1f));
            inputHeading.alignment = TextAnchor.MiddleCenter;
            inputHeading.fontStyle = FontStyle.Bold;
            Text outputHeading = UiText(cabinetScreen, new Rect(730f, 122f, 240f, 28f),
                "Output Limits", 18, new Color(1f, 0.9f, 0.08f, 1f));
            outputHeading.alignment = TextAnchor.MiddleCenter;
            outputHeading.fontStyle = FontStyle.Bold;
            string[] inputLabels = { "Bill/Currency", "Ticket", "Credit", "Jackpot", "Multi-Denom", "Scheduler" };
            string[] inputValues = { "RM999,999.99", "RM999,999.99", "RM999,999.99", "RM999,999.99", "Enabled", "Disabled" };
            string[] outputLabels = { "Hopper", "Printer", "Upper Jackpot" };
            string[] outputValues = { "No Hopper", "No Printer", "RM999,999.99" };
            if (useBoardSession)
            {
                for (int i=0; i<inputValues.Length; i++) inputValues[i]="—";
                for (int i=0; i<outputValues.Length; i++) outputValues[i]="—";
            }
            float leftY = 172f;
            for (int i = 0; i < inputLabels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(24f, leftY, 240f, 32f), inputLabels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(250f, leftY, 260f, 32f), inputValues[i], 18, Color.white);
                value.alignment = TextAnchor.MiddleCenter;
                value.fontStyle = FontStyle.Bold;
                leftY += 52f;
            }
            float rightY = 172f;
            for (int i = 0; i < outputLabels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(460f, rightY, 260f, 32f), outputLabels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(790f, rightY, 240f, 32f), outputValues[i], 18, Color.white);
                value.alignment = TextAnchor.MiddleCenter;
                value.fontStyle = FontStyle.Bold;
                rightY += 52f;
            }
            CabinetButton(new Rect(180f, 580f, 150f, 40f), "Game Config",
                "red-120x60", () => {
                    ballyNotice = "Game configuration is read-only; SBox game setup is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(720f, 580f, 170f, 40f), "Cash Out Options",
                "red-120x60", () => {
                    ballyNotice = "Cash out options are read-only; SBox credit setup is not modified.";
                    DrawCabinetPage();
                });
            Text hint = UiText(cabinetScreen, new Rect(0f, 724f, width, 28f),
                "Touch any highlighted field to change", 18, Color.white);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontStyle = FontStyle.Bold;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Read-only reference credit limits  ·  local Coin Denom from session  ·  SBox credit setup awaits integration";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Set",
                "red-120x60", () => {
                    ballyNotice = "Credit setup is read-only; SBox credit limits are not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyMachineInfoSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Machine Info: serial/asset numbers have no verified algorithm-card source (dashed); board ID is only local configuration.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Machine info setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Machine Info Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text serialLabel = UiText(cabinetScreen, new Rect(100f, 96f, 260f, 32f), "Serial Number:", 18, Color.white);
            serialLabel.alignment = TextAnchor.MiddleLeft;
            serialLabel.fontStyle = FontStyle.Bold;
            Text serialValue = UiText(cabinetScreen, new Rect(360f, 96f, 300f, 32f),
                "—", 18, Color.white);
            serialValue.alignment = TextAnchor.MiddleLeft;
            serialValue.fontStyle = FontStyle.Bold;
            Text assetLabel = UiText(cabinetScreen, new Rect(100f, 168f, 260f, 32f), "Asset Number:", 18, Color.white);
            assetLabel.alignment = TextAnchor.MiddleLeft;
            assetLabel.fontStyle = FontStyle.Bold;
            Text assetValue = UiText(cabinetScreen, new Rect(360f, 168f, 300f, 32f), "—", 18, Color.white);
            assetValue.alignment = TextAnchor.MiddleLeft;
            assetValue.fontStyle = FontStyle.Bold;
            string boardIdPath = System.IO.Path.Combine(Application.persistentDataPath, "sbox-board-id.txt");
            string[] localInfo =
            {
                "Device: " + SystemInfo.deviceModel + "  ·  Name: " + SystemInfo.deviceName,
                "Operating system: " + SystemInfo.operatingSystem,
                "Application: " + Application.productName + " " + Application.version +
                    "  ·  Unity " + Application.unityVersion,
                "CPU: " + SystemInfo.processorCount + "  ·  Memory MB: " + SystemInfo.systemMemorySize +
                    "  ·  Screen: " + Screen.width + " x " + Screen.height,
                "Device ID fingerprint: " + BallyDeviceFingerprint(),
                "SBox board ID: " + (System.IO.File.Exists(boardIdPath) ? "Configured" : "Not configured")
            };
            float localY = 240f;
            for (int i = 0; i < localInfo.Length; ++i)
            {
                UiText(cabinetScreen, new Rect(100f, localY, 840f, 24f), localInfo[i], 14,
                    new Color(1f, 0.9f, 0.55f, 1f)).alignment = TextAnchor.MiddleLeft;
                localY += 30f;
            }
            CabinetButton(new Rect(840f, 96f, 110f, 40f), "Set Serial",
                "red-120x60", () => {
                    ballyNotice = "Serial number setup is read-only; SBox machine identity is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(840f, 168f, 110f, 40f), "Set Asset",
                "red-120x60", () => {
                    ballyNotice = "Asset number setup is read-only; SBox machine identity is not modified.";
                    DrawCabinetPage();
                });
            Text disabledHint = UiText(cabinetScreen, new Rect(0f, 500f, width, 28f),
                "~Setup Functions Disabled - Machine Has Credits~", 18, Color.white);
            disabledHint.alignment = TextAnchor.MiddleCenter;
            disabledHint.fontStyle = FontStyle.Bold;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "SBox serial and asset numbers are unavailable locally (shown as —)  ·  real local device information shown above";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyVoucherDataSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Voucher Data Setup: voucher printer/CA fields have no verified algorithm-card source; local preview and unavailable notices only.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Voucher data setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Voucher Data Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[][] rows =
            {
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-" },
                new[] { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "=" },
                new[] { "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "\"" },
                new[] { "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "\\" }
            };
            float keyW = 50f, keyH = 38f, gap = 4f;
            for (int r = 0; r < rows.Length; ++r)
            {
                float y = 88f + r * (keyH + gap);
                for (int c = 0; c < rows[r].Length; ++c)
                {
                    float x = 58f + c * (keyW + gap);
                    RawImage key = UiImage(cabinetScreen, new Rect(x, y, keyW, keyH),
                        Texture2D.whiteTexture, "Voucher keypad key");
                    key.color = new Color32(207, 26, 22, 255);
                    key.raycastTarget = false;
                    Text label = UiText(cabinetScreen, new Rect(x, y, keyW, keyH), rows[r][c], 16, Color.white);
                    label.alignment = TextAnchor.MiddleCenter;
                    label.fontStyle = FontStyle.Bold;
                }
            }
            float extraY = 88f + 4 * (keyH + gap);
            CabinetButton(new Rect(58f, extraY, 104f, keyH), "Backspace",
                "red-120x60", () => {
                    ballyNotice = "Voucher keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(168f, extraY, 350f, keyH), "SPACE",
                "red-120x60", () => {
                    ballyNotice = "Voucher keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(524f, extraY, 54f, keyH), "CLR",
                "red-120x60", () => {
                    ballyNotice = "Voucher keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(584f, extraY, 122f, keyH), "Caps Lock",
                "red-120x60", () => {
                    ballyNotice = "Voucher keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });

            string[] fieldLabels = { "Location:", "Address 1:", "Address 2:" };
            float[] fieldY = { 346f, 390f, 434f };
            for (int i = 0; i < fieldLabels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(60f, fieldY[i], 100f, 28f), fieldLabels[i], 13, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                RawImage field = UiImage(cabinetScreen, new Rect(170f, fieldY[i], 710f, 30f),
                    Texture2D.whiteTexture, "Voucher data field");
                field.color = i == 0 ? (Color)new Color32(0, 150, 52, 255) : Color.black;
                field.raycastTarget = false;
            }
            Text expiration = UiText(cabinetScreen, new Rect(60f, 478f, 100f, 28f),
                "Expiration:", 13, Color.white);
            expiration.alignment = TextAnchor.MiddleLeft;
            expiration.fontStyle = FontStyle.Bold;
            RawImage expirationBox = UiImage(cabinetScreen, new Rect(170f, 478f, 54f, 28f),
                Texture2D.whiteTexture, "Voucher expiration days field");
            expirationBox.color = Color.black;
            expirationBox.raycastTarget = false;
            UiText(cabinetScreen, new Rect(238f, 478f, 80f, 28f), "Days", 13, Color.white)
                .alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(358f, 474f, 150f, 36f), "EXPIRES",
                "red-120x60", () => {
                    ballyNotice = "Voucher expiration toggle is read-only in this local preview.";
                    DrawCabinetPage();
                });
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Reference on-screen voucher keypad  ·  SBox voucher data is not modified";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Voucher data is read-only; SBox voucher data setup is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private bool ballyCertificateNoncePreview;

        private void BallyCertificateField(float x, float y, float w, float boxHeight,
            string value, string name, bool bordered)
        {
            if (bordered)
            {
                RawImage border = UiImage(cabinetScreen, new Rect(x, y, w, boxHeight),
                    Texture2D.whiteTexture, name + " border");
                border.color = Color.white;
                border.raycastTarget = false;
                RawImage inner = UiImage(cabinetScreen, new Rect(x + 2f, y + 2f, w - 4f, boxHeight - 4f),
                    Texture2D.whiteTexture, name);
                inner.color = Color.black;
                inner.raycastTarget = false;
            }
            else
            {
                RawImage field = UiImage(cabinetScreen, new Rect(x, y, w, boxHeight),
                    Texture2D.whiteTexture, name);
                field.color = Color.black;
                field.raycastTarget = false;
            }
            if (!string.IsNullOrEmpty(value))
            {
                Text text = UiText(cabinetScreen, new Rect(x, y, w, boxHeight), value, 14, Color.white);
                text.alignment = TextAnchor.MiddleCenter;
                text.fontStyle = FontStyle.Bold;
            }
        }

        private void DrawBallyCertificateSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Certificate Setup: CA/OCSP certificate data has no verified algorithm-card retrieval source; local preview controls only.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Certificate setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Certificate Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            Text caLabel = UiText(cabinetScreen, new Rect(60f, 66f, 540f, 20f),
                "Certificate Authority (Ex: \"http://mycaserver:8043\")", 12, Color.white);
            caLabel.alignment = TextAnchor.MiddleLeft;
            caLabel.fontStyle = FontStyle.Bold;
            BallyCertificateField(60f, 88f, 540f, 28f, "", "Certificate Authority field", true);
            Text responderLabel = UiText(cabinetScreen, new Rect(60f, 126f, 540f, 20f),
                "OCSP Responder (ex: \"http://myocsp/\")", 12, Color.white);
            responderLabel.alignment = TextAnchor.MiddleLeft;
            responderLabel.fontStyle = FontStyle.Bold;
            BallyCertificateField(60f, 148f, 540f, 28f, "", "OCSP responder field", true);

            Text hostPeriodLabel = UiText(cabinetScreen, new Rect(60f, 190f, 280f, 18f),
                "OCSP Host Offline Period", 12, Color.white);
            hostPeriodLabel.alignment = TextAnchor.MiddleLeft;
            Text acceptLabel = UiText(cabinetScreen, new Rect(600f, 190f, 390f, 18f),
                "OCSP Accept Cert Period when Offline", 12, Color.white);
            acceptLabel.alignment = TextAnchor.MiddleLeft;
            BallyCertificateField(60f, 212f, 140f, 28f, "1", "OCSP host offline period field", false);
            BallyCertificateField(600f, 212f, 120f, 28f, "30", "OCSP accept cert period field", false);

            Text identifierLabel = UiText(cabinetScreen, new Rect(60f, 250f, 320f, 18f),
                "CA Identifier", 12, Color.white);
            identifierLabel.alignment = TextAnchor.MiddleLeft;
            Text reauthLabel = UiText(cabinetScreen, new Rect(600f, 250f, 320f, 18f),
                "OCSP Re-Authenticate Period", 12, Color.white);
            reauthLabel.alignment = TextAnchor.MiddleLeft;
            BallyCertificateField(60f, 272f, 320f, 28f, "", "CA identifier field", false);
            BallyCertificateField(600f, 272f, 120f, 28f, "600", "OCSP re-authenticate period field", false);

            Text secretLabel = UiText(cabinetScreen, new Rect(60f, 310f, 320f, 18f),
                "Pre Shared Secret", 12, Color.white);
            secretLabel.alignment = TextAnchor.MiddleLeft;
            Text keySizeLabel = UiText(cabinetScreen, new Rect(600f, 310f, 240f, 18f),
                "Key Size", 12, Color.white);
            keySizeLabel.alignment = TextAnchor.MiddleLeft;
            BallyCertificateField(60f, 332f, 320f, 28f, "", "Pre shared secret field", false);
            BallyCertificateField(600f, 332f, 120f, 28f, "1024", "Certificate key size field", false);

            Text nonceLabel = UiText(cabinetScreen, new Rect(60f, 370f, 140f, 24f),
                "Use Nonce", 12, Color.white);
            nonceLabel.alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(204f, 366f, 34f, 28f), ballyCertificateNoncePreview ? "ON" : "",
                "gold-120x60", () => {
                    ballyCertificateNoncePreview = !ballyCertificateNoncePreview;
                    ballyNotice = ballyCertificateNoncePreview
                        ? "Local preview only: Use Nonce checked; SBox certificate settings are not modified."
                        : "Local preview only: Use Nonce unchecked; SBox certificate settings are not modified.";
                    DrawCabinetPage();
                });
            Text hint = UiText(cabinetScreen, new Rect(0f, 400f, width, 20f),
                "Touch any highlighted field to change", 13, Color.white);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontStyle = FontStyle.Bold;

            string[][] rows =
            {
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-" },
                new[] { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "=" },
                new[] { "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "\"" },
                new[] { "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "\\" }
            };
            float keyW = 50f, keyH = 38f, gap = 4f;
            for (int r = 0; r < rows.Length; ++r)
            {
                float y = 432f + r * (keyH + gap);
                for (int c = 0; c < rows[r].Length; ++c)
                {
                    float x = 58f + c * (keyW + gap);
                    RawImage key = UiImage(cabinetScreen, new Rect(x, y, keyW, keyH),
                        Texture2D.whiteTexture, "Certificate keypad key");
                    key.color = new Color32(207, 26, 22, 255);
                    key.raycastTarget = false;
                    Text label = UiText(cabinetScreen, new Rect(x, y, keyW, keyH), rows[r][c], 16, Color.white);
                    label.alignment = TextAnchor.MiddleCenter;
                    label.fontStyle = FontStyle.Bold;
                }
            }
            float extraY = 432f + 4 * (keyH + gap);
            CabinetButton(new Rect(58f, extraY, 104f, keyH), "Backspace",
                "red-120x60", () => {
                    ballyNotice = "Certificate keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(168f, extraY, 350f, keyH), "SPACE",
                "red-120x60", () => {
                    ballyNotice = "Certificate keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(524f, extraY, 54f, keyH), "CLR",
                "red-120x60", () => {
                    ballyNotice = "Certificate keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(584f, extraY, 122f, keyH), "Caps Lock",
                "red-120x60", () => {
                    ballyNotice = "Certificate keypad input is read-only in this local preview.";
                    DrawCabinetPage();
                });

            string[] actions =
            {
                "Get CA Certificate", "Get OCSP Certificate", "Set CA Certificate",
                "Set OCSP Certificate", "Reboot", "Display Certificates"
            };
            string[] actionNotices =
            {
                "SBox CA certificate retrieval is unavailable; local certificate settings are not modified.",
                "SBox OCSP certificate retrieval is unavailable; local certificate settings are not modified.",
                "SBox CA certificate write is unavailable; local certificate settings are not modified.",
                "SBox OCSP certificate write is unavailable; local certificate settings are not modified.",
                "SBox reboot is unavailable; this app does not reboot the device.",
                "SBox certificate display is unavailable; no certificate data is shown."
            };
            for (int i = 0; i < actions.Length; ++i)
            {
                string notice = actionNotices[i];
                CabinetButton(new Rect(740f, 432f + i * 38f, 252f, 32f), actions[i],
                    "red-120x60", () => {
                        ballyNotice = notice;
                        DrawCabinetPage();
                    });
            }

            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Reference certificate setup fields  ·  SBox certificate configuration is not modified";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Certificate setup is read-only; SBox certificate configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private bool ballyTakeNPlayEnabledPreview;
        private bool ballyTakeNPlaySecurePreview = true;

        private void DrawBallyTakeNPlaySetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Take n Play Setup: local preview toggles only; no verified SBox connection/configuration response.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Take n Play setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Take 'n Play Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            CabinetButton(new Rect(100f, 150f, 40f, 36f), ballyTakeNPlayEnabledPreview ? "ON" : "",
                "gold-120x60", () => {
                    ballyTakeNPlayEnabledPreview = !ballyTakeNPlayEnabledPreview;
                    ballyNotice = ballyTakeNPlayEnabledPreview
                        ? "Local preview only: Take 'n Play enabled; SBox configuration is not modified."
                        : "Local preview only: Take 'n Play disabled; SBox configuration is not modified.";
                    DrawCabinetPage();
                });
            Text takeNPlayLabel = UiText(cabinetScreen, new Rect(152f, 150f, 300f, 36f),
                "Take 'n Play", 14, Color.white);
            takeNPlayLabel.alignment = TextAnchor.MiddleLeft;
            takeNPlayLabel.fontStyle = FontStyle.Bold;
            CabinetButton(new Rect(560f, 150f, 40f, 36f), ballyTakeNPlaySecurePreview ? "ON" : "",
                "gold-120x60", () => {
                    ballyTakeNPlaySecurePreview = !ballyTakeNPlaySecurePreview;
                    ballyNotice = ballyTakeNPlaySecurePreview
                        ? "Local preview only: Enable Secure Communication checked; SBox configuration is not modified."
                        : "Local preview only: Enable Secure Communication unchecked; SBox configuration is not modified.";
                    DrawCabinetPage();
                });
            Text secureLabel = UiText(cabinetScreen, new Rect(612f, 150f, 360f, 36f),
                "Enable Secure Communication", 14, Color.white);
            secureLabel.alignment = TextAnchor.MiddleLeft;
            secureLabel.fontStyle = FontStyle.Bold;

            Text ipLabel = UiText(cabinetScreen, new Rect(100f, 224f, 180f, 28f),
                "Server IP :", 14, Color.white);
            ipLabel.alignment = TextAnchor.MiddleLeft;
            RawImage ipField = UiImage(cabinetScreen, new Rect(300f, 220f, 240f, 32f),
                Texture2D.whiteTexture, "Take n Play server IP field");
            ipField.color = Color.black;
            ipField.raycastTarget = false;
            Text portLabel = UiText(cabinetScreen, new Rect(600f, 224f, 150f, 28f),
                "Server Port :", 14, Color.white);
            portLabel.alignment = TextAnchor.MiddleLeft;
            RawImage portField = UiImage(cabinetScreen, new Rect(760f, 220f, 100f, 32f),
                Texture2D.whiteTexture, "Take n Play server port field");
            portField.color = Color.black;
            portField.raycastTarget = false;
            Text portValue = UiText(cabinetScreen, new Rect(760f, 220f, 100f, 32f), "8023", 14, Color.white);
            portValue.alignment = TextAnchor.MiddleCenter;
            portValue.fontStyle = FontStyle.Bold;

            Text status = UiText(cabinetScreen, new Rect(100f, 300f, 600f, 26f),
                "EGM Status : NOT CONNECTED", 14, new Color(0.86f, 0.86f, 0.86f, 1f));
            status.alignment = TextAnchor.MiddleLeft;
            Text sslHint = UiText(cabinetScreen, new Rect(80f, 398f, 920f, 26f),
                "SSL certificates not present. Kindly use Certificate Setup to get certificates.",
                13, Color.white);
            sslHint.alignment = TextAnchor.MiddleCenter;

            CabinetButton(new Rect(430f, 610f, 220f, 52f), "Certificate\nSetup",
                "red-120x60", () => {
                    OpenCabinetPath("/Setup/Comm Setup/Certificate Setup");
                });

            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Reference Take 'n Play setup  ·  SBox Take 'n Play configuration is not modified";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(330, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Take 'n Play setup is read-only; SBox Take 'n Play configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(560, h - 64, 118, 56), "Connect",
                "red-120x60", () => {
                    ballyNotice = "SBox Take 'n Play connection is unavailable; no connection is started.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private static Texture2D ballyOutOfServiceBackgroundTexture;

        private static Texture2D BallyOutOfServiceBackgroundTexture()
        {
            if (ballyOutOfServiceBackgroundTexture != null) return ballyOutOfServiceBackgroundTexture;
            Texture2D texture = new Texture2D(1, 128, TextureFormat.RGBA32, false);
            texture.name = "Bally out of service purple gradient";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Color top = new Color32(173, 0, 170, 255);
            Color mid = new Color32(123, 0, 116, 255);
            Color bottom = new Color32(18, 0, 26, 255);
            for (int y = 0; y < 128; ++y)
            {
                float t = y / 127f;
                Color c = t < 0.55f ? Color.Lerp(bottom, mid, t / 0.55f) :
                    Color.Lerp(mid, top, (t - 0.55f) / 0.45f);
                texture.SetPixel(0, y, c);
            }
            texture.Apply(false, true);
            ballyOutOfServiceBackgroundTexture = texture;
            return texture;
        }

        private void DrawBallyOutOfServicePage(float h)
        {

            // [NO_SBOX_SOURCE] Out Of Service Setup: local out-of-service flag only; no verified algorithm-card state read/reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyOutOfServiceBackgroundTexture(), "Out of service purple background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38),
                "Out Of Service Selection", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            bool oos = PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) == 1;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : (oos ? "Local state: OUT OF SERVICE" : "Local state: In Service")
                    + "  ·  SBox out-of-service state awaits integration";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Set",
                "red-120x60", () => {
                    bool current = PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) == 1;
                    long nowTicks = DateTime.UtcNow.Ticks;
                    int previousOos = current ? 1 : 0;
                    int nextOos = current ? 0 : 1;
                    int previousChanges = PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0);
                    int nextChanges = previousChanges + 1;
                    bool hadReason = PlayerPrefs.HasKey("CabinetBally.OutOfServiceReason");
                    string previousReason = PlayerPrefs.GetString("CabinetBally.OutOfServiceReason", "");
                    bool hadSince = PlayerPrefs.HasKey("CabinetBally.OutOfServiceSinceTicks");
                    string previousSince = PlayerPrefs.GetString("CabinetBally.OutOfServiceSinceTicks", "");
                    bool hadChangedAt = PlayerPrefs.HasKey("CabinetBally.OutOfServiceChangedAtTicks");
                    string previousChangedAt = PlayerPrefs.GetString("CabinetBally.OutOfServiceChangedAtTicks", "");
                    bool hadChanges = PlayerPrefs.HasKey("CabinetBally.OutOfServiceChanges");
                    bool stored = false;
                    string persistError = "";
                    try
                    {
                        PlayerPrefs.SetInt("CabinetBally.OutOfService", nextOos);
                        if (!current)
                        {
                            PlayerPrefs.SetString("CabinetBally.OutOfServiceReason", "Operator");
                            PlayerPrefs.SetString("CabinetBally.OutOfServiceSinceTicks", nowTicks.ToString());
                        }
                        PlayerPrefs.SetString("CabinetBally.OutOfServiceChangedAtTicks", nowTicks.ToString());
                        PlayerPrefs.SetInt("CabinetBally.OutOfServiceChanges", nextChanges);
                        PlayerPrefs.Save();
                        stored = PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) == nextOos &&
                            PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0) == nextChanges;
                        if (!stored) persistError = "read-back mismatch";
                    }
                    catch (Exception e)
                    {
                        persistError = e.Message;
                    }
                    if (!stored)
                    {
                        try
                        {
                            PlayerPrefs.SetInt("CabinetBally.OutOfService", previousOos);
                            if (hadReason) PlayerPrefs.SetString("CabinetBally.OutOfServiceReason", previousReason);
                            else PlayerPrefs.DeleteKey("CabinetBally.OutOfServiceReason");
                            if (hadSince) PlayerPrefs.SetString("CabinetBally.OutOfServiceSinceTicks", previousSince);
                            else PlayerPrefs.DeleteKey("CabinetBally.OutOfServiceSinceTicks");
                            if (hadChangedAt) PlayerPrefs.SetString("CabinetBally.OutOfServiceChangedAtTicks", previousChangedAt);
                            else PlayerPrefs.DeleteKey("CabinetBally.OutOfServiceChangedAtTicks");
                            if (hadChanges) PlayerPrefs.SetInt("CabinetBally.OutOfServiceChanges", previousChanges);
                            else PlayerPrefs.DeleteKey("CabinetBally.OutOfServiceChanges");
                            PlayerPrefs.Save();
                        }
                        catch (Exception) { }
                        ballyNotice = "Out Of Service state was not saved" +
                            (string.IsNullOrEmpty(persistError) ? "" : ": " + persistError) +
                            ". Previous state kept.";
                        DrawCabinetPage();
                        return;
                    }
                    // Immediate-effect setting committed: record one Completed
                    // for the actual local store commit before navigating away.
                    BallySaveGameSetupImmediate("/Out Of Service", "Out Of Service",
                        current ? "Out Of Service" : "In Service",
                        current ? "In Service" : "Out Of Service");
                    BallyAppendEvent("Out Of Service Changed",
                        current ? "Local state restored to In Service" : "Local state set to OUT OF SERVICE");
                    if (!current) BallyAppendEvent("Out Of Service Started", "Operator Set");
                    else BallyAppendEvent("Out Of Service Ended", "Operator Set");
                    ballyNotice = current
                        ? "Local state restored to In Service; SBox state awaits integration."
                        : "Local state set to OUT OF SERVICE; SBox state awaits integration.";
                    if (!current) CloseCabinetMenu(); else DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyTouchScreenSetupPage(float h, bool ideck)
        {

            // [NO_SBOX_SOURCE] Touch Screen Setup: local touch-target test only; hardware calibration fields/replies are unavailable.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Touch screen setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Touch Screen Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels =
            {
                "Target Screen", "Touch Targets", "Touch Support", "Screen Size", "Screen DPI", "Hardware Calibration"
            };
            string dpi = Screen.dpi > 0f ? Screen.dpi.ToString("0") : "Unknown";
            string[] values =
            {
                ideck ? "ideck Screen" : "Main Screen",
                ballyTouchCount + " / 5",
                Input.touchSupported ? "True" : "False",
                Screen.width + " x " + Screen.height,
                dpi,
                "Pending SBox integration"
            };
            float y = 100f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(70f, y, 280f, 32f), labels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(360f, y, 360f, 32f), values[i], 18, Color.white);
                value.alignment = TextAnchor.MiddleLeft;
                value.fontStyle = FontStyle.Bold;
                y += 54f;
            }
            CabinetButton(new Rect(760f, 100f, 170f, 44f), "Tap Target",
                "red-120x60", () => {
                    if (ballyTouchCount < 5) ++ballyTouchCount;
                    ballyNotice = ballyTouchCount >= 5
                        ? "Local touch check passed (5/5)."
                        : "Local touch target " + ballyTouchCount + " / 5.";
                    DrawCabinetPage();
                });
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Orange Setup reference layout  ·  local touch target check only; hardware calibration awaits SBox API";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyGameSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Game Setup: local roulette profile/session values only; no verified algorithm-card game setup configuration source.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Advanced game configuration orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38),
                "Advanced Game Configuration", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            RawImage panel = UiImage(cabinetScreen, new Rect(20f, 46f, 940f, 740f),
                Texture2D.whiteTexture, "Advanced game configuration dark panel");
            panel.color = new Color32(5, 5, 5, 255);
            panel.raycastTarget = false;
            string profile = session != null && session.Profile != null && !string.IsNullOrWhiteSpace(session.Profile.Id) ? session.Profile.Id : "—";
            string paytable = session != null && session.Profile != null && !string.IsNullOrWhiteSpace(session.Profile.PaytableId) ? session.Profile.PaytableId : "—";
            string denom = session != null ? BallyAccountingMoney(session.Denomination) : "—";
            string rtp = profile != "—" && paytable != "—"
                ? session.Profile.MinimumRtp.ToString("0.###", CultureInfo.InvariantCulture) + "–" +
                    session.Profile.MaximumRtp.ToString("0.###", CultureInfo.InvariantCulture) + "%"
                : "—";
            string[] gameLabels =
            {
                "1000 " + profile + ", " + paytable + ", " + rtp,
                "1001 Reference only  ·  RouletteDeluxeSZ / RouletteDeluxeSZ93 / 97.3%",
                "1002 Reference only  ·  RouletteDeluxeSZ / RouletteDeluxeSZ97 / 97.3%",
                "1003 Reference only  ·  RouletteDeluxeSZ / RouletteDeluxeSZ97 / 97.3%"
            };
            string[] values = { denom, "Ref RM0.10", "Ref RM1.00", "Ref RM10.00" };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null && TryBallyBoardState(out var current))
            {
                var hello = CardWords(20100);
                var config = CardWords(20002);
                gameLabels = new[] { "Roulette   /   Profile " + hello[5] + "   /   Math " + hello[4],
                    "Maximum spot / total", "Configured minimum / maximum", "Chip units" };
                values = new[] { "Denom " + current.DenominationIndex, hello[10]+" / "+hello[11],
                    config[13]+" / "+config[12], config[20]+" / "+config[21]+" / "+config[22] };
            }
#endif
            int rowCount = Mathf.Max(gameLabels.Length, values.Length);
            const float viewportHeight = 700f;
            float contentExtent = rowCount > 0 ? rowCount * 100f - 2f : 0f;
            float maxOffset = Mathf.Max(0f, contentExtent - viewportHeight);
            const float thumbTop = 60f;
            const float thumbBottom = 732f;
            if (ballyGameScrollPath != cabinetPath)
            {
                ballyGameScrollPath = cabinetPath;
                ballyGameScrollOffset = 0f;
            }
            ballyGameScrollOffset = Mathf.Clamp(ballyGameScrollOffset, 0f, maxOffset);
            RectTransform viewport = UiRect(cabinetScreen, new Rect(26f, 62f, 900f, viewportHeight),
                "Advanced game scroll viewport");
            Texture2D[] redButtonFrames;
            if (!cabinetFrames.TryGetValue("red-120x60", out redButtonFrames))
            {
                redButtonFrames = new Texture2D[4];
                for (int f = 0; f < 4; ++f) redButtonFrames[f] = CabinetTexture("red-120x60-" + f);
                cabinetFrames.Add("red-120x60", redButtonFrames);
            }
            Func<RectTransform, Rect, string, Action, Button> rowButton = (parent, bounds, caption, action) => {
                Button button = UiButton(parent, bounds, action, redButtonFrames[0]);
                button.gameObject.AddComponent<RouletteOriginalButtonFrames>().Configure(button, redButtonFrames);
                button.name = caption.Replace('\n', ' ');
                string[] lines = caption.Split('\n');
                float lineHeight = cabinetFont.Height;
                for (int line = 0; line < lines.Length; ++line)
                {
                    Rect area = new Rect(9f, (bounds.height - lines.Length * lineHeight) / 2f + lineHeight * line,
                        bounds.width - 18f, lineHeight);
                    new PictureLabel((RectTransform)button.transform, area, cabinetFont, nativeSize: true).Set(lines[line]);
                }
                return button;
            };
            RawImage[] dividers = new RawImage[rowCount];
            Text[] labelTexts = new Text[rowCount];
            Text[] valueTexts = new Text[rowCount];
            Button[] denomButtons = new Button[rowCount];
            Button[] enableButtons = new Button[rowCount];
            for (int i = 0; i < rowCount; ++i)
            {
                RawImage rowEdge = UiImage(viewport, new Rect(0f, 0f, 888f, 2f),
                    Texture2D.whiteTexture, "Advanced game row divider");
                rowEdge.color = new Color32(90, 70, 25, 255);
                rowEdge.raycastTarget = false;
                Text label = UiText(viewport, new Rect(4f, 0f, 700f, 28f),
                    i < gameLabels.Length ? gameLabels[i] : "—", 15, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(viewport, new Rect(574f, 0f, 130f, 26f),
                    i < values.Length ? values[i] : "—", 15, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                Button denomButton = rowButton(viewport, new Rect(726f, 0f, 72f, 66f), "Denom", () => {
                        ballyNotice = "Game configuration is read-only; SBox game setup is not modified.";
                        DrawCabinetPage();
                    });
                Button enableButton = rowButton(viewport, new Rect(804f, 0f, 84f, 66f), "Enable\nRequest", () => {
                        ballyNotice = "Enable Request is read-only; SBox game enable is not modified.";
                        DrawCabinetPage();
                    });
                dividers[i] = rowEdge;
                labelTexts[i] = label;
                valueTexts[i] = value;
                denomButtons[i] = denomButton;
                enableButtons[i] = enableButton;
            }
            Action<float> applyScroll = offset => {
                for (int i = 0; i < dividers.Length; ++i)
                {
                    float rowTop = i * 100f - offset;
                    bool full = rowTop >= 0f && rowTop + 98f <= viewportHeight;
                    dividers[i].gameObject.SetActive(full);
                    labelTexts[i].gameObject.SetActive(full);
                    valueTexts[i].gameObject.SetActive(full);
                    denomButtons[i].gameObject.SetActive(full);
                    enableButtons[i].gameObject.SetActive(full);
                    if (!full) continue;
                    dividers[i].rectTransform.anchoredPosition = new Vector2(0f, -(rowTop + 96f));
                    labelTexts[i].rectTransform.anchoredPosition = new Vector2(4f, -(rowTop + 8f));
                    valueTexts[i].rectTransform.anchoredPosition = new Vector2(574f, -(rowTop + 62f));
                    ((RectTransform)denomButtons[i].transform).anchoredPosition = new Vector2(726f, -(rowTop + 14f));
                    ((RectTransform)enableButtons[i].transform).anchoredPosition = new Vector2(804f, -(rowTop + 14f));
                }
            };
            applyScroll(ballyGameScrollOffset);
            RawImage track = UiImage(cabinetScreen, new Rect(968f, 86f, 8f, 670f),
                Texture2D.whiteTexture, "Advanced game scrollbar track");
            track.color = new Color32(190, 16, 16, 255);
            track.raycastTarget = false;
            float progress = maxOffset > 0f ? ballyGameScrollOffset / maxOffset : 0f;
            RawImage thumb = UiImage(cabinetScreen, new Rect(964f, Mathf.Lerp(thumbTop, thumbBottom, progress), 16f, 24f),
                Texture2D.whiteTexture, "Advanced game scrollbar thumb");
            thumb.color = new Color32(255, 205, 0, 255);
            thumb.raycastTarget = false;
            Button dragSurface = UiButton(cabinetScreen, new Rect(956f, 54f, 32f, 708f), () => { });
            dragSurface.gameObject.name = "Advanced game scroll drag surface";
            dragSurface.transform.SetAsLastSibling();
            dragSurface.gameObject.AddComponent<RouletteVerticalSliderDrag>().Configure(
                dragSurface, (RectTransform)dragSurface.transform, normalized => {
                    if (PcGameOrdinaryInputBlocked) return;
                    ballyGameScrollOffset = Mathf.Clamp((1f - normalized) * maxOffset, 0f, maxOffset);
                    applyScroll(ballyGameScrollOffset);
                    float dragProgress = maxOffset > 0f ? ballyGameScrollOffset / maxOffset : 0f;
                    thumb.rectTransform.anchoredPosition = new Vector2(
                        964f, -Mathf.Lerp(thumbTop, thumbBottom, dragProgress));
                });
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Row 1000 profile/paytable/current denomination from session  ·  rows 1001-1003 reference denomination ladder  ·  read-only";
            UiText(cabinetScreen, new Rect(30f, 822f, 1000f, 20f), note, 11,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyProgressiveSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Progressive Setup: local session/reference parameters only; no verified algorithm-card progressive setup response.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Progressive setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Progressive Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text section = UiText(cabinetScreen, new Rect(60f, 62f, 500f, 24f), "Progressive Type", 14, Color.white);
            section.alignment = TextAnchor.MiddleLeft;
            section.fontStyle = FontStyle.Bold;
            string[] options =
            {
                "Multilink Single Controller", "Multilink WAP/NAP", "Super Progressive"
            };
            for (int i = 0; i < options.Length; ++i)
            {
                float y = 100f + i * 86f;
                RawImage box = UiImage(cabinetScreen, new Rect(60f, y, 32f, 32f),
                    Texture2D.whiteTexture, "Progressive type checkbox");
                box.color = new Color32(225, 225, 225, 255);
                box.raycastTarget = false;
                RawImage inner = UiImage(cabinetScreen, new Rect(65f, y + 5f, 22f, 22f),
                    Texture2D.whiteTexture, "Progressive type checkbox inner");
                inner.color = Color.white;
                inner.raycastTarget = false;
                Text label = UiText(cabinetScreen, new Rect(108f, y - 2f, 520f, 36f), options[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
            }
            string[] labels =
            {
                "Double Enabled", "Double Available", "Double Suit Mode", "Double Max Rounds",
                "Base Max Win", "Double Max Win", "Double Rounds / Stake", "In Double / Last Card"
            };
            string[] values = session != null
                ? new[]
                {
                    session.DoubleEnabled.ToString(), session.DoubleAvailable.ToString(),
                    session.DoubleSuitMode.ToString(), session.DoubleMaximumRounds.ToString(),
                    session.BaseMaximumWin.ToString(), session.DoubleMaximumWin.ToString(),
                    session.DoubleRounds + " / " + session.DoubleStake,
                    session.InDoubleUp + " / " + session.LastDoubleCard
                }
                : new[] { "—", "—", "—", "—", "—", "—", "—", "—" };
            float rowY = 350f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(60f, rowY, 340f, 28f), labels[i], 14, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(430f, rowY, 500f, 28f), values[i], 14, Color.white);
                value.alignment = TextAnchor.MiddleLeft;
                value.fontStyle = FontStyle.Bold;
                rowY += 32f;
            }
            RawImage banner = UiImage(cabinetScreen, new Rect(20f, 760f, 1040f, 66f),
                Texture2D.whiteTexture, "Progressive type disabled banner");
            banner.color = new Color32(132, 4, 4, 255);
            banner.raycastTarget = false;
            Text bannerText = UiText(cabinetScreen, new Rect(20f, 760f, 1040f, 66f),
                "Cannot set this option after the game has been played", 15, Color.white);
            bannerText.alignment = TextAnchor.MiddleCenter;
            bannerText.fontStyle = FontStyle.Bold;
            if (!string.IsNullOrEmpty(ballyNotice))
            {
                UiText(cabinetScreen, new Rect(60f, 840f, 960f, 18f), ballyNotice, 11,
                    new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            }
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Progressive setup is read-only locally; SBox progressive configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyIpSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] IP Setup: local network telemetry unreliable/unavailable; no verified algorithm-card network configuration source.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "IP setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "IP Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels =
            {
                "Hardware Address", "IP Address", "Subnet Mask", "Gateway", "DNS", "IP Mode", "Status"
            };
            string[] values =
            {
                "Unavailable", "0.0.0.0", "0.0.0.0", "0.0.0.0", "0.0.0.0", "DHCP", "Unavailable"
            };
            float y = 80f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(60f, y, 260f, 32f), labels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                bool boxed = i >= 1 && i <= 4;
                if (boxed)
                {
                    RawImage field = UiImage(cabinetScreen, new Rect(330f, y, 240f, 32f),
                        Texture2D.whiteTexture, "IP setup address field");
                    field.color = Color.black;
                    field.raycastTarget = false;
                }
                Text value = UiText(cabinetScreen, new Rect(boxed ? 342f : 330f, y, boxed ? 220f : 420f, 32f),
                    values[i], 18, Color.white);
                value.alignment = Anchor(boxed);
                value.fontStyle = FontStyle.Bold;
                y += 54f;
            }
            UiText(cabinetScreen, new Rect(60f, 720f, 960f, 20f),
                "Local network telemetry unavailable in this runtime  ·  SBox network configuration awaits integration", 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            if (!string.IsNullOrEmpty(ballyNotice))
            {
                UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), ballyNotice, 12,
                    new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            }
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(315, h - 64, 120, 56), "Reload\nStatic IP",
                "red-120x60", () => {
                    ballyNotice = "IP setup is read-only; static network configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(440, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "IP setup is read-only; SBox IP configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(563, h - 64, 118, 56), "Invoke\nDHCP",
                "red-120x60", () => {
                    ballyNotice = "DHCP request is not issued from this read-only preview.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private static TextAnchor Anchor(bool centered)
        {
            return centered ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        }

        private void DrawBallyCoinAcceptorSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] Coin Acceptor Setup: local preview controls only; no verified algorithm-card coin-acceptor configuration reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Coin acceptor setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Coin Acceptor Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text message = UiText(cabinetScreen, new Rect(0f, 458f, width, 32f),
                "This Coin Acceptor does not support multiple channels.", 18,
                new Color(1f, 0.9f, 0.08f, 1f));
            message.alignment = TextAnchor.MiddleCenter;
            message.fontStyle = FontStyle.Bold;
            if (!string.IsNullOrEmpty(ballyNotice))
            {
                UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), ballyNotice, 12,
                    new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            }
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Set",
                "red-120x60", () => {
                    ballyNotice = "Coin acceptor setup is read-only; SBox coin acceptor configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private bool ballyDhcpUseCommHost = true;
        private bool ballyDhcpUseCertHost = true;

        private void DrawBallyDhcpExtensionSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] DHCP Extension Setup: local preview toggle only; no verified algorithm-card DHCP request/reply is issued.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "DHCP extension setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "DHCP Extension Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text intro = UiText(cabinetScreen, new Rect(100f, 150f, 880f, 64f),
                "Choose which options to use\nif found in the DHCP extensions", 18, Color.white);
            intro.alignment = TextAnchor.MiddleCenter;
            intro.fontStyle = FontStyle.Bold;
            string[] optionLabels =
            {
                "Use Comm Host information", "Use Certificate Host information"
            };
            bool[] optionValues = { ballyDhcpUseCommHost, ballyDhcpUseCertHost };
            float optionY = 300f;
            for (int i = 0; i < optionLabels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(60f, optionY, 310f, 36f), optionLabels[i], 13,
                    new Color(1f, 0.95f, 0.55f, 1f));
                label.alignment = TextAnchor.MiddleRight;
                label.fontStyle = FontStyle.Bold;
                int index = i;
                CabinetButton(new Rect(382f, optionY, 36f, 36f), "",
                    "green-120x60", () => {
                        if (index == 0) ballyDhcpUseCommHost = !ballyDhcpUseCommHost;
                        else ballyDhcpUseCertHost = !ballyDhcpUseCertHost;
                        ballyNotice = "Local DHCP extension option toggled; SBox DHCP configuration is not modified.";
                        DrawCabinetPage();
                    });
                RawImage indicator = UiImage(cabinetScreen, new Rect(388f, optionY + 6f, 24f, 24f),
                    Texture2D.whiteTexture, "DHCP extension option indicator");
                indicator.color = optionValues[i] ? new Color32(40, 210, 40, 255) : new Color32(28, 60, 28, 255);
                indicator.raycastTarget = false;
                optionY += 52f;
            }
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Local DHCP extension option preview only; SBox DHCP extensions are not modified.";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "Local DHCP extension preview only; SBox DHCP extension configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Previous",
                "gold-120x60", CabinetBack);
        }

        private bool ballyPowerSavePreviewEnabled;

        private void DrawBallyPowerSavePage(float h)
        {

            // [NO_SBOX_SOURCE] Power Save Setup: local preview only; no verified algorithm-card power-save configuration source.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "Power save orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Power Save", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text statusLabel = UiText(cabinetScreen, new Rect(0f, 226f, width, 28f), "Power Save Status", 17, Color.white);
            statusLabel.alignment = TextAnchor.MiddleCenter;
            statusLabel.fontStyle = FontStyle.Bold;
            RawImage field = UiImage(cabinetScreen, new Rect(430f, 258f, 220f, 38f),
                Texture2D.whiteTexture, "Power save status field visual");
            field.color = Color.black;
            field.raycastTarget = false;
            UnityEngine.UI.Button fieldButton = UiButton(cabinetScreen,
                new Rect(430f, 258f, 220f, 38f), () => {
                ballyPowerSavePreviewEnabled = !ballyPowerSavePreviewEnabled;
                ballyNotice = "Local power-save preview only; SBox power-save settings are not modified.";
                DrawCabinetPage();
            });
            fieldButton.gameObject.name = "Power save status field";
            Text statusValue = UiText(cabinetScreen, new Rect(430f, 258f, 220f, 38f),
                ballyPowerSavePreviewEnabled ? "Enabled" : "Disabled", 18, Color.white);
            statusValue.alignment = TextAnchor.MiddleCenter;
            statusValue.fontStyle = FontStyle.Bold;
            Text headers = UiText(cabinetScreen, new Rect(0f, 314f, width, 28f),
                "Minutes   Seconds", 17, Color.white);
            headers.alignment = TextAnchor.MiddleCenter;
            headers.fontStyle = FontStyle.Bold;
            Text timeValue = UiText(cabinetScreen, new Rect(0f, 346f, width, 30f),
                "0  :  00", 18, Color.white);
            timeValue.alignment = TextAnchor.MiddleCenter;
            timeValue.fontStyle = FontStyle.Bold;
            Text hint = UiText(cabinetScreen, new Rect(100f, 660f, 880f, 32f),
                "Touch highlighted field to change power save settings.", 18, Color.white);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontStyle = FontStyle.Bold;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Local power-save preview only; SBox power-save configuration awaits integration.";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(485, h - 64, 118, 56), "Set Power\nSave",
                "red-120x60", () => {
                    ballyNotice = "Power-save settings are read-only locally; SBox power-save configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private string ballyRngCapturePreviewStatus = "Not Started";

        private void DrawBallyRngCaptureSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] RNG Capture Setup: local preview only; no verified algorithm-card RNG capture response is queried.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "RNG capture setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "RNG Capture Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels =
            {
                "Min Range", "Max Range", "Numbers Per Draw", "Exclusive",
                "Total Draws Requested", "Remaining Draws", "Capture Status"
            };
            string[] values =
            {
                "0", "4294967295", "10", "No", "10000", "10000", ballyRngCapturePreviewStatus
            };
            float y = 112f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(140f, y, 400f, 32f), labels[i], 18, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                RawImage field = UiImage(cabinetScreen, new Rect(690f, y, 190f, 32f),
                    Texture2D.whiteTexture, "RNG capture field");
                field.color = Color.black;
                Text value = UiText(cabinetScreen, new Rect(698f, y, 174f, 32f), values[i], 18, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                y += 50f;
            }
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Local RNG capture preview only; no hardware RNG capture is started.";
            UiText(cabinetScreen, new Rect(60f, 822f, 960f, 20f), note, 12,
                new Color(1f, 0.88f, 0.3f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(320, h - 64, 118, 56), "Start",
                "green-120x60", () => {
                    ballyRngCapturePreviewStatus = "Started";
                    ballyNotice = "Local RNG capture preview started; no hardware RNG capture is running.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(600, h - 64, 118, 56), "Stop",
                "red-120x60", () => {
                    ballyRngCapturePreviewStatus = "Stopped";
                    ballyNotice = "Local RNG capture preview stopped; no hardware RNG capture was started.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private int ballyBngSelectedRow = 3;

        private void DrawBallyBngSetupPage(float h)
        {

            // [NO_SBOX_SOURCE] BNG Setup: local host list/preview only; no verified algorithm-card BNG host configuration read/write reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallySetupBackgroundTexture(), "BNG setup orange background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "BNG Setup", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] headers = { "Type", "ID", "Status" };
            float[] headerX = { 80f, 500f, 780f };
            for (int i = 0; i < headers.Length; ++i)
            {
                Text header = UiText(cabinetScreen, new Rect(headerX[i], 48f, 220f, 26f),
                    headers[i], 15, Color.white);
                header.alignment = TextAnchor.MiddleLeft;
                header.fontStyle = FontStyle.Bold;
            }
            string[] types =
            {
                "BNGMapsCustom", "BNGMapsHigh", "BNGMapsLow", "ChallengeService", "ChatGroup",
                "IdService", "LocalBank", "LocalCluster", "MML", "MajorGroup", "MinorGroup",
                "PSS", "PrizeSaverService", "Room", "SBD"
            };
            for (int i = 0; i < types.Length; ++i)
            {
                float rowY = 78f + i * 32f;
                RawImage rowBackground = UiImage(cabinetScreen, new Rect(20f, rowY, 1040f, 30f),
                    Texture2D.whiteTexture, "BNG setup row visual");
                rowBackground.color = i == ballyBngSelectedRow
                    ? new Color32(18, 132, 18, 255) : new Color32(0, 0, 0, 255);
                rowBackground.raycastTarget = false;
                int rowIndex = i;
                UnityEngine.UI.Button rowButton = UiButton(cabinetScreen,
                    new Rect(20f, rowY, 1040f, 30f), () => {
                    ballyBngSelectedRow = rowIndex;
                    ballyNotice = "Local BNG selection preview; SBox BNG configuration is not modified.";
                    DrawCabinetPage();
                });
                rowButton.gameObject.name = "BNG setup row";
                Text typeText = UiText(cabinetScreen, new Rect(80f, rowY, 320f, 30f), types[i], 15, Color.white);
                typeText.alignment = TextAnchor.MiddleLeft;
                typeText.fontStyle = FontStyle.Bold;
                Text idText = UiText(cabinetScreen, new Rect(500f, rowY, 220f, 30f), "", 15, Color.white);
                idText.alignment = TextAnchor.MiddleLeft;
                Text statusText = UiText(cabinetScreen, new Rect(780f, rowY, 250f, 30f),
                    "<unassigned>", 15, Color.white);
                statusText.alignment = TextAnchor.MiddleRight;
                statusText.fontStyle = FontStyle.Bold;
            }
            RawImage detailsPanel = UiImage(cabinetScreen, new Rect(20f, 584f, 1040f, 276f),
                Texture2D.whiteTexture, "BNG setup details panel");
            detailsPanel.color = new Color32(126, 10, 10, 255);
            detailsPanel.raycastTarget = false;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "Local BNG host list preview only; SBox BNG configuration and host assignment are not modified.";
            UiText(cabinetScreen, new Rect(60f, 812f, 960f, 20f), note, 12,
                new Color(1f, 0.9f, 0.6f, 1f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(320, h - 64, 118, 56), "Edit\nSelected",
                "green-120x60", () => {
                    ballyNotice = "BNG setup is read-only locally; SBox BNG configuration is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(470, h - 64, 118, 56), "View/Edit\nHost",
                "green-120x60", () => {
                    ballyNotice = "BNG host editing awaits SBox integration; no host assignment is changed.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }
    }
}
