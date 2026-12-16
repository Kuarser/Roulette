using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RouletteDeluxe
{
    // RouletteTable::HandleTableEvent arms the table on touch-down and
    // applies the wager at the BetSpot under touch-up, which may differ.
    internal sealed class RouletteTableRelease : MonoBehaviour,
        IPointerDownHandler, IPointerUpHandler, IDragHandler, ISubmitHandler
    {
        private Button button;
        private Action place;
        private Action release;
        private Action down;
        private Action move;
        private bool pressed;
        private int pointerId;
        private Vector2 startPosition;
        private float tapTolerance;
        private bool dragged;
        public Action<int> BoardPreview;
        public int SpotIndex { get; private set; }

        public void Configure(Button owner, int spotIndex, Action onPlace,
            Action onRelease = null, Action onDown = null,
            Action onMove = null)
        {
            button = owner;
            SpotIndex = spotIndex;
            place = onPlace;
            release = onRelease;
            down = onDown;
            move = onMove;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (pressed && eventData != null && eventData.pointerId == pointerId)
            {
                if (BoardPreview == null) move?.Invoke();
                else BoardPreview(BoardTarget(eventData)?.SpotIndex ?? -1);
            }
        }

        private RouletteTableRelease BoardTarget(PointerEventData pointer)
        {
            var hit = pointer.pointerCurrentRaycast.gameObject;
            var target = hit == null ? null : hit.GetComponentInParent<RouletteTableRelease>();
            if ((pointer.position - startPosition).sqrMagnitude > tapTolerance * tapTolerance)
                dragged = true;
            return target != null && !dragged ? this : target;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (pressed) return;
            pressed = button != null && button.IsActive() &&
                button.IsInteractable() && eventData != null &&
                eventData.button == PointerEventData.InputButton.Left;
            if (pressed)
            {
                pointerId = eventData.pointerId;
                startPosition = eventData.position;
                tapTolerance = 8f * button.GetComponentInParent<Canvas>().scaleFactor;
                dragged = false;
                eventData.useDragThreshold = false;
                down?.Invoke();
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!pressed || eventData == null || eventData.pointerId != pointerId)
                return;
            pressed = false;
            // HandleTableEvent returns BetMarker to its off-table (-1000,
            // -1000) origin on touch-up, including a release off the table.
            release?.Invoke();
            if (button == null || !button.IsActive() || !button.IsInteractable() ||
                EventSystem.current == null) return;
            if (BoardPreview != null)
            {
                var destination = BoardTarget(eventData);
                if (destination != null && destination.button.IsActive() && destination.button.IsInteractable())
                    destination.place?.Invoke();
                return;
            }
            var hits = new List<RaycastResult>();
            RouletteTouchFeed.RaycastForDisplay(eventData, hits);
            if (hits.Count == 0) return;
            RouletteTableRelease target = hits[0].gameObject
                .GetComponentInParent<RouletteTableRelease>();
            if (target == null || target.button == null ||
                !target.button.IsActive() || !target.button.IsInteractable()) return;
            target.place?.Invoke();
        }

        public void OnSubmit(BaseEventData eventData)
        {
            if (button == null || !button.IsActive() || !button.IsInteractable())
                return;
            place?.Invoke();
        }

        private void OnDisable() { pressed = false; }
    }
}
