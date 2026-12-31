using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    // Diagnostics screens use the Alpha2 dark-red chrome with a grey beveled
    // two-column table, a yellow/red scroll indicator and red paging buttons.
    public sealed partial class RouletteGame
    {
        private static Texture2D ballyDiagnosticsBackgroundTexture;
        private static Texture2D ballyDiagnosticsRowTextureLight;
        private static Texture2D ballyDiagnosticsRowTextureDark;
        private float ballyVersionScrollOffset;
        private string ballyVersionScrollPath;
        private float ballyJurisdictionScrollOffset;
        private string ballyJurisdictionScrollPath;
        private float ballyLicenseScrollOffset;
        private string ballyLicenseScrollPath;

        private static Texture2D BallyDiagnosticsBackgroundTexture()
        {
            if (ballyDiagnosticsBackgroundTexture != null) return ballyDiagnosticsBackgroundTexture;
            Texture2D texture = new Texture2D(1, 128, TextureFormat.RGBA32, false);
            texture.name = "Bally diagnostics dark red gradient";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Color top = new Color32(140, 0, 0, 255);
            Color mid = new Color32(92, 0, 0, 255);
            Color bottom = new Color32(6, 0, 0, 255);
            for (int y = 0; y < 128; ++y)
            {
                float t = y / 127f;
                Color c = t < 0.65f ? Color.Lerp(bottom, mid, t / 0.65f) :
                    Color.Lerp(mid, top, (t - 0.65f) / 0.35f);
                texture.SetPixel(0, y, c);
            }
            texture.Apply(false, true);
            ballyDiagnosticsBackgroundTexture = texture;
            return texture;
        }

        private static Texture2D BallyDiagnosticsRowTexture(bool light)
        {
            Texture2D cached = light ? ballyDiagnosticsRowTextureLight : ballyDiagnosticsRowTextureDark;
            if (cached != null) return cached;
            Texture2D texture = new Texture2D(1, 32, TextureFormat.RGBA32, false);
            texture.name = light ? "Bally diagnostics light grey row" : "Bally diagnostics dark grey row";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            Color top = new Color32(light ? (byte)176 : (byte)160, light ? (byte)176 : (byte)160, light ? (byte)176 : (byte)160, 255);
            Color bottom = new Color32(light ? (byte)108 : (byte)92, light ? (byte)108 : (byte)92, light ? (byte)108 : (byte)92, 255);
            Color edge = new Color32(76, 76, 76, 255);
            for (int y = 0; y < 32; ++y)
            {
                Color c = y == 0 || y == 31 ? edge : Color.Lerp(bottom, top, y / 31f);
                texture.SetPixel(0, y, c);
            }
            texture.Apply(false, true);
            if (light) ballyDiagnosticsRowTextureLight = texture;
            else ballyDiagnosticsRowTextureDark = texture;
            return texture;
        }

        private void DrawBallyDiagnosticsTable(string[] leftLabels, string[] rightValues, float h)
        {
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Bally diagnostics red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Jurisdiction Limits", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            int count = Mathf.Min(leftLabels.Length, rightValues.Length);
            const float rowStep = 42f;
            const float rowHeight = 40f;
            const float viewportHeight = 670f;
            const float pageStep = 630f;
            const float trackTop = 140f;
            const float trackHeight = 596f;
            const float thumbHeight = 30f;
            float contentExtent = count > 0 ? (count - 1) * rowStep + rowHeight : 0f;
            float maxOffset = Mathf.Max(0f, contentExtent - viewportHeight);
            if (ballyJurisdictionScrollPath != cabinetPath)
            {
                ballyJurisdictionScrollPath = cabinetPath;
                ballyJurisdictionScrollOffset = 0f;
            }
            ballyJurisdictionScrollOffset = Mathf.Clamp(ballyJurisdictionScrollOffset, 0f, maxOffset);
            RectTransform viewport = UiRect(cabinetScreen, new Rect(20f, 108f, 960f, viewportHeight),
                "Jurisdiction scroll viewport");
            RawImage[] leftBars = new RawImage[count];
            RawImage[] rightBars = new RawImage[count];
            Text[] labels = new Text[count];
            Text[] values = new Text[count];
            for (int i = 0; i < count; ++i)
            {
                RawImage leftRow = UiImage(viewport, new Rect(0f, 0f, 480f, rowHeight),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Jurisdiction label row");
                leftRow.raycastTarget = false;
                RawImage rightRow = UiImage(viewport, new Rect(486f, 0f, 480f, rowHeight),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Jurisdiction value row");
                rightRow.raycastTarget = false;
                Text label = UiText(viewport, new Rect(4f, 0f, 472f, rowHeight), leftLabels[i], 16, Color.white);
                label.alignment = TextAnchor.MiddleCenter;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(viewport, new Rect(490f, 0f, 472f, rowHeight), rightValues[i], 16, Color.white);
                value.alignment = TextAnchor.MiddleCenter;
                value.fontStyle = FontStyle.Bold;
                leftBars[i] = leftRow;
                rightBars[i] = rightRow;
                labels[i] = label;
                values[i] = value;
            }
            Action<float> applyScroll = offset => {
                for (int i = 0; i < leftBars.Length; ++i)
                {
                    float rowTop = i * rowStep - offset;
                    float visTop = Mathf.Max(rowTop, 0f);
                    float visBottom = Mathf.Min(rowTop + rowHeight, viewportHeight);
                    bool visible = visBottom > visTop;
                    leftBars[i].gameObject.SetActive(visible);
                    rightBars[i].gameObject.SetActive(visible);
                    if (visible)
                    {
                        leftBars[i].rectTransform.anchoredPosition = new Vector2(0f, -visTop);
                        leftBars[i].rectTransform.sizeDelta = new Vector2(480f, visBottom - visTop);
                        rightBars[i].rectTransform.anchoredPosition = new Vector2(486f, -visTop);
                        rightBars[i].rectTransform.sizeDelta = new Vector2(480f, visBottom - visTop);
                    }
                    bool full = rowTop >= 0f && rowTop + rowHeight <= viewportHeight;
                    labels[i].gameObject.SetActive(full);
                    values[i].gameObject.SetActive(full);
                    if (full)
                    {
                        labels[i].rectTransform.anchoredPosition = new Vector2(4f, -rowTop);
                        values[i].rectTransform.anchoredPosition = new Vector2(490f, -rowTop);
                    }
                }
            };
            applyScroll(ballyJurisdictionScrollOffset);
            RawImage scrollTrack = UiImage(cabinetScreen, new Rect(1014f, trackTop, 8f, trackHeight),
                Texture2D.whiteTexture, "Jurisdiction scroll track");
            scrollTrack.color = new Color32(190, 16, 16, 255);
            scrollTrack.raycastTarget = false;
            float progress = maxOffset > 0f ? ballyJurisdictionScrollOffset / maxOffset : 0f;
            float thumbY = Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, progress);
            RawImage scrollThumb = UiImage(cabinetScreen, new Rect(1010f, thumbY, 16f, thumbHeight),
                Texture2D.whiteTexture, "Jurisdiction scroll thumb");
            scrollThumb.color = new Color32(255, 205, 0, 255);
            scrollThumb.raycastTarget = false;
            Button dragSurface = UiButton(cabinetScreen, new Rect(998f, 132f, 44f, 616f), () => { });
            dragSurface.gameObject.name = "Jurisdiction scroll drag surface";
            dragSurface.gameObject.AddComponent<RouletteVerticalSliderDrag>().Configure(
                dragSurface, (RectTransform)dragSurface.transform, normalized => {
                    if (PcGameOrdinaryInputBlocked) return;
                    ballyJurisdictionScrollOffset = Mathf.Clamp((1f - normalized) * maxOffset, 0f, maxOffset);
                    applyScroll(ballyJurisdictionScrollOffset);
                    float dragProgress = maxOffset > 0f ? ballyJurisdictionScrollOffset / maxOffset : 0f;
                    scrollThumb.rectTransform.anchoredPosition = new Vector2(
                        1010f, -Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, dragProgress));
                });
            UiText(cabinetScreen, new Rect(20f, 790f, 960f, 16f),
                "SBox jurisdiction table unavailable  ·  local profile limits shown where available", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(250, h - 64, 118, 56), "Page Up",
                "red-120x60", () => {
                    ballyJurisdictionScrollOffset = Mathf.Clamp(ballyJurisdictionScrollOffset - pageStep, 0f, maxOffset);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(670, h - 64, 118, 56), "Page Down",
                "red-120x60", () => {
                    ballyJurisdictionScrollOffset = Mathf.Clamp(ballyJurisdictionScrollOffset + pageStep, 0f, maxOffset);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyJurisdictionLimitsPage(float h)
        {

            // [NO_SBOX_SOURCE] Jurisdiction Limits: no verified algorithm-card jurisdiction table or limit codes; only local profile/session and SBox Roulette Hello values are sourced, other cells stay dashed.
            var profile = session != null ? session.Profile : null;
            long denom = session != null && session.Denomination > 0 ? session.Denomination : 1;
            string maxBpl = profile != null ? BallyAccountingMoney(BallyAccountingCents(profile.MaximumSpotBet, denom)) : "—";
            string maxBet = profile != null ? BallyAccountingMoney(BallyAccountingCents(profile.MaximumTotalBet, denom)) : "—";
            string[] firstLabels =
            {
                "PartNumber", "JurisdictionName", "MeterConfig", "BankMeterAddLimit",
                "BankMeterTransferLimit", "DefaultHardMeterIncrement", "MinReelSpinMs",
                "MaxLinesLimit", "MinLinesLimit", "MaxBPLLimit", "MinBPLLimit",
                "DoubleUpChancesLimit", "DoubleUpBetLimit", "MaxBetLimit", "MaxWinLimit"
            };
            string[] firstValues =
            {
                "—", "—", "—", "—", "—", "—", "—", "—", "—", maxBpl, "—", "—", "—", maxBet, "—"
            };
            string[] secondLabels =
            {
                "Source", "Profile ID", "Paytable ID", "Profile / Paytable",
                "Minimum RTP", "Maximum RTP", "Max Spot Bet", "Max Total Bet",
                "Denominations", "Current Credit", "Current Denomination", "Current Chip",
                "Current Total Bet", "Session Rounds", "SBox Hello Limits", "SBox Hello Capture"
            };
            string denominators = "—";
            if (profile != null && profile.Denominations != null)
                denominators = string.Join(", ", profile.Denominations
                    .Select(d => d.ToString(CultureInfo.InvariantCulture)).ToArray());
            string[] secondValues =
            {
                ballyHelloCaptured ? "SBox roulette hello + local session" : "Local roulette session profile",
                profile != null && !string.IsNullOrEmpty(profile.Id) ? profile.Id : "—",
                profile != null && !string.IsNullOrEmpty(profile.PaytableId) ? profile.PaytableId : "—",
                profile != null ? (profile.Id + " / " + profile.PaytableId) : "—",
                profile != null ? profile.MinimumRtp.ToString("0.###", CultureInfo.InvariantCulture) + " %" : "—",
                profile != null ? profile.MaximumRtp.ToString("0.###", CultureInfo.InvariantCulture) + " %" : "—",
                profile != null ? profile.MaximumSpotBet.ToString(CultureInfo.InvariantCulture) : "—",
                profile != null ? profile.MaximumTotalBet.ToString(CultureInfo.InvariantCulture) : "—",
                denominators,
                BallyAccountingMoney(BallyAccountingCents(session != null ? session.Credit : 0, denom)),
                denom.ToString(CultureInfo.InvariantCulture),
                session != null ? session.Chip.ToString(CultureInfo.InvariantCulture) : "—",
                BallyAccountingMoney(BallyAccountingCents(session != null ? session.TotalBet : 0, denom)),
                session != null ? session.Rounds.ToString(CultureInfo.InvariantCulture) : "—",
                ballyHelloCaptured
                    ? "Spot " + ballyHelloMaximumSpotBet + "  ·  Total " + ballyHelloMaximumTotalBet +
                        "  ·  Profile " + ballyHelloProfile
                    : "Not captured",
                ballyHelloCaptured
                    ? "MathRev " + ballyHelloMathRevision + "  ·  Cap 0x" +
                        ballyHelloCapabilities.ToString("X8") + "  ·  Records " +
                        ballyHelloRecordCount + "  ·  Coin " + ballyHelloCoinValue
                    : "Not captured"
            };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null && TryBallyBoardState(out var shown))
            {
                var hello = CardWords(20100);
                secondValues[0] = "SBox 20100 / 20105";
                secondValues[1] = hello[5].ToString();
                secondValues[6] = hello[10].ToString();
                secondValues[7] = hello[11].ToString();
                secondValues[9] = shown.Credit.ToString();
                secondValues[10] = "Index " + shown.DenominationIndex;
                secondValues[12] = shown.TotalBet.ToString();
                secondValues[13] = shown.Rounds.ToString();
            }
#endif
            string[] labels = new string[firstLabels.Length + secondLabels.Length];
            string[] values = new string[firstValues.Length + secondValues.Length];
            Array.Copy(firstLabels, 0, labels, 0, firstLabels.Length);
            Array.Copy(secondLabels, 0, labels, firstLabels.Length, secondLabels.Length);
            Array.Copy(firstValues, 0, values, 0, firstValues.Length);
            Array.Copy(secondValues, 0, values, firstValues.Length, secondValues.Length);
            DrawBallyDiagnosticsTable(labels, values, h);
        }

        private void DrawBallyVersionSummaryPage(float h)
        {

            // [NO_SBOX_SOURCE] Version Summary: BIOS/Jurisdiction/MS/LICENSE_MGMT rows have no verified algorithm-card response; only cmd 54 SBox firmware, 20001 status and local OS/application/device/profile values are sourced (Sandbox cmd 64 exists but is not wired here).
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Bally version summary red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Version Summary", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            string[] headers = { "ModuleName", "Part Number", "SHA1/Description" };
            float[] headerX = { 92f, 420f, 725f };
            for (int i = 0; i < headers.Length; ++i)
            {
                Text header = UiText(cabinetScreen, new Rect(headerX[i], 78f, 300f, 24f), headers[i], 15, Color.white);
                header.alignment = i == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleLeft;
                header.fontStyle = FontStyle.Bold;
            }

            const int totalPages = 2;
            const float pageStep = 480f;
            const float trackTop = 144f;
            const float trackHeight = 476f;
            const float thumbHeight = 30f;
            if (ballyVersionScrollPath != cabinetPath)
            {
                ballyVersionScrollPath = cabinetPath;
                ballyVersionScrollOffset = 0f;
            }
            float maxOffset = pageStep * (totalPages - 1);
            ballyVersionScrollOffset = Mathf.Clamp(ballyVersionScrollOffset, 0f, maxOffset);
            int page = Mathf.Clamp(Mathf.RoundToInt(ballyVersionScrollOffset / pageStep), 0, totalPages - 1);
            cabinetPage = page;
            string profileId = session != null && session.Profile != null && !string.IsNullOrEmpty(session.Profile.Id)
                ? session.Profile.Id : "—";
            string paytableId = session != null && session.Profile != null && !string.IsNullOrEmpty(session.Profile.PaytableId)
                ? session.Profile.PaytableId : "—";
            string[][] firstRows =
            {
                new[] { "BIOS", "—", "SBox BIOS version unavailable" },
                new[] { "Jurisdiction", "—", "SBox jurisdiction package unavailable" },
                new[] { "OS", SystemInfo.operatingSystem, "Unity " + Application.unityVersion },
                new[] { "MS", "—", "SBox media server version unavailable" },
                new[] { "LICENSE_MGMT", "—", "SBox license manager unavailable" },
                new[] { "GAME", profileId, "Paytable " + paytableId },
                new[] { "ROULETTEDELUXESZ_EN_US", Application.version, Application.productName },
                new[] { "OS / Device", SystemInfo.deviceModel, SystemInfo.deviceType.ToString() }
            };
            string[][] secondRows =
            {
                new[] { "Application", Application.productName, Application.identifier },
                new[] { "Version", Application.version, "Unity " + Application.unityVersion },
                new[] { "Device Model", SystemInfo.deviceModel, SystemInfo.deviceType.ToString() },
                new[] { "Operating System", SystemInfo.operatingSystem, "Processor count " + SystemInfo.processorCount },
                new[] { "Memory", SystemInfo.systemMemorySize + " MB", "Graphics " + SystemInfo.graphicsMemorySize + " MB" },
                new[] { "Processor", SystemInfo.processorType, SystemInfo.processorCount + " logical cores" },
                new[] { "Profile", profileId, "Paytable " + paytableId },
                new[]
                {
                    "SBox Firmware",
                    BallyCardVersionText,
                    (BallyCardVersionText != "—" ? "Card cmd 54 software version" : "No cmd 54 version yet") +
                    (BallyCardStatusFresh
                        ? " · 20001 activation " + BallyCardActivationCode +
                          " · machine ID " + (BallyCardMachineIdReady ? "set" : "not set")
                        : " · no fresh 20001 status")
                }
            };
#if UNITY_ANDROID && !UNITY_EDITOR
            if (pageShown != null)
            {
                var version = new string(Array.ConvertAll(CardWords(54), v => (char)v)).TrimEnd((char)0);
                var config = CardWords(20002);
                secondRows[secondRows.Length-2][1] = CardWords(20100)[5].ToString();
                secondRows[secondRows.Length-1] = new[] { "SBox Firmware", version,
                    "Activation " + BallyCardActivationCode + " / ID set " + (BallyCardMachineIdReady ? "Y" : "N") + " / lock " + config[15] };
            }
#endif
            string[][] rows = new string[firstRows.Length + secondRows.Length][];
            Array.Copy(firstRows, 0, rows, 0, firstRows.Length);
            Array.Copy(secondRows, 0, rows, firstRows.Length, secondRows.Length);
            RectTransform viewport = UiRect(cabinetScreen, new Rect(80f, 112f, 880f, 480f),
                "Version summary scroll viewport");
            float[] cellsX = { 12f, 340f, 645f };
            float[] cellsW = { 320f, 296f, 225f };
            RawImage[] rowBars = new RawImage[rows.Length];
            Text[][] rowCells = new Text[rows.Length][];
            for (int i = 0; i < rows.Length; ++i)
            {
                RawImage row = UiImage(viewport, new Rect(0f, 0f, 880f, 56f),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Version summary row");
                row.raycastTarget = false;
                rowBars[i] = row;
                string[] cells = rows[i];
                rowCells[i] = new Text[3];
                for (int c = 0; c < 3; ++c)
                {
                    Text cell = UiText(viewport, new Rect(cellsX[c], 0f, cellsW[c], 56f),
                        cells[c], c == 0 ? 15 : 13, Color.white);
                    cell.alignment = TextAnchor.MiddleLeft;
                    cell.fontStyle = FontStyle.Bold;
                    cell.horizontalOverflow = HorizontalWrapMode.Wrap;
                    cell.verticalOverflow = VerticalWrapMode.Truncate;
                    rowCells[i][c] = cell;
                }
            }
            Action<float> applyScroll = offset => {
                for (int i = 0; i < rowBars.Length; ++i)
                {
                    float rowTop = i * 60f - offset;
                    float visTop = Mathf.Max(rowTop, 0f);
                    float visBottom = Mathf.Min(rowTop + 56f, 480f);
                    bool visible = visBottom > visTop;
                    rowBars[i].gameObject.SetActive(visible);
                    if (visible)
                    {
                        rowBars[i].rectTransform.anchoredPosition = new Vector2(0f, -visTop);
                        rowBars[i].rectTransform.sizeDelta = new Vector2(880f, visBottom - visTop);
                    }
                    bool full = rowTop >= 0f && rowTop + 56f <= 480f;
                    for (int c = 0; c < rowCells[i].Length; ++c)
                    {
                        rowCells[i][c].gameObject.SetActive(full);
                        if (full)
                            rowCells[i][c].rectTransform.anchoredPosition =
                                new Vector2(cellsX[c], -rowTop);
                    }
                }
            };
            applyScroll(ballyVersionScrollOffset);
            RawImage scrollTrack = UiImage(cabinetScreen, new Rect(1014f, trackTop, 8f, trackHeight),
                Texture2D.whiteTexture, "Version summary scroll track");
            scrollTrack.color = new Color32(190, 16, 16, 255);
            scrollTrack.raycastTarget = false;
            float progress = maxOffset > 0f ? ballyVersionScrollOffset / maxOffset : 0f;
            float thumbY = Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, progress);
            RawImage scrollThumb = UiImage(cabinetScreen, new Rect(1010f, thumbY, 16f, thumbHeight),
                Texture2D.whiteTexture, "Version summary scroll thumb");
            scrollThumb.color = new Color32(255, 205, 0, 255);
            scrollThumb.raycastTarget = false;
            Text pageLabel = UiText(cabinetScreen, new Rect(0f, 832f, width, 22f),
                "Page " + (page + 1) + " of 2", 14, Color.white);
            pageLabel.alignment = TextAnchor.MiddleCenter;
            pageLabel.fontStyle = FontStyle.Bold;
            Button scrollSurface = UiButton(cabinetScreen, new Rect(998f, 132f, 44f, 508f), () => { });
            scrollSurface.gameObject.name = "Version summary scroll drag surface";
            scrollSurface.gameObject.AddComponent<RouletteVerticalSliderDrag>().Configure(
                scrollSurface, (RectTransform)scrollSurface.transform, normalized => {
                    if (PcGameOrdinaryInputBlocked) return;
                    ballyVersionScrollOffset = Mathf.Clamp((1f - normalized) * maxOffset, 0f, maxOffset);
                    applyScroll(ballyVersionScrollOffset);
                    float dragProgress = maxOffset > 0f ? ballyVersionScrollOffset / maxOffset : 0f;
                    scrollThumb.rectTransform.anchoredPosition = new Vector2(
                        1010f, -Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, dragProgress));
                    int pageNow = Mathf.Clamp(
                        Mathf.RoundToInt(ballyVersionScrollOffset / pageStep), 0, totalPages - 1);
                    cabinetPage = pageNow;
                    pageLabel.text = "Page " + (pageNow + 1) + " of 2";
                });
            UiText(cabinetScreen, new Rect(80f, 800f, 880f, 16f),
                "SBox algorithm card version via cmd 54  ·  firmware/license packages unavailable", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(290, h - 64, 118, 56), "Up",
                "gold-120x60", () => {
                    ballyVersionScrollOffset = Mathf.Clamp(ballyVersionScrollOffset - pageStep, 0f, maxOffset);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(660, h - 64, 118, 56), "Down",
                "gold-120x60", () => {
                    ballyVersionScrollOffset = Mathf.Clamp(ballyVersionScrollOffset + pageStep, 0f, maxOffset);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyBillValidatorTestPage(float h)
        {

            // [NO_SBOX_SOURCE] Bill Validator active testing is unavailable. Status only, via 20502.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Bill validator test red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Bill Validator Test", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text message = UiText(cabinetScreen, new Rect(0, 458f, width, 40f),
                "20502 · " + BallyCardChannelRules.SasStatusText("Bill Validator Test", CurrentSasStatus()) + " · Read only", 19,
                new Color(1f, 0.84f, 0.08f, 1f));
            message.alignment = TextAnchor.MiddleCenter;
            message.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyPrinterTestPage(float h)
        {

            // [NO_SBOX_SOURCE] Printer active testing is unavailable. Status only, via 20502.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Printer test red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Printer Test", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text message = UiText(cabinetScreen, new Rect(0, 458f, width, 40f),
                "20502 · " + BallyCardChannelRules.SasStatusText("Printer Test", CurrentSasStatus()) + " · Read only", 19,
                new Color(1f, 0.84f, 0.08f, 1f));
            message.alignment = TextAnchor.MiddleCenter;
            message.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyCabinetInputsPage(float h)
        {

            // [NO_SBOX_SOURCE] Cabinet Inputs/Outputs: 40001 provides input bits and printer/bill state; 20001 adds card status; Hopper Full and outputs (candle/general/button lamps, SBox output state) have no verified source.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Cabinet inputs red background");
            background.raycastTarget = false;
            bool outputs = cabinetPage % 2 != 0;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38),
                outputs ? "Cabinet Outputs" : "Cabinet Inputs", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            List<BallyAccountingLine> rows = new List<BallyAccountingLine>();
            if (!outputs)
            {
                bool recent = Time.unscaledTime - cabinetInputTime <= 1f;
                int high = cabinetInputHigh, low = cabinetInputLow;
                int printer = cabinetPrinterState, bill = cabinetBillState;
#if UNITY_ANDROID && !UNITY_EDITOR
                if (pageShown != null)
                {
                    var input = CardWords(40001);
                    high = input[11]; low = input[10]; printer = input[5]; bill = input[6];
                    recent = true;
                }
#endif
                rows.Add(new BallyAccountingLine("Hopper Full", "—"));
                rows.Add(new BallyAccountingLine("SBox Input State",
                    recent ? "0x" + ((uint)high).ToString("X8") + " / 0x" + ((uint)low).ToString("X8")
                        : "No recent SBox input packet"));
                rows.Add(new BallyAccountingLine("Printer Status",
                    recent ? printer.ToString() : "—"));
                rows.Add(new BallyAccountingLine("Bill Acceptor Status",
                    recent ? bill.ToString() : "—"));
                rows.Add(new BallyAccountingLine("SBox Packet Source", "40001 (read-only)"));
                if (BallyCardStatusFresh)
                {
                    rows.Add(new BallyAccountingLine("Algorithm Card Status",
                        "Activation " + BallyCardActivationCode + " · Machine ID " +
                        (BallyCardMachineIdReady ? "set" : "not set")));
                    rows.Add(new BallyAccountingLine("Card Printer / Players",
                        BallyCardPrinterState + " / " + BallyCardPlayerCountValue));
                    rows.Add(new BallyAccountingLine("Card Jackpot / Remain",
                        BallyCardJackpotValue + " / " + BallyCardRemainMinutes + " min"));
                    rows.Add(new BallyAccountingLine("Card WinLock", BallyCardWinLockValue.ToString()));
                }
            }
            else
            {
                rows.Add(new BallyAccountingLine("Candle 1 / 2", "— / —"));
                rows.Add(new BallyAccountingLine("General Lamp", "—"));
                rows.Add(new BallyAccountingLine("Button Lamps", "—"));
                rows.Add(new BallyAccountingLine("SBox Output State", "No recent read-only output packet"));
            }
            float y = 162f;
            for (int i = 0; i < rows.Count; ++i)
            {
                BallyAccountingLine row = rows[i];
                Text label = UiText(cabinetScreen, new Rect(70f, y, 230f, 28f), row.label, 15, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(278f, y, 520f, 28f), row.value, 15, Color.white);
                value.alignment = TextAnchor.MiddleLeft;
                value.fontStyle = FontStyle.Bold;
                y += 36f;
            }
            string note = outputs
                ? "Note: Some outputs shown may not be present on this machine."
                : "Note: Some inputs shown may not be present on this machine.";
            Text noteText = UiText(cabinetScreen, new Rect(0f, 570f, width, 26f), note, 14,
                new Color(1f, 1f, 1f, 0.92f));
            noteText.alignment = TextAnchor.MiddleCenter;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(575, h - 64, 118, 56), "Next\npage",
                "red-120x60", () => {
                    cabinetPage = outputs ? 0 : 1;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyVideoDiagnosticsPage(float h)
        {

            // [NO_SBOX_SOURCE] Video Diagnostics: no verified algorithm-card video test response; only a local color test patch is shown and no SBox video test is issued.
            float width = cabinetScreen.rect.width;
            int index = Mathf.Abs(ballyVideoPatternIndex) % ballyVideoColors.Length;
            string[] names = { "White", "Red", "Green", "Blue", "Black" };
            if (ballyVideoFullScreen)
            {
                RawImage fullScreen = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                    Texture2D.whiteTexture, "Video full-screen colour display");
                fullScreen.color = ballyVideoColors[index];
                fullScreen.raycastTarget = false;
                Text fullTitle = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Video Diagnostics - Full Screen",
                    25, index == 0 ? Color.black : Color.white);
                fullTitle.alignment = TextAnchor.MiddleCenter;
                fullTitle.fontStyle = FontStyle.Bold;
                CabinetButton(new Rect(width - 232, h - 64, 220, 56), "Exit Full Screen",
                    "gold-120x60", () => { ballyVideoFullScreen = false; DrawCabinetPage(); });
                return;
            }
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Video diagnostics red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Video Diagnostics", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            Text patternLabel = UiText(cabinetScreen, new Rect(70f, 96f, 500f, 30f),
                "Selected colour: " + names[index % names.Length], 19, Color.white);
            patternLabel.alignment = TextAnchor.MiddleLeft;
            patternLabel.fontStyle = FontStyle.Bold;
            RawImage patch = UiImage(cabinetScreen, new Rect(70f, 150f, 300f, 180f),
                Texture2D.whiteTexture, "Local video test patch");
            patch.color = ballyVideoColors[index];
            patch.raycastTarget = false;
            UiText(cabinetScreen, new Rect(70f, 352f, 700f, 26f),
                "Local colour test patch on this display; no SBox video test is issued.", 14,
                new Color(1f, 1f, 1f, 0.85f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(430, h - 64, 150, 56), "Select\nColour",
                "red-120x60", () => {
                    ballyVideoPatternIndex = (ballyVideoPatternIndex + 1) % ballyVideoColors.Length;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(600, h - 64, 190, 56), "Show\nFull Screen",
                "red-120x60", () => {
                    ballyVideoFullScreen = true;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallySoundDiagnosticPage(float h)
        {

            // [NO_SBOX_SOURCE] Sound Diagnostics: no verified algorithm-card sound telemetry response; the page only reads local test audio resources.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Sound diagnostic red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Sound Diagnostic", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] labels = { "Test Sound", "Audio Source" };
            string[] values = { "CabinetMenu/test-sound", audioSource != null ? "Ready" : "Unavailable" };
            float y = 130f;
            for (int i = 0; i < labels.Length; ++i)
            {
                RawImage row = UiImage(cabinetScreen, new Rect(60f, y, 920f, 44f),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Sound diagnostic row");
                row.raycastTarget = false;
                Text label = UiText(cabinetScreen, new Rect(76f, y, 320f, 44f), labels[i], 17, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(400f, y, 566f, 44f), values[i], 16, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                y += 50f;
            }
            Text hint = UiText(cabinetScreen, new Rect(0f, 460f, width, 28f),
                "Press Play Test Sound to verify local audio output.", 17, new Color(1f, 0.84f, 0.08f, 1f));
            hint.alignment = TextAnchor.MiddleCenter;
            hint.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(575, h - 64, 118, 56), "Play\nTest Sound",
                "red-120x60", PlayBallyTestSound);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyGameDiagnosticsPage(float h)
        {

            // [NO_SBOX_SOURCE] Game Diagnostics: local roulette session/hello state is shown where available; algorithm-card-only fields without a verified reply stay unavailable/dashed.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Game diagnostics red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Game Diagnostics", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            var page = new BallyPage { title = "Game Diagnostics" };
            AddBallyGameDiagnostics(page);
            int count = Mathf.Min(14, page.rows.Count);
            float y = 100f;
            for (int i = 0; i < count; ++i)
            {
                RawImage row = UiImage(cabinetScreen, new Rect(60f, y, 920f, 40f),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Game diagnostic row");
                row.raycastTarget = false;
                Text label = UiText(cabinetScreen, new Rect(76f, y, 300f, 40f),
                    page.rows[i].label, 14, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(380f, y, 580f, 40f),
                    page.rows[i].value, 14, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                y += 42f;
            }
            UiText(cabinetScreen, new Rect(60f, 790f, 920f, 16f),
                "Read-only local session/board state  ·  active game test commands await SBox API", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private static void BallyReadMemoryInfo(out long totalKb, out long availableKb, out string source)
        {
            totalKb = 0;
            availableKb = 0;
            source = "";
            try
            {
                if (System.IO.File.Exists("/proc/meminfo"))
                {
                    long memTotal = 0, memAvailable = 0, memFree = 0, buffers = 0, cached = 0;
                    string[] lines = System.IO.File.ReadAllLines("/proc/meminfo");
                    for (int i = 0; i < lines.Length; ++i)
                    {
                        string[] parts = lines[i].Split(new[] { ' ', '\t', ':' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 2) continue;
                        long value;
                        if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out value)) continue;
                        if (parts[0] == "MemTotal") memTotal = value;
                        else if (parts[0] == "MemAvailable") memAvailable = value;
                        else if (parts[0] == "MemFree") memFree = value;
                        else if (parts[0] == "Buffers") buffers = value;
                        else if (parts[0] == "Cached") cached = value;
                    }
                    if (memTotal > 0)
                    {
                        totalKb = memTotal;
                        availableKb = memAvailable > 0 ? memAvailable :
                            memFree > 0 ? memFree + buffers + cached : 0;
                        source = "Linux /proc/meminfo";
                        return;
                    }
                }
            }
            catch (Exception)
            {
                // Fall through to the Unity SystemInfo total-memory fallback.
            }
            if (SystemInfo.systemMemorySize > 0)
            {
                totalKb = (long)SystemInfo.systemMemorySize * 1024L;
                source = "Unity SystemInfo";
            }
        }

        private void DrawBallyMemoryDiagnosticsPage(float h)
        {
            // [NO_SBOX_SOURCE] Memory Diagnostics: local Linux /proc/meminfo and Unity SystemInfo only; no algorithm-card memory-test reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Memory diagnostics red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Memory Diagnostics Info", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            long totalKb, availableKb;
            string source;
            BallyReadMemoryInfo(out totalKb, out availableKb, out source);
            string totalText = totalKb > 0
                ? totalKb.ToString(CultureInfo.InvariantCulture) + " (KBytes)" : "—";
            string availableText = availableKb > 0
                ? availableKb.ToString(CultureInfo.InvariantCulture) + " (KBytes)" : "—";
            string[] labels = { "Memory Total", "Memory Available" };
            string[] values = { totalText, availableText };
            float y = 132f;
            for (int i = 0; i < labels.Length; ++i)
            {
                Text label = UiText(cabinetScreen, new Rect(70f, y, 500f, 28f), labels[i], 16, Color.white);
                label.alignment = TextAnchor.MiddleLeft;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(560f, y, 430f, 28f), values[i], 16, Color.white);
                value.alignment = TextAnchor.MiddleRight;
                value.fontStyle = FontStyle.Bold;
                y += 48f;
            }
            string note = !string.IsNullOrEmpty(source)
                ? "Read-only memory telemetry from " + source +
                    (availableKb > 0 ? "" : "  ·  available memory unavailable")
                : "Memory telemetry unavailable on this runtime";
            UiText(cabinetScreen, new Rect(60f, 842f, 960f, 16f), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private static List<string> BallyReadComPortDiagnostics(out string source)
        {
            List<string> rows = new List<string>();
            source = "";
            try
            {
                if (System.IO.File.Exists("/proc/tty/driver/serial"))
                {
                    string[] lines = System.IO.File.ReadAllLines("/proc/tty/driver/serial");
                    for (int i = 0; i < lines.Length; ++i)
                    {
                        string line = lines[i];
                        int colon = line.IndexOf(':');
                        if (colon <= 0) continue;
                        int port;
                        if (!int.TryParse(line.Substring(0, colon).Trim(), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out port)) continue;
                        string[] tokens = line.Substring(colon + 1).Split(new[] { ' ', '\t' },
                            StringSplitOptions.RemoveEmptyEntries);
                        bool hasTx = false, hasRx = false;
                        long tx = 0, rx = 0;
                        List<string> flags = new List<string>();
                        for (int t = 0; t < tokens.Length; ++t)
                        {
                            string token = tokens[t];
                            long value;
                            if (token.StartsWith("tx:", StringComparison.Ordinal) &&
                                long.TryParse(token.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out value))
                            { tx = value; hasTx = true; }
                            else if (token.StartsWith("rx:", StringComparison.Ordinal) &&
                                long.TryParse(token.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out value))
                            { rx = value; hasRx = true; }
                            else if (token == "RTS" || token == "CTS" || token == "DTR" ||
                                token == "DSR" || token == "CD" || token == "RI")
                                flags.Add(token);
                        }
                        if (!hasTx || !hasRx) continue;
                        rows.Add("ttyS" + port.ToString(CultureInfo.InvariantCulture) +
                            ": tx: " + tx.ToString(CultureInfo.InvariantCulture) +
                            " rx: " + rx.ToString(CultureInfo.InvariantCulture) + " " +
                            (flags.Count == 0 ? "—" : string.Join("|", flags.ToArray())));
                    }
                    if (rows.Count > 0)
                    {
                        source = "Linux /proc/tty/driver/serial";
                        return rows;
                    }
                }
            }
            catch (Exception)
            {
                // Fall back to the read-only device node list below.
            }
            try
            {
                if (System.IO.Directory.Exists("/dev"))
                {
                    string[] patterns = { "ttyS*", "ttyUSB*", "ttyACM*" };
                    for (int p = 0; p < patterns.Length; ++p)
                    {
                        string[] nodes = System.IO.Directory.GetFiles("/dev", patterns[p]);
                        Array.Sort(nodes, StringComparer.Ordinal);
                        for (int i = 0; i < nodes.Length; ++i)
                        {
                            string name = System.IO.Path.GetFileName(nodes[i]);
                            if (string.IsNullOrEmpty(name)) continue;
                            rows.Add(name + ": tx: — rx: —");
                        }
                    }
                }
            }
            catch (Exception)
            {
                // No readable device-node list on this runtime.
            }
            if (rows.Count > 0) source = "Linux /dev tty nodes";
            return rows;
        }

        private void DrawBallyComPortDiagnosticsPage(float h)
        {
            // [NO_SBOX_SOURCE] Com Port Diagnostics: local Linux serial/tty paths only; no algorithm-card serial-test reply.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Com port diagnostics red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Com Port Diagnostics", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            string source;
            List<string> rows = BallyReadComPortDiagnostics(out source);
            if (rows.Count == 0)
            {
                Text empty = UiText(cabinetScreen, new Rect(30f, 120f, 960f, 26f),
                    "No serial port telemetry available on this runtime", 15, Color.white);
                empty.alignment = TextAnchor.MiddleLeft;
                empty.fontStyle = FontStyle.Bold;
            }
            else
            {
                int count = Mathf.Min(rows.Count, 17);
                float y = 120f;
                for (int i = 0; i < count; ++i)
                {
                    Text row = UiText(cabinetScreen, new Rect(30f, y, 1000f, 24f), rows[i], 13, Color.white);
                    row.alignment = TextAnchor.MiddleLeft;
                    row.fontStyle = FontStyle.Bold;
                    y += 34f;
                }
            }
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : !string.IsNullOrEmpty(source)
                    ? "Read-only serial telemetry from " + source
                    : "Read-only serial diagnostics  ·  SBox serial telemetry unavailable";
            UiText(cabinetScreen, new Rect(30f, 842f, 960f, 16f), note, 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(300, h - 64, 118, 56), "Analyzer",
                "gold-120x60", () => {
                    ballyNotice = "Local analyzer snapshot refreshed; no hardware port test is started.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyLicenseManagementPage(float h)
        {

            // [NO_SBOX_SOURCE] License Management: no verified algorithm-card license query/reply; feature state and license inventory are unavailable locally and no write is issued.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "License management red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "License Management", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            Text requirement = UiText(cabinetScreen, new Rect(60f, 72f, 320f, 24f),
                "Licensing Requirement Met", 14, Color.white);
            requirement.alignment = TextAnchor.MiddleLeft;
            requirement.fontStyle = FontStyle.Bold;
            RawImage indicator = UiImage(cabinetScreen, new Rect(390f, 75f, 16f, 16f),
                Texture2D.whiteTexture, "License requirement unknown indicator");
            indicator.color = new Color(0.94f, 0.69f, 0.12f, 1f);
            indicator.raycastTarget = false;
            Text requirementState = UiText(cabinetScreen, new Rect(414f, 70f, 300f, 26f),
                "Unknown (SBox unavailable)", 12, new Color(1f, 0.86f, 0.55f, 1f));
            requirementState.alignment = TextAnchor.MiddleLeft;

            Text featuresHeader = UiText(cabinetScreen, new Rect(70f, 106f, 440f, 24f),
                "Features", 14, Color.white);
            featuresHeader.alignment = TextAnchor.MiddleCenter;
            featuresHeader.fontStyle = FontStyle.Bold;
            Text statusHeader = UiText(cabinetScreen, new Rect(514f, 106f, 440f, 24f),
                "Status", 14, Color.white);
            statusHeader.alignment = TextAnchor.MiddleCenter;
            statusHeader.fontStyle = FontStyle.Bold;

            string[] features = { "Bank Controller", "BAL_246489", "BAL_TNP366" };
            int rowCount = Mathf.Max(11, features.Length);
            const float rowStep = 46f;
            const float rowHeight = 44f;
            const float viewportHeight = 506f;
            const float trackTop = 136f;
            const float trackHeight = 506f;
            const float thumbHeight = 44f;
            float contentExtent = rowCount > 0 ? (rowCount - 1) * rowStep + rowHeight : 0f;
            float maxOffset = Mathf.Max(0f, contentExtent - viewportHeight);
            if (ballyLicenseScrollPath != cabinetPath)
            {
                ballyLicenseScrollPath = cabinetPath;
                ballyLicenseScrollOffset = 0f;
            }
            ballyLicenseScrollOffset = Mathf.Clamp(ballyLicenseScrollOffset, 0f, maxOffset);
            RectTransform viewport = UiRect(cabinetScreen, new Rect(70f, 136f, 884f, viewportHeight),
                "License scroll viewport");
            RawImage[] leftCells = new RawImage[rowCount];
            RawImage[] rightCells = new RawImage[rowCount];
            Text[] featureTexts = new Text[rowCount];
            Text[] statusTexts = new Text[rowCount];
            Button[] featureButtons = new Button[rowCount];
            Button[] statusButtons = new Button[rowCount];
            for (int i = 0; i < rowCount; ++i)
            {
                bool populated = i < features.Length;
                Color leftColor = populated ? new Color(0.07f, 0.07f, 0.07f, 1f)
                    : (i % 2 == 0 ? new Color(0.58f, 0.58f, 0.58f, 1f) : new Color(0.49f, 0.49f, 0.49f, 1f));
                Color rightColor = populated ? new Color(0.05f, 0.05f, 0.05f, 1f)
                    : (i % 2 == 0 ? new Color(0.68f, 0.68f, 0.68f, 1f) : new Color(0.58f, 0.58f, 0.58f, 1f));
                RawImage leftCell = UiImage(viewport, new Rect(0f, 0f, 440f, rowHeight),
                    Texture2D.whiteTexture, "License feature cell");
                leftCell.color = leftColor;
                leftCell.raycastTarget = false;
                RawImage rightCell = UiImage(viewport, new Rect(444f, 0f, 440f, rowHeight),
                    Texture2D.whiteTexture, "License status cell");
                rightCell.color = rightColor;
                rightCell.raycastTarget = false;
                leftCells[i] = leftCell;
                rightCells[i] = rightCell;
                if (populated)
                {
                    Text featureText = UiText(viewport, new Rect(0f, 0f, 440f, rowHeight), features[i], 13, Color.white);
                    featureText.alignment = TextAnchor.MiddleCenter;
                    featureText.fontStyle = FontStyle.Bold;
                    Text statusText = UiText(viewport, new Rect(444f, 0f, 440f, rowHeight),
                        "Unavailable", 13, new Color(1f, 0.86f, 0.55f, 1f));
                    statusText.alignment = TextAnchor.MiddleCenter;
                    statusText.fontStyle = FontStyle.Bold;
                    featureTexts[i] = featureText;
                    statusTexts[i] = statusText;
                    featureButtons[i] = UiButton(viewport, new Rect(0f, 0f, 440f, rowHeight), () => {
                        ballyNotice = "SBox license features cannot be enabled or disabled locally; no license state is changed.";
                        DrawCabinetPage();
                    }, null);
                    statusButtons[i] = UiButton(viewport, new Rect(444f, 0f, 440f, rowHeight), () => {
                        ballyNotice = "SBox license status details are unavailable locally.";
                        DrawCabinetPage();
                    }, null);
                }
            }
            Action<float> applyScroll = offset => {
                for (int i = 0; i < leftCells.Length; ++i)
                {
                    float rowTop = i * rowStep - offset;
                    float visTop = Mathf.Max(rowTop, 0f);
                    float visBottom = Mathf.Min(rowTop + rowHeight, viewportHeight);
                    bool visible = visBottom > visTop;
                    leftCells[i].gameObject.SetActive(visible);
                    rightCells[i].gameObject.SetActive(visible);
                    if (visible)
                    {
                        leftCells[i].rectTransform.anchoredPosition = new Vector2(0f, -visTop);
                        leftCells[i].rectTransform.sizeDelta = new Vector2(440f, visBottom - visTop);
                        rightCells[i].rectTransform.anchoredPosition = new Vector2(444f, -visTop);
                        rightCells[i].rectTransform.sizeDelta = new Vector2(440f, visBottom - visTop);
                    }
                    bool full = rowTop >= 0f && rowTop + rowHeight <= viewportHeight;
                    if (featureTexts[i] != null)
                    {
                        featureTexts[i].gameObject.SetActive(full);
                        statusTexts[i].gameObject.SetActive(full);
                        featureButtons[i].gameObject.SetActive(full);
                        statusButtons[i].gameObject.SetActive(full);
                        if (full)
                        {
                            featureTexts[i].rectTransform.anchoredPosition = new Vector2(0f, -rowTop);
                            statusTexts[i].rectTransform.anchoredPosition = new Vector2(444f, -rowTop);
                            featureButtons[i].GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, -rowTop);
                            statusButtons[i].GetComponent<RectTransform>().anchoredPosition = new Vector2(444f, -rowTop);
                        }
                    }
                }
            };
            applyScroll(ballyLicenseScrollOffset);
            RawImage scrollTrack = UiImage(cabinetScreen, new Rect(978f, trackTop, 10f, trackHeight),
                Texture2D.whiteTexture, "License scrollbar track");
            scrollTrack.color = new Color(0.62f, 0.02f, 0.02f, 1f);
            scrollTrack.raycastTarget = false;
            float progress = maxOffset > 0f ? ballyLicenseScrollOffset / maxOffset : 0f;
            float thumbY = Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, progress);
            RawImage scrollThumb = UiImage(cabinetScreen, new Rect(978f, thumbY, 10f, thumbHeight),
                Texture2D.whiteTexture, "License scrollbar thumb");
            scrollThumb.color = new Color(0.96f, 0.72f, 0.08f, 1f);
            scrollThumb.raycastTarget = false;
            Button dragSurface = UiButton(cabinetScreen, new Rect(958f, 130f, 48f, 518f), () => { });
            dragSurface.gameObject.name = "License scroll drag surface";
            dragSurface.gameObject.AddComponent<RouletteVerticalSliderDrag>().Configure(
                dragSurface, (RectTransform)dragSurface.transform, normalized => {
                    if (PcGameOrdinaryInputBlocked) return;
                    ballyLicenseScrollOffset = Mathf.Clamp((1f - normalized) * maxOffset, 0f, maxOffset);
                    applyScroll(ballyLicenseScrollOffset);
                    float dragProgress = maxOffset > 0f ? ballyLicenseScrollOffset / maxOffset : 0f;
                    scrollThumb.rectTransform.anchoredPosition = new Vector2(
                        978f, -Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, dragProgress));
                });

            Text hint1 = UiText(cabinetScreen, new Rect(70f, 752f, 900f, 20f),
                "Click the Licensed feature to enable/disable", 12, Color.white);
            hint1.alignment = TextAnchor.MiddleLeft;
            hint1.fontStyle = FontStyle.Bold;
            Text hint2 = UiText(cabinetScreen, new Rect(70f, 774f, 900f, 20f),
                "Click the Status for more details", 12, Color.white);
            hint2.alignment = TextAnchor.MiddleLeft;
            hint2.fontStyle = FontStyle.Bold;
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice : "SBox license inventory is unavailable locally  ·  No feature state is fabricated or modified";
            UiText(cabinetScreen, new Rect(60f, 826f, 960f, 16f), note, 12,
                new Color(1f, 0.9f, 0.7f, 0.85f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(240, h - 64, 118, 56), "Refresh",
                "red-120x60", () => {
                    ballyNotice = "License refresh unavailable: SBox license service is not connected.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(460, h - 64, 118, 56), "Save",
                "red-120x60", () => {
                    ballyNotice = "License setup is read-only; SBox license state is not modified.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(690, h - 64, 150, 56), "License Info",
                "red-120x60", () => {
                    ballyNotice = "SBox license information is unavailable locally.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyExportEgmDataPage(float h)
        {

            // [NO_SBOX_SOURCE] Export EGM Data: no verified algorithm-card media/export response; scan/export actions are read-only notices and export no media.
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Export EGM Data red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Export EGM Data", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);

            CabinetButton(new Rect(460f, 310f, 160f, 56f), "Scan for\nMedia",
                "gold-120x60", () => {
                    ballyNotice = "No removable media detected; SBox EGM data export is unavailable locally.";
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(460f, 374f, 160f, 56f), "Export\nData",
                "gold-120x60", () => {
                    ballyNotice = "Export Data is unavailable: no removable media or SBox export service is connected.";
                    DrawCabinetPage();
                });
            string note = !string.IsNullOrEmpty(ballyNotice)
                ? ballyNotice
                : "Read-only EGM data export screen  ·  No media is written and no SBox export is started";
            UiText(cabinetScreen, new Rect(60f, 826f, 960f, 16f), note, 12,
                new Color(1f, 1f, 1f, 0.78f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), BallyDoorMenuText(), 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }
    }
}
