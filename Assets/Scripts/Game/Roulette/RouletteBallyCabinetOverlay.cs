using UnityEngine;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private static GUIStyle ballyOosBoxStyle;
        private static GUIStyle ballyDoorKeyStyle;
        private static GUIStyle ballyDoorButtonStyle;
        private static Texture2D ballyDoorButtonTexture;
        private static bool ballyDoorKeyHeld;
        private Text ballyDoorIndicatorText;

        private static string BallyDoorMenuText()
        {
            // Legacy static footer labels are replaced by the single dynamic
            // portrait/backend indicator so held state truly hides all text.
            return "";
        }

        internal static string BallyDoorButtonLabel()
        {
            return ballyDoorKeyHeld ? "DOOR UP" : "DOOR";
        }

        internal static void ToggleBallyDoorTestKey()
        {
            ballyDoorKeyHeld = !ballyDoorKeyHeld;
            BallyAppendEvent(ballyDoorKeyHeld ? "Main Door Open" : "Main Door Closed",
                "GUI physical-key test trigger");
        }

        internal static bool BallyOutOfServiceActive()
        {
            return PlayerPrefs.GetInt("CabinetBally.OutOfService", 0) == 1;
        }

        // Runs every LateUpdate while OOS is active: discard queued gameplay
        // events and release/cancel any contact captured before OOS began.
        private void ServiceBallyOutOfServiceInputIsolation()
        {
            if (!BallyOutOfServiceActive()) return;
            if (sourceInputModule != null)
            {
                sourceInputModule.CancelPointersForOutOfService();
                sourceInputModule.ForgetPointerSamplesForOutOfService();
            }
            if (sourcePlayerInputs.Count != 0) PurgeSourcePlayerInputs();
            RouletteTouchFeed.ClearCapturedPointersForOutOfService();
        }

        // Maps the 1080x1920 portrait UI space into the physical screen using
        // the same rotation/scale as portraitRoot. IMGUI coordinates are
        // top-left y-down, so the inverse Z rotation mirrors that transform.
        internal static Matrix4x4 BallyOutOfServiceGuiMatrix(int rotation,
            float screenWidth, float screenHeight)
        {
            float scale;
            if (rotation == 0)
            {
                float wideScale = screenWidth / 1080f;
                float tallScale = screenHeight / 1920f;
                scale = wideScale < tallScale ? wideScale : tallScale;
            }
            else
            {
                scale = screenHeight / 1080f;
            }
            Matrix4x4 centered = Matrix4x4.TRS(
                new Vector3(screenWidth * 0.5f, screenHeight * 0.5f, 0f),
                Quaternion.Euler(0f, 0f, -rotation),
                new Vector3(scale, scale, 1f));
            return centered * Matrix4x4.Translate(new Vector3(-540f, -960f, 0f));
        }

        // The cabinet shield and its descendants are replaced by DrawCabinetPage.
        // Keep one non-interactive label alive above that shield across all refreshes.
        private void RefreshBallyDoorIndicator()
        {
            if (portraitRoot == null) return;
            if (ballyDoorIndicatorText == null)
            {
                ballyDoorIndicatorText = UiText(portraitRoot, Rect.zero, "DoorOpenM", 22, Color.white);
                ballyDoorIndicatorText.name = "Bally DoorOpenM indicator";
                ballyDoorIndicatorText.alignment = TextAnchor.MiddleRight;
                ballyDoorIndicatorText.fontStyle = FontStyle.Bold;
                var outline = ballyDoorIndicatorText.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
                outline.effectDistance = new Vector2(1f, -1f);
            }

            var label = ballyDoorIndicatorText;
            bool menu = cabinetScreen != null && cabinetScreen.gameObject.activeInHierarchy;
            var position = menu ? cabinetScreen.anchoredPosition + new Vector2(750f, -862f)
                                : new Vector2(810f, -1755f);
            var size = menu ? new Vector2(270f, 18f) : new Vector2(230f, 34f);
            var rect = label.rectTransform;
            if (rect.anchoredPosition != position) rect.anchoredPosition = position;
            if (rect.sizeDelta != size) rect.sizeDelta = size;
            int fontSize = menu ? 12 : 22;
            if (label.fontSize != fontSize) label.fontSize = fontSize;
            if (label.enabled == ballyDoorKeyHeld) label.enabled = !ballyDoorKeyHeld;
            if (rect.GetSiblingIndex() != portraitRoot.childCount - 1) rect.SetAsLastSibling();
        }

        private void BallyOnGuiOverlay()
        {
            if (ballyOosBoxStyle == null)
            {
                ballyOosBoxStyle = new GUIStyle(GUI.skin.box);
                ballyOosBoxStyle.alignment = TextAnchor.MiddleCenter;
                ballyOosBoxStyle.fontSize = 28;
                ballyOosBoxStyle.fontStyle = FontStyle.Bold;
                ballyOosBoxStyle.normal.textColor = Color.white;
                ballyOosBoxStyle.normal.background = Texture2D.whiteTexture;
                ballyOosBoxStyle.padding = new RectOffset(20, 20, 20, 20);
                ballyDoorKeyStyle = new GUIStyle(GUI.skin.label);
                ballyDoorKeyStyle.fontSize = 18;
                ballyDoorKeyStyle.fontStyle = FontStyle.Bold;
                ballyDoorKeyStyle.alignment = TextAnchor.MiddleRight;
                ballyDoorKeyStyle.normal.textColor = Color.white;
                ballyDoorButtonStyle = new GUIStyle(GUI.skin.button);
                ballyDoorButtonStyle.fontSize = 22;
                ballyDoorButtonStyle.fontStyle = FontStyle.Bold;
                ballyDoorButtonStyle.alignment = TextAnchor.MiddleCenter;
                ballyDoorButtonStyle.padding = new RectOffset(0, 0, 0, 0);
                ballyDoorButtonStyle.border = new RectOffset(0, 0, 0, 0);
                if (ballyDoorButtonTexture == null)
                {
                    ballyDoorButtonTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                    ballyDoorButtonTexture.SetPixel(0, 0, new Color(0.10f, 0.10f, 0.10f, 0.80f));
                    ballyDoorButtonTexture.Apply(false, true);
                }
                ballyDoorButtonStyle.normal.background = ballyDoorButtonTexture;
                ballyDoorButtonStyle.hover.background = ballyDoorButtonTexture;
                ballyDoorButtonStyle.active.background = ballyDoorButtonTexture;
                ballyDoorButtonStyle.normal.textColor = Color.white;
                ballyDoorButtonStyle.hover.textColor = Color.white;
                ballyDoorButtonStyle.active.textColor = new Color(1f, 0.9f, 0.5f);
            }
            bool menuOpen = cabinetOverlay != null && cabinetOverlay.gameObject.activeInHierarchy;
            if (menuOpen)
            {
                // The persistent touch overlay owns the original three buttons.
                // It is hidden while the cabinet overlay is open, so mirror the
                // exact same fourth button (rect/style) here so DOOR stays visible.
                GUIStyle menuStyle = new GUIStyle(GUI.skin.button)
                {
                    alignment = TextAnchor.MiddleLeft
                };
                if (GUI.Button(new Rect(640, 10, 150, 50), BallyDoorButtonLabel(), menuStyle))
                    ToggleBallyDoorTestKey();
                return;
            }
            if (BallyOutOfServiceActive() && !menuOpen)
            {
                Matrix4x4 previousMatrix = GUI.matrix;
                Color previous = GUI.backgroundColor;
                try
                {
                    GUI.matrix = BallyOutOfServiceGuiMatrix(deckRotationDegrees,
                        Screen.width, Screen.height);
                    // Draw and hit-test in the game's portrait space, not raw panel pixels.
                    float w = Mathf.Min(1080f * 0.86f, 720f);
                    float h = 260f;
                    Rect box = new Rect((1080f - w) * 0.5f, 1920f * 0.35f, w, h);
                    GUI.backgroundColor = new Color(0.05f, 0.30f, 0.78f, 0.97f);
                    GUI.Box(box, "OUT OF SERVICE\nThis machine is temporarily unavailable\nAll game buttons are disabled", ballyOosBoxStyle);
                    if (GUI.Button(new Rect(box.x + w * 0.5f - 240f, box.y + h - 66f, 480f, 48f),
                        "Unlock OOS  (GUI physical-key test)", ballyDoorButtonStyle))
                    {
                        PlayerPrefs.SetInt("CabinetBally.OutOfService", 0);
                        PlayerPrefs.SetString("CabinetBally.OutOfServiceChangedAtTicks", System.DateTime.UtcNow.Ticks.ToString());
                        PlayerPrefs.SetInt("CabinetBally.OutOfServiceChanges", PlayerPrefs.GetInt("CabinetBally.OutOfServiceChanges", 0) + 1);
                        PlayerPrefs.Save();
                        BallyAppendEvent("Out Of Service Ended", "GUI unlock test key");
                        RefreshPortraitUi();
                        RefreshPcSuspendedInputPresentation();
                    }
                }
                finally
                {
                    GUI.matrix = previousMatrix;
                    GUI.backgroundColor = previous;
                }
                return;
            }
            // Reserved physical key: released shows DoorOpenM, held shows no text.
            // The GUI test button is the unbound-key trigger for desktop/RK3576 testing.
        }
    }
}
