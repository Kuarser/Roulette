using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    internal sealed class OriginalVerifyYesNoUGUI : MonoBehaviour, IPointerDownHandler,
        IPointerUpHandler, IInitializePotentialDragHandler, IDragHandler
    {
        private readonly List<RawImage> images = new List<RawImage>();
        private OriginalVerifyYesNoPresentation presentation;
        private Action<uint, short, short> dispatchPointer;
        private RectTransform viewport;
        private int nextImage, yesState = -1, noState = -1;
        private int? pressedPointer;
        private short pointerX, pointerY;

        internal static OriginalVerifyYesNoUGUI Show(OriginalVerifyYesNoPresentation presentation,
            Action<uint, short, short> dispatchPointer)
        {
            var host = new GameObject("Verify Yes/No uGUI", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = host.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = presentation.NativeOrder;
            var scaler = host.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(presentation.Width, presentation.Height);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            // The transparent surface captures input over the whole modal, including its margins.
            var hitArea = new GameObject("Modal pointer surface", typeof(RectTransform), typeof(RawImage));
            var hitRect = hitArea.GetComponent<RectTransform>();
            hitRect.SetParent(host.transform, false);
            hitRect.anchorMin = Vector2.zero;
            hitRect.anchorMax = Vector2.one;
            hitRect.offsetMin = hitRect.offsetMax = Vector2.zero;
            hitArea.GetComponent<RawImage>().color = Color.clear;

            var view = host.AddComponent<OriginalVerifyYesNoUGUI>();
            view.presentation = presentation;
            view.dispatchPointer = dispatchPointer;
            view.viewport = new GameObject("Native viewport", typeof(RectTransform)).GetComponent<RectTransform>();
            view.viewport.SetParent(host.transform, false);
            view.viewport.anchorMin = view.viewport.anchorMax = new Vector2(.5f, .5f);
            view.viewport.pivot = new Vector2(0, 1);
            view.viewport.sizeDelta = scaler.referenceResolution;
            view.viewport.anchoredPosition = new Vector2(-presentation.Width * .5f, presentation.Height * .5f);
            try
            {
                view.Refresh();
            }
            catch
            {
                host.SetActive(false);
                Destroy(host);
                throw;
            }

            if (EventSystem.current == null)
                new GameObject("Verify UI events", typeof(EventSystem), typeof(StandaloneInputModule));
            return view;
        }

        private void LateUpdate()
        {
            Refresh();
        }

        private void Refresh()
        {
            if (yesState == presentation.YesState.State && noState == presentation.NoState.State) return;
            yesState = presentation.YesState.State;
            noState = presentation.NoState.State;
            nextImage = 0;
            presentation.DrawSurface(SetImage);
        }

        private void SetImage(Rect bounds, Texture2D texture, Rect uv, Color color)
        {
            if (nextImage == images.Count)
            {
                var host = new GameObject("Bitmap", typeof(RectTransform), typeof(RawImage));
                var newImage = host.GetComponent<RawImage>();
                newImage.raycastTarget = false;
                var rect = newImage.rectTransform;
                rect.SetParent(viewport, false);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
                images.Add(newImage);
            }

            var image = images[nextImage++];
            image.rectTransform.anchoredPosition = new Vector2(bounds.x, -bounds.y);
            image.rectTransform.sizeDelta = bounds.size;
            image.texture = texture;
            image.uvRect = uv;
            image.color = color;
        }

        private bool ReadPointer(PointerEventData pointer)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(viewport,
                pointer.position, pointer.pressEventCamera, out var local)) return false;
            pointerX = NativePixel(local.x);
            pointerY = NativePixel(-local.y);
            return true;
        }

        private static short NativePixel(float coordinate)
        {
            return (short)Mathf.Clamp(Mathf.FloorToInt(coordinate), short.MinValue, short.MaxValue);
        }

        public void OnPointerDown(PointerEventData pointer)
        {
            if (pointer.button != PointerEventData.InputButton.Left || pressedPointer.HasValue ||
                !ReadPointer(pointer)) return;
            pressedPointer = pointer.pointerId;
            dispatchPointer(0x200001, pointerX, pointerY);
            Refresh();
        }

        public void OnInitializePotentialDrag(PointerEventData pointer)
        {
            pointer.useDragThreshold = false;
        }

        public void OnDrag(PointerEventData pointer)
        {
            if (pressedPointer != pointer.pointerId || !ReadPointer(pointer)) return;
            dispatchPointer(0x200002, pointerX, pointerY);
            Refresh();
        }

        public void OnPointerUp(PointerEventData pointer)
        {
            if (pressedPointer != pointer.pointerId) return;
            ReadPointer(pointer);
            ReleasePointer();
        }

        private void OnDisable()
        {
            ReleasePointer();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) ReleasePointer();
        }

        private void ReleasePointer()
        {
            if (!pressedPointer.HasValue) return;
            pressedPointer = null;
            dispatchPointer(0x200004, pointerX, pointerY);
            Refresh();
        }
    }
}
