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
            float y = 108f;
            for (int i = 0; i < count; ++i)
            {
                RawImage leftRow = UiImage(cabinetScreen, new Rect(20f, y, 480f, 40f),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Jurisdiction label row");
                leftRow.raycastTarget = false;
                RawImage rightRow = UiImage(cabinetScreen, new Rect(506f, y, 480f, 40f),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Jurisdiction value row");
                rightRow.raycastTarget = false;
                Text label = UiText(cabinetScreen, new Rect(24f, y, 472f, 40f), leftLabels[i], 16, Color.white);
                label.alignment = TextAnchor.MiddleCenter;
                label.fontStyle = FontStyle.Bold;
                Text value = UiText(cabinetScreen, new Rect(510f, y, 472f, 40f), rightValues[i], 16, Color.white);
                value.alignment = TextAnchor.MiddleCenter;
                value.fontStyle = FontStyle.Bold;
                y += 42f;
            }
            RawImage scrollThumb = UiImage(cabinetScreen, new Rect(1010f, 108f, 16f, 30f),
                Texture2D.whiteTexture, "Jurisdiction scroll thumb");
            scrollThumb.color = new Color32(255, 205, 0, 255);
            scrollThumb.raycastTarget = false;
            RawImage scrollTrack = UiImage(cabinetScreen, new Rect(1014f, 140f, 8f, 596f),
                Texture2D.whiteTexture, "Jurisdiction scroll track");
            scrollTrack.color = new Color32(190, 16, 16, 255);
            scrollTrack.raycastTarget = false;
            UiText(cabinetScreen, new Rect(20f, 790f, 960f, 16f),
                "SBox jurisdiction table unavailable  ·  local profile limits shown where available", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(250, h - 64, 118, 56), "Page Up",
                "red-120x60", () => {
                    cabinetPage = Mathf.Max(0, cabinetPage - 1);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(670, h - 64, 118, 56), "Page Down",
                "red-120x60", () => {
                    cabinetPage = Mathf.Min(1, cabinetPage + 1);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyJurisdictionLimitsPage(float h)
        {
            var profile = session != null ? session.Profile : null;
            long denom = session != null && session.Denomination > 0 ? session.Denomination : 1;
            string maxBpl = profile != null ? BallyAccountingMoney(BallyAccountingCents(profile.MaximumSpotBet, denom)) : "—";
            string maxBet = profile != null ? BallyAccountingMoney(BallyAccountingCents(profile.MaximumTotalBet, denom)) : "—";
            int page = Mathf.Clamp(cabinetPage, 0, 1);
            string[] labels;
            string[] values;
            if (page == 0)
            {
                labels = new[]
                {
                    "PartNumber", "JurisdictionName", "MeterConfig", "BankMeterAddLimit",
                    "BankMeterTransferLimit", "DefaultHardMeterIncrement", "MinReelSpinMs",
                    "MaxLinesLimit", "MinLinesLimit", "MaxBPLLimit", "MinBPLLimit",
                    "DoubleUpChancesLimit", "DoubleUpBetLimit", "MaxBetLimit", "MaxWinLimit"
                };
                values = new[]
                {
                    "—", "—", "—", "—", "—", "—", "—", "—", "—", maxBpl, "—", "—", "—", maxBet, "—"
                };
            }
            else
            {
                labels = new[]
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
                values = new[]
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
            }
            DrawBallyDiagnosticsTable(labels, values, h);
        }

        private void DrawBallyVersionSummaryPage(float h)
        {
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

            int page = Mathf.Clamp(cabinetPage, 0, 1);
            string profileId = session != null && session.Profile != null && !string.IsNullOrEmpty(session.Profile.Id)
                ? session.Profile.Id : "—";
            string paytableId = session != null && session.Profile != null && !string.IsNullOrEmpty(session.Profile.PaytableId)
                ? session.Profile.PaytableId : "—";
            string[][] rows;
            if (page == 0)
            {
                rows = new[]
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
            }
            else
            {
                rows = new[]
                {
                    new[] { "Application", Application.productName, Application.identifier },
                    new[] { "Version", Application.version, "Unity " + Application.unityVersion },
                    new[] { "Device Model", SystemInfo.deviceModel, SystemInfo.deviceType.ToString() },
                    new[] { "Operating System", SystemInfo.operatingSystem, "Processor count " + SystemInfo.processorCount },
                    new[] { "Memory", SystemInfo.systemMemorySize + " MB", "Graphics " + SystemInfo.graphicsMemorySize + " MB" },
                    new[] { "Processor", SystemInfo.processorType, SystemInfo.processorCount + " logical cores" },
                    new[] { "Profile", profileId, "Paytable " + paytableId },
                    new[] { "SBox Firmware", "—", "Pending SBox integration" }
                };
            }
            float y = 112f;
            for (int i = 0; i < rows.Length; ++i)
            {
                RawImage row = UiImage(cabinetScreen, new Rect(80f, y, 880f, 56f),
                    BallyDiagnosticsRowTexture(i % 2 == 0), "Version summary row");
                row.raycastTarget = false;
                string[] cells = rows[i];
                float[] cellsX = { 92f, 420f, 725f };
                float[] cellsW = { 320f, 296f, 225f };
                for (int c = 0; c < 3; ++c)
                {
                    Text cell = UiText(cabinetScreen, new Rect(cellsX[c], y, cellsW[c], 56f),
                        cells[c], c == 0 ? 15 : 13, Color.white);
                    cell.alignment = TextAnchor.MiddleLeft;
                    cell.fontStyle = FontStyle.Bold;
                    cell.horizontalOverflow = HorizontalWrapMode.Wrap;
                    cell.verticalOverflow = VerticalWrapMode.Truncate;
                }
                y += 60f;
            }
            const int totalPages = 2;
            const float trackTop = 144f;
            const float trackHeight = 476f;
            const float thumbHeight = 30f;
            RawImage scrollTrack = UiImage(cabinetScreen, new Rect(1014f, trackTop, 8f, trackHeight),
                Texture2D.whiteTexture, "Version summary scroll track");
            scrollTrack.color = new Color32(190, 16, 16, 255);
            scrollTrack.raycastTarget = false;
            float progress = totalPages > 1 ? page / (float)(totalPages - 1) : 0f;
            float thumbY = Mathf.Lerp(trackTop, trackTop + trackHeight - thumbHeight, progress);
            RawImage scrollThumb = UiImage(cabinetScreen, new Rect(1010f, thumbY, 16f, thumbHeight),
                Texture2D.whiteTexture, "Version summary scroll thumb");
            scrollThumb.color = new Color32(255, 205, 0, 255);
            scrollThumb.raycastTarget = false;
            Button scrollSurface = UiButton(cabinetScreen, new Rect(998f, 132f, 44f, 508f), () => { });
            scrollSurface.gameObject.name = "Version summary scroll drag surface";
            scrollSurface.gameObject.AddComponent<RouletteVerticalSliderDrag>().Configure(
                scrollSurface, (RectTransform)scrollSurface.transform, normalized => {
                    if (PcGameOrdinaryInputBlocked) return;
                    int target = Mathf.Clamp(
                        Mathf.RoundToInt((1f - normalized) * (totalPages - 1)), 0, totalPages - 1);
                    if (target == cabinetPage) return;
                    cabinetPage = target;
                    DrawCabinetPage();
                });
            UiText(cabinetScreen, new Rect(80f, 800f, 880f, 16f),
                "SBox firmware/version package unavailable  ·  local application and device values shown", 12,
                new Color(1f, 1f, 1f, 0.72f)).alignment = TextAnchor.MiddleLeft;
            Text pageLabel = UiText(cabinetScreen, new Rect(0f, 832f, width, 22f),
                "Page " + (page + 1) + " of 2", 14, Color.white);
            pageLabel.alignment = TextAnchor.MiddleCenter;
            pageLabel.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(290, h - 64, 118, 56), "Up",
                "gold-120x60", () => {
                    cabinetPage = Mathf.Max(0, page - 1);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(660, h - 64, 118, 56), "Down",
                "gold-120x60", () => {
                    cabinetPage = Mathf.Min(1, page + 1);
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyBillValidatorTestPage(float h)
        {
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
                "Bill Validator not configured. Test not available.", 19,
                new Color(1f, 0.84f, 0.08f, 1f));
            message.alignment = TextAnchor.MiddleCenter;
            message.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyPrinterTestPage(float h)
        {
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
                "Printer not configured. Test not available.", 19,
                new Color(1f, 0.84f, 0.08f, 1f));
            message.alignment = TextAnchor.MiddleCenter;
            message.fontStyle = FontStyle.Bold;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallyCabinetInputsPage(float h)
        {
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
                rows.Add(new BallyAccountingLine("Hopper Full", "—"));
                rows.Add(new BallyAccountingLine("SBox Input State",
                    recent ? "0x" + ((uint)cabinetInputHigh).ToString("X8") + " / 0x" + ((uint)cabinetInputLow).ToString("X8")
                        : "No recent SBox input packet"));
                rows.Add(new BallyAccountingLine("Printer Status",
                    recent ? cabinetPrinterState.ToString() : "—"));
                rows.Add(new BallyAccountingLine("Bill Acceptor Status",
                    recent ? cabinetBillState.ToString() : "—"));
                rows.Add(new BallyAccountingLine("SBox Packet Source", "40001 (read-only)"));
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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
            float width = cabinetScreen.rect.width;
            RawImage background = UiImage(cabinetScreen, new Rect(0, 0, width, h),
                BallyDiagnosticsBackgroundTexture(), "Video diagnostics red background");
            background.raycastTarget = false;
            Text title = UiText(cabinetScreen, new Rect(0, 2, width, 38), "Video Diagnostics", 25, Color.white);
            title.alignment = TextAnchor.MiddleCenter;
            title.fontStyle = FontStyle.Bold;
            Shadow shadow = title.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.65f);
            shadow.effectDistance = new Vector2(2f, -2f);
            string[] names = { "White", "Red", "Green", "Blue", "Black" };
            int index = ballyVideoPatternIndex % ballyVideoColors.Length;
            Text patternLabel = UiText(cabinetScreen, new Rect(70f, 96f, 500f, 30f),
                "Test pattern: " + names[index % names.Length], 19, Color.white);
            patternLabel.alignment = TextAnchor.MiddleLeft;
            patternLabel.fontStyle = FontStyle.Bold;
            RawImage patch = UiImage(cabinetScreen, new Rect(70f, 150f, 300f, 180f),
                Texture2D.whiteTexture, "Local video test patch");
            patch.color = ballyVideoColors[index];
            patch.raycastTarget = false;
            UiText(cabinetScreen, new Rect(70f, 352f, 700f, 26f),
                "Local colour test patch on this display; no SBox video test is issued.", 14,
                new Color(1f, 1f, 1f, 0.85f)).alignment = TextAnchor.MiddleLeft;
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(575, h - 64, 118, 56), "Next\nPattern",
                "red-120x60", () => {
                    ballyVideoPatternIndex = (ballyVideoPatternIndex + 1) % ballyVideoColors.Length;
                    DrawCabinetPage();
                });
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }

        private void DrawBallySoundDiagnosticPage(float h)
        {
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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
            float y = 136f;
            for (int i = 0; i < 11; ++i)
            {
                bool populated = i < features.Length;
                Color leftColor = populated ? new Color(0.07f, 0.07f, 0.07f, 1f)
                    : (i % 2 == 0 ? new Color(0.58f, 0.58f, 0.58f, 1f) : new Color(0.49f, 0.49f, 0.49f, 1f));
                Color rightColor = populated ? new Color(0.05f, 0.05f, 0.05f, 1f)
                    : (i % 2 == 0 ? new Color(0.68f, 0.68f, 0.68f, 1f) : new Color(0.58f, 0.58f, 0.58f, 1f));
                RawImage leftCell = UiImage(cabinetScreen, new Rect(70f, y, 440f, 44f),
                    Texture2D.whiteTexture, "License feature cell");
                leftCell.color = leftColor;
                leftCell.raycastTarget = false;
                RawImage rightCell = UiImage(cabinetScreen, new Rect(514f, y, 440f, 44f),
                    Texture2D.whiteTexture, "License status cell");
                rightCell.color = rightColor;
                rightCell.raycastTarget = false;
                if (populated)
                {
                    Text featureText = UiText(cabinetScreen, new Rect(70f, y, 440f, 44f), features[i], 13, Color.white);
                    featureText.alignment = TextAnchor.MiddleCenter;
                    featureText.fontStyle = FontStyle.Bold;
                    Text statusText = UiText(cabinetScreen, new Rect(514f, y, 440f, 44f),
                        "Unavailable", 13, new Color(1f, 0.86f, 0.55f, 1f));
                    statusText.alignment = TextAnchor.MiddleCenter;
                    statusText.fontStyle = FontStyle.Bold;
                    UiButton(cabinetScreen, new Rect(70f, y, 440f, 44f), () => {
                        ballyNotice = "SBox license features cannot be enabled or disabled locally; no license state is changed.";
                        DrawCabinetPage();
                    }, null);
                    UiButton(cabinetScreen, new Rect(514f, y, 440f, 44f), () => {
                        ballyNotice = "SBox license status details are unavailable locally.";
                        DrawCabinetPage();
                    }, null);
                }
                y += 46f;
            }
            RawImage scrollTrack = UiImage(cabinetScreen, new Rect(978f, 136f, 10f, 506f),
                Texture2D.whiteTexture, "License scrollbar track");
            scrollTrack.color = new Color(0.62f, 0.02f, 0.02f, 1f);
            scrollTrack.raycastTarget = false;
            RawImage scrollThumb = UiImage(cabinetScreen, new Rect(978f, 136f, 10f, 44f),
                Texture2D.whiteTexture, "License scrollbar thumb");
            scrollThumb.color = new Color(0.96f, 0.72f, 0.08f, 1f);
            scrollThumb.raycastTarget = false;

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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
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
            UiText(cabinetScreen, new Rect(4, h - 82, 160, 15), "OPEN DOOR M", 10,
                new Color(1f, 1f, 1f, 0.9f)).alignment = TextAnchor.MiddleLeft;
            CabinetButton(new Rect(2, h - 64, 118, 56), "Return\nTo Game",
                "gold-120x60", CloseCabinetMenu);
            CabinetButton(new Rect(width - 122, h - 64, 118, 56), "Exit",
                "gold-120x60", CabinetBack);
        }
    }
}
