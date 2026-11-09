using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>Hard-edged cursor that works with mouse, keyboard and controller focus.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Selectable))]
    public sealed class RetroButtonFocus : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private Image _cursor;
        private Selectable _selectable;
        private bool _hovered;

        private void Awake()
        {
            _selectable = GetComponent<Selectable>();
            var cursor = new GameObject("Retro Focus Cursor", typeof(RectTransform), typeof(Image));
            cursor.transform.SetParent(transform, false);
            _cursor = cursor.GetComponent<Image>();
            _cursor.color = new Color32(224, 222, 202, 255);
            _cursor.raycastTarget = false;
            RectTransform rect = _cursor.rectTransform;
            rect.anchorMin = new Vector2(0, .25f);
            rect.anchorMax = new Vector2(0, .75f);
            rect.pivot = new Vector2(0, .5f);
            rect.anchoredPosition = new Vector2(-8, 0);
            rect.sizeDelta = new Vector2(4, 0);
        }

        private void LateUpdate()
        {
            bool selected = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject;
            _cursor.enabled = _selectable.IsInteractable() && (_hovered || selected);
        }

        private void OnDisable() { _hovered = false; if (_cursor != null) _cursor.enabled = false; }
        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) => _hovered = false;
    }
}
