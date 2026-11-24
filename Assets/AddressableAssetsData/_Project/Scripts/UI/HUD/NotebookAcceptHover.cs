using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    internal sealed class NotebookAcceptHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        ISelectHandler, IDeselectHandler
    {
        private Button _button;
        private TMP_Text _label;
        private NotebookInkCircle _circle;
        private Vector3 _restScale;
        private Quaternion _restRotation;
        private bool _hovered;
        private bool _selected;
        private float _progress;
        private string _lastText;

        internal void Initialize(Button button, TMP_Text label, Color ink)
        {
            _button = button;
            _label = label;
            _restScale = label.rectTransform.localScale;
            _restRotation = label.rectTransform.localRotation;

            var circleObject = new GameObject("Ink Circle", typeof(RectTransform), typeof(CanvasRenderer), typeof(NotebookInkCircle));
            circleObject.transform.SetParent(label.transform, false);
            _circle = circleObject.GetComponent<NotebookInkCircle>();
            _circle.raycastTarget = false;
            _circle.color = ink;
        }

        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) => _hovered = false;
        public void OnSelect(BaseEventData eventData) => _selected = eventData is not PointerEventData;
        public void OnDeselect(BaseEventData eventData) => _selected = false;

        private void LateUpdate()
        {
            if (_label == null) return;

            bool active = _button.IsInteractable() && (_hovered || _selected);
            float next = Mathf.MoveTowards(_progress, active ? 1f : 0f, Time.unscaledDeltaTime / (active ? .23f : .14f));
            if (next == _progress && _label.text == _lastText) return;

            _progress = next;
            if (_label.text != _lastText)
            {
                _lastText = _label.text;
                Vector2 textSize = _label.GetPreferredValues(_lastText);
                _circle.rectTransform.sizeDelta = new Vector2(textSize.x + 72f, _label.fontSize + 51f);
                _circle.rectTransform.anchoredPosition = new Vector2(0f, -5f);
            }
            ApplyPose();
        }

        private void OnDisable()
        {
            _hovered = _selected = false;
            _progress = 0f;
            if (_label != null) ApplyPose();
        }

        private void ApplyPose()
        {
            float pose = 1f - (1f - _progress) * (1f - _progress);
            _label.rectTransform.localScale = _restScale * (1f + .12f * pose);
            _label.rectTransform.localRotation = _restRotation * Quaternion.Euler(0f, 0f, 4f * pose);
            _circle.SetProgress(_progress);
        }
    }

    internal sealed class NotebookInkCircle : MaskableGraphic
    {
        private const int Segments = 96;
        private float _progress;

        internal void SetProgress(float progress)
        {
            if (_progress == progress) return;
            _progress = progress;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_progress <= 0f) return;

            Vector2 halfSize = rectTransform.rect.size * .5f;
            int steps = Mathf.CeilToInt(_progress * Segments);
            for (int i = 0; i <= steps; i++)
            {
                float angle = .55f - Mathf.PI * 2.08f * Mathf.Min(i / (float)Segments, _progress);
                Vector2 radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float waviness = 1f + .018f * Mathf.Sin(3f * angle) + .011f * Mathf.Cos(5f * angle);
                Vector2 point = Vector2.Scale(radial, halfSize) * waviness;
                Vector2 normal = new Vector2(radial.x / halfSize.x, radial.y / halfSize.y).normalized;
                Vector2 width = normal * (1.65f + .35f * Mathf.Sin(4f * angle));
                mesh.AddVert(point - width, color, Vector2.zero);
                mesh.AddVert(point + width, color, Vector2.zero);
                if (i == 0) continue;

                int vertex = 2 * i;
                mesh.AddTriangle(vertex - 2, vertex - 1, vertex);
                mesh.AddTriangle(vertex - 1, vertex + 1, vertex);
            }
        }
    }
}
