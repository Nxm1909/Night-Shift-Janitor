using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay
{
    public sealed partial class CampusArrivalCutscene
    {
        [Header("Walking Skip")]
        [SerializeField, Min(.1f)] private float skipHoldSeconds = 3f;
        private float _skipHeldSeconds;
        private bool _consumeEscapeUntilReleased;
        private GameObject _skipHintRoot;
        private TMP_Text _skipHint;
        private Image _skipFill;

        public bool CanSkipWalk => IsPlaying && Run?.currentDay == 1 && cart &&
            elevatorPath != null && elevatorPath.Length >= 2 &&
            Stage == "ElevatorEscort" && cart.IsPushedBy(player.transform);
        public bool ConsumesSkipEscape => CanSkipWalk && Time.timeScale > 0f || _consumeEscapeUntilReleased;
        public float SkipHoldProgress => Mathf.Clamp01(_skipHeldSeconds / Mathf.Max(.1f, skipHoldSeconds));

        private void LockArrivalControls()
        {
            player.LockScriptedControls(this, true);
            look.SetScriptedFreeLook(false);
        }

        private void UpdateSkipInput()
        {
            bool held = Keyboard.current != null && Keyboard.current.escapeKey.isPressed;
            TickSkipHold(held, Time.timeScale > 0f ? Time.unscaledDeltaTime : 0f);
            if (!CanSkipWalk || Time.timeScale <= 0f) { HideSkipHint(); return; }
            EnsureSkipHint();
            _skipHintRoot.SetActive(true);
            _skipHint.text = string.Format(GameLocalization.Pair("Giữ Esc để bỏ qua ({0:0.#} giây)", "Hold Esc to skip ({0:0.#}s)"), Mathf.Max(.1f, skipHoldSeconds));
            _skipFill.rectTransform.anchorMax = new Vector2(SkipHoldProgress, 0f);
        }

        public void TickSkipHold(bool held, float unscaledSeconds)
        {
            if (!held)
            {
                _skipHeldSeconds = 0f;
                _consumeEscapeUntilReleased = false;
                return;
            }
            if (!CanSkipWalk || unscaledSeconds <= 0f)
            {
                _skipHeldSeconds = 0f;
                return;
            }
            _consumeEscapeUntilReleased = true;
            _skipHeldSeconds += Mathf.Max(0f, unscaledSeconds);
            if (_skipHeldSeconds >= Mathf.Max(.1f, skipHoldSeconds)) SkipWalkToElevator();
        }

        public bool SkipWalkToElevator()
        {
            if (!CanSkipWalk) return false;
            _consumeEscapeUntilReleased = true;
            _skipHeldSeconds = 0f;
            StopCoroutine(sequence);
            sequence = null;
            dialogue?.Clear();
            cart.Release();
            Release();
            // The skipped route normally includes signing in and collecting the equipment
            // cart. Preserve that progress so the elevator tutorial can still be completed.
            FindFirstObjectByType<MissionSystem>()?.AcceptMission();
            if (Run != null)
            {
                Run.campusArrivalSeen = true;
                Run.campusArrivalDay = Run.currentDay;
                Run.guardOrientationStep = 2;
            }
            Vector3 end = elevatorPath[elevatorPath.Length - 1];
            Vector3 direction = Vector3.ProjectOnPlane(end - elevatorPath[elevatorPath.Length - 2], Vector3.up).normalized;
            if (direction.sqrMagnitude < .01f) direction = Vector3.forward;
            guard.gameObject.SetActive(true);
            Vector3 feet = end - direction * 3f;
            Vector3 side = Vector3.Cross(Vector3.up, direction);
            PlaceGuard(feet + side * 1.3f + direction * .8f, Quaternion.LookRotation(-direction), true);
            bool capsuleEnabled = capsule.enabled;
            capsule.enabled = false;
            player.transform.position = feet - Vector3.up * (capsule.center.y - capsule.height * .5f) + Vector3.up * .04f;
            capsule.enabled = capsuleEnabled;
            player.transform.rotation = Quaternion.LookRotation(direction);
            look.RestoreCameraPitch(0f);
            float bottom = float.PositiveInfinity;
            foreach (var collider in cart.GetComponentsInChildren<Collider>())
                if (collider.enabled && !collider.isTrigger) bottom = Mathf.Min(bottom, collider.bounds.min.y);
            float centerHeight = float.IsPositiveInfinity(bottom) ? .75f : cart.BodyCenter.y - bottom;
            var cartBody = cart.GetComponent<Rigidbody>();
            cart.transform.rotation = cart.FacingRotation(direction);
            if (cartBody != null) cartBody.rotation = cart.transform.rotation;
            Vector3 targetCenter = end - direction * 1.8f + Vector3.up * (centerHeight + .04f);
            cart.transform.position += targetCenter - cart.BodyCenter;
            if (cartBody != null)
            {
                cartBody.position = cart.transform.position;
                if (!cartBody.isKinematic)
                {
                    cartBody.linearVelocity = Vector3.zero;
                    cartBody.angularVelocity = Vector3.zero;
                }
            }
            movement.RestoreVelocity(Vector3.zero);
            Physics.SyncTransforms();
            LightingModeController.NotifyTeleported(player.transform);
            Completed = false;
            StartOrientationSequence(ElevatorBriefing());
            FacePlayer();
            return true;
        }

        private void EnsureSkipHint()
        {
            if (_skipHintRoot != null) return;
            _skipHintRoot = new GameObject("Arrival skip hint", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _skipHintRoot.transform.SetParent(transform, false);
            var canvas = _skipHintRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 900;
            var scaler = _skipHintRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            var panel = new GameObject("Skip walking", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(_skipHintRoot.transform, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(30f, 190f);
            rect.sizeDelta = new Vector2(430f, 52f);
            panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, .55f);
            panel.GetComponent<Image>().raycastTarget = false;
            var label = new GameObject("Hold Esc", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(panel.transform, false);
            _skipHint = label.GetComponent<TextMeshProUGUI>();
            _skipHint.font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            if (_skipHint.font == null) _skipHint.font = TMP_Settings.defaultFontAsset;
            _skipHint.fontSize = 24f;
            _skipHint.alignment = TextAlignmentOptions.MidlineLeft;
            _skipHint.raycastTarget = false;
            var labelRect = _skipHint.rectTransform;
            labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(12f, 8f); labelRect.offsetMax = new Vector2(-8f, -4f);
            var fillObject = new GameObject("Hold progress", typeof(RectTransform), typeof(Image));
            fillObject.transform.SetParent(panel.transform, false);
            _skipFill = fillObject.GetComponent<Image>();
            _skipFill.type = Image.Type.Simple;
            _skipFill.color = Color.white; _skipFill.raycastTarget = false;
            var fillRect = _skipFill.rectTransform;
            fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.right;
            fillRect.pivot = Vector2.zero; fillRect.offsetMin = Vector2.zero; fillRect.offsetMax = new Vector2(0f, 3f);
        }

        private void HideSkipHint()
        {
            if (_skipHintRoot != null) _skipHintRoot.SetActive(false);
        }
    }
}
