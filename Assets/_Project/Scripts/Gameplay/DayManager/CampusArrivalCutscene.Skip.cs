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
        private string _skipHintStage;

        public bool CanSkipWalk => IsPlaying && Run?.currentDay == 1 &&
            elevatorPath != null && elevatorPath.Length >= 2 && Stage == "ElevatorEscort";
        public bool CanSkipArrival => IsPlaying && (Stage == "EnterGate" || Stage == "LookAround" || Stage == "Escort" || Stage == "Notebook");
        public bool CanSkip => CanSkipWalk || CanSkipArrival;
        public bool ConsumesSkipEscape => CanSkip && Time.timeScale > 0f || _consumeEscapeUntilReleased || IsIntroPlaying;
        public float SkipHoldProgress => Mathf.Clamp01(_skipHeldSeconds / Mathf.Max(.1f, skipHoldSeconds));

        private void LockArrivalControls()
        {
            player.LockScriptedControls(this, true);
            StopArrivalMotion();
            look.SetScriptedFreeLook(false);
        }

        private void UpdateSkipInput()
        {
            bool held = (Keyboard.current != null && Keyboard.current.escapeKey.isPressed) || TouchControls.ScreenHeldToSkip;
            if (_skipHintStage != Stage) { _skipHintStage = Stage; _skipHeldSeconds = 0f; HideSkipHint(); }
            TickSkipHold(held, Time.timeScale > 0f ? Time.unscaledDeltaTime : 0f);
            // Touch: the hint stays up while skipping is possible, so the player knows to hold the screen.
            bool showHint = held || (CanSkip && TouchControls.TouchedWithin(SkipHintSeconds));
            if (!CanSkip || Time.timeScale <= 0f || !showHint) { HideSkipHint(); return; }
            EnsureSkipHint();
            _skipHintRoot.SetActive(true);
            _skipHint.text = SkipHintText;
            _skipFill.rectTransform.anchorMax = new Vector2(SkipHoldProgress, 0f);
        }

        /// <summary>Touch: the skip hint appears for a moment after the player touches the screen.</summary>
        private const float SkipHintSeconds = 2.5f;

        /// <summary>Touch: holding a finger still anywhere on the screen stands in for holding Esc.</summary>
        private static string SkipHintText => MobilePlatform.IsMobile
            ? GameLocalization.Pair("Giữ màn hình để bỏ qua", "Hold the screen to skip")
            : GameLocalization.Pair("Giữ Esc để bỏ qua", "Hold Esc to skip");

        public void TickSkipHold(bool held, float unscaledSeconds)
        {
            if (!held)
            {
                _skipHeldSeconds = 0f;
                _consumeEscapeUntilReleased = false;
                return;
            }
            if (!CanSkip || unscaledSeconds <= 0f)
            {
                _skipHeldSeconds = 0f;
                return;
            }
            _consumeEscapeUntilReleased = true;
            _skipHeldSeconds += Mathf.Max(0f, unscaledSeconds);
            if (_skipHeldSeconds >= Mathf.Max(.1f, skipHoldSeconds))
            {
                if (CanSkipWalk) SkipWalkToElevator();
                else SkipArrivalStage();
            }
        }

        public bool SkipArrivalStage()
        {
            if (!CanSkipArrival) return false;
            bool entering = Stage == "EnterGate" || Stage == "LookAround";
            StopCoroutine(sequence); sequence = null;
            dialogue?.Clear(); look.CancelFocus();
            _skipHeldSeconds = 0f; _consumeEscapeUntilReleased = true; HideSkipHint();
            if (entering)
            {
                // After the intro film the player already stands inside the gate.
                if (!_arrivedFromIntro) PlacePlayerAtFloor(entrancePath[entrancePath.Length - 1]);
                look.RestoreCameraPitch(0f);
                sequence = StartCoroutine(ContinueAfterGate());
            }
            else
            {
                guard.gameObject.SetActive(true);
                PlaceGuard(notebookStandPoint, Quaternion.identity, true);
                Vector3 away = Vector3.ProjectOnPlane(notebookStandPoint - notebook.FocusPoint, Vector3.up).normalized;
                if (away.sqrMagnitude < .01f) away = Vector3.back;
                Vector3 landing = notebook.FocusPoint + away * 1.8f;
                landing.y = notebookStandPoint.y; // The book can be mounted above the floor in the current map.
                PlacePlayerAtFloor(landing);
                player.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(notebook.FocusPoint - player.transform.position, Vector3.up));
                FacePlayer(); look.RestoreCameraPitch(0f);
                if (Run != null) { Run.campusArrivalSeen = true; Run.campusArrivalDay = Run.currentDay; Run.guardOrientationStep = 1; }
                Completed = true; Stage = "AwaitNotebook"; Release();
            }
            return true;
        }

        private void PlacePlayerAtFloor(Vector3 floor)
        {
            bool wasEnabled = capsule.enabled; capsule.enabled = false;
            player.transform.position = floor - Vector3.up * (capsule.center.y - capsule.height * .5f) + Vector3.up * .04f;
            capsule.enabled = wasEnabled; movement.RestoreVelocity(Vector3.zero);
            Physics.SyncTransforms(); LightingModeController.NotifyTeleported(player.transform);
        }

        public bool SkipWalkToElevator()
        {
            if (!CanSkipWalk) return false;
            _consumeEscapeUntilReleased = true;
            _skipHeldSeconds = 0f;
            StopCoroutine(sequence);
            sequence = null;
            dialogue?.Clear();
            Release();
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
            if (MobilePlatform.IsMobile)
            {
                // Top-right: the subtitles and the dialogue box own the bottom of a phone screen.
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
                rect.anchoredPosition = new Vector2(-40f, -40f);
            }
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
