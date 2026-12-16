#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Scripting;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        private Button pressedDeckButton;
        private IRouletteSession deckPressSession;
        private PointerEventData deckPointer;

        // The Java activity consumes deck contacts before they enter Unity's main touch stream.
        [Preserve]
        public void ReceiveAndroidDeckTouch(string sample)
        {
            if (cabinetStarting || (CabinetMenuActive && !cabinetTestingDeckTouch))
            {
                Debug.Log("ROULETTE_DECK_REJECT: sample=" + sample + " reason=starting/menu");
                ReleaseDeckPointer(false);
                return;
            }
            if (!IsRk3576Sbox || !ideckSecondDisplay || !ideckCanvas || !ideckCanvas.enabled ||
                ideckPreview || EventSystem.current == null)
            {
                Debug.Log("ROULETTE_DECK_REJECT: sample=" + sample + " reason=state rk=" + IsRk3576Sbox +
                    " second=" + ideckSecondDisplay + " canvas=" + (ideckCanvas != null) +
                    " enabled=" + (ideckCanvas != null && ideckCanvas.enabled) +
                    " preview=" + ideckPreview + " events=" + (EventSystem.current != null));
                ReleaseDeckPointer(false);
                return;
            }
            string[] parts = sample.Split(',');
            int action;
            float x, y;
            if (parts.Length != 3 || !int.TryParse(parts[0], out action) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out x) ||
                !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
            {
                Debug.Log("ROULETTE_DECK_REJECT: sample=" + sample + " reason=parse");
                return;
            }
            if (CabinetMenuActive)
            {
                if (action == 0) SampleCabinetTouch(x, y);
                return;
            }
            if (action == 3) { capturedBoardDeck=null; ReleaseDeckPointer(false); return; }

            var canvasRect = (RectTransform)ideckCanvas.transform;
            // Serial Touch 的 u/v 是整块 iDeck 玻璃的归一化坐标，对应设计内容根
            // （1280x242，居中摆放在 Canvas 内）；Canvas 根在副屏上仍是主屏的 1920x1080
            // 逻辑尺寸，用它换算会把边缘按钮（SERVICE/COLLECT 等）算到外面。
            RectTransform deckRect = ideckContent != null ? ideckContent : canvasRect;
            Vector3 world = deckRect.TransformPoint(deckRect.rect.xMin + deckRect.rect.width * x,
                deckRect.rect.yMax - deckRect.rect.height * y, 0);
            Button hit = DeckButtonAt(world);
            Display deckDisplay = Display.displays[ideckDisplayIndex];
            Debug.Log("ROULETTE_DECK_TOUCH: action=" + action +
                " u=" + x.ToString("F3") + " v=" + y.ToString("F3") +
                " deck=" + deckRect.rect.width.ToString("F0") + "x" + deckRect.rect.height.ToString("F0") +
                " deckScale=" + deckRect.lossyScale.ToString("F3") +
                " canvas=" + canvasRect.rect.width.ToString("F0") + "x" + canvasRect.rect.height.ToString("F0") +
                " canvasScale=" + canvasRect.lossyScale.ToString("F3") +
                " disp=" + deckDisplay.renderingWidth + "x" + deckDisplay.renderingHeight +
                " screen=" + Screen.width + "x" + Screen.height +
                " hit=" + (hit ? hit.name : "outside") +
                " parent=" + (hit && hit.transform.parent ? hit.transform.parent.name : "none") +
                " chipIndex=" + (hit ? Array.IndexOf(ideckChipButtons, hit) : -1));
            if (capturedBoardDeck && action != 0)
            {
                var captured=capturedBoardDeck;
                if (action==1 || hit!=captured) capturedBoardDeck=null;
                if (action==1 && hit==captured && hit.IsInteractable()) BoardDeckReleased(hit);
                return;
            }
            if (action == 0)
            {
                capturedBoardDeck=null;
                ReleaseDeckPointer(false);
                int chip = Array.IndexOf(ideckChipButtons, hit);
                Debug.Log("ROULETTE_DECK_DOWN target=" + (hit ? hit.name : "outside") +
                    " chip=" + (chip < 0 ? 0 : chips[chip]));
                if (!hit || !hit.IsInteractable()) return;
                if (session == null)
                {
                    // A visual choice while the board is offline never enters the betting session.
                    if (deckConfirm!=DeckConfirm.None) BoardConfirmPressed(hit);
                    else if (hit==ideckServiceButton || hit==ideckCashoutButton || hit==ideckAutoPlayButton)
                        capturedBoardDeck=hit;
                    else if (chip >= 0) ChooseBoardChip(chip);
                    else if (hit == ideckOfferDoubleUpButton) StartBoardDouble(false);
                    else if ((hit == ideckOfferTakeWinButton && BoardIn(SBoxApi.SBoxRoulettePhase.Result) &&
                              BoardTakeWinOffered(board.State)) ||
                             ((hit == ideckTakeWinButton || hit == ideckSuitTakeWin) && BoardIn(SBoxApi.SBoxRoulettePhase.Double)))
                        board.Collect();
                    else if (hit == ideckRedButton) BoardGuess(-1);
                    else if (hit == ideckBlackButton) BoardGuess(-2);
                    else if (ideckSuitChoiceButtons != null)
                    {
                        int choice = Array.IndexOf(ideckSuitChoiceButtons, hit);
                        if (choice >= 0) BoardGuess(choice < 2 ? -choice - 1 : choice - 2);
                    }
                    return;
                }
                deckPressSession = session;
                pressedDeckButton = hit;
                deckPointer = new PointerEventData(EventSystem.current) {
                    pointerId = -101, button = PointerEventData.InputButton.Left,
                    position = DeckPixelPosition(x,y), eligibleForClick = true, pointerPress = hit.gameObject
                };
                ExecuteEvents.Execute(hit.gameObject, deckPointer, ExecuteEvents.pointerDownHandler);
            }
            else if (pressedDeckButton && deckPointer != null)
            {
                deckPointer.position = DeckPixelPosition(x,y);
                if (action == 2) ExecuteEvents.Execute(pressedDeckButton.gameObject, deckPointer, ExecuteEvents.dragHandler);
                if (action == 1 || hit != pressedDeckButton)
                    ReleaseDeckPointer(action == 1 && hit == pressedDeckButton);
            }
        }

        private Vector2 DeckPixelPosition(float x, float y)
        {
            Display display = Display.displays[ideckDisplayIndex];
            float width = display.renderingWidth > 0 ? display.renderingWidth : 1280f;
            float height = display.renderingHeight > 0 ? display.renderingHeight : 242f;
            return new Vector2(x * width, (1 - y) * height);
        }

        private Button DeckButtonAt(Vector3 world)
        {
            Button hit = null;
            int depth = -1;
            var graphics = GraphicRegistry.GetGraphicsForCanvas(ideckCanvas);
            for (int i = 0; i < graphics.Count; i++)
            {
                Graphic graphic = graphics[i];
                if (!graphic || !graphic.raycastTarget || graphic.canvasRenderer.cull ||
                    !graphic.isActiveAndEnabled || graphic.depth <= depth) continue;
                RectTransform rect = graphic.rectTransform;
                if (!rect.rect.Contains(rect.InverseTransformPoint(world))) continue;
                depth = graphic.depth;
                hit = graphic.GetComponentInParent<Button>();
            }
            return hit;
        }

        private void ReleaseDeckPointer(bool click)
        {
            var button = pressedDeckButton;
            var pointer = deckPointer;
            pressedDeckButton = null;
            deckPointer = null;
            if (!button || pointer == null) return;
            bool commit = click && deckPressSession != null && ReferenceEquals(deckPressSession, session) &&
                button.IsActive() && button.IsInteractable();
            deckPressSession = null;
            if (!commit)
            {
                var release = button.GetComponent<RouletteDeckReleaseAction>();
                if (release != null) release.CancelPress();
            }
            ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            if (commit)
                ExecuteEvents.Execute(button.gameObject, pointer, ExecuteEvents.pointerClickHandler);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) { StopDeckActions(); ReleaseDeckPointer(false); }
        }

        private void TraceMainTouch()
        {
            if (!IsRk3576Sbox || !portraitCanvas || Input.touchCount == 0) return;
            for (int i = 0; i < Input.touchCount; i++)
            {
                var touch = Input.GetTouch(i);
                if (touch.phase == TouchPhase.Began)
                    Debug.Log("ROULETTE_MAIN_DOWN position=" + touch.position + " size=" + Screen.width + "x" + Screen.height);
            }
        }
    }
}
#endif
