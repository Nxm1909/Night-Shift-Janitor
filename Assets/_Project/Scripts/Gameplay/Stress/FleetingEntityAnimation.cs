using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local visibility response for the Fleeting Entity trigger.
    /// </summary>
    public sealed class FleetingEntityAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        [SerializeField] private GameObject visualTarget;
        [SerializeField, Min(0f)] private float appearanceDelay;
        [SerializeField, Min(0f)] private float visibleDuration;

        private Coroutine _displayRoutine;
        private bool _prepared;

        public GameObject VisualTarget => visualTarget;
        public float AppearanceDelay => Mathf.Max(0f, appearanceDelay);
        public float VisibleDuration => Mathf.Max(0f, visibleDuration);
        public bool IsVisible => visualTarget != null && visualTarget.activeSelf;

        public void Play()
        {
            if (visualTarget == null)
            {
                Debug.LogError("FleetingEntityAnimation requires a visual target.", this);
                return;
            }

            StopDisplayRoutine();
            if (AppearanceDelay <= 0f)
            {
                ShowAndOptionallyHide();
                return;
            }

            _displayRoutine = StartCoroutine(ShowAfterDelay());
        }

        public void ResetToInitialState()
        {
            StopDisplayRoutine();
            if (visualTarget != null)
            {
                visualTarget.SetActive(false);
            }
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _displayRoutine == null && !IsVisible;

        public bool HasCandidates(in AbnormalContext context) => visualTarget != null;

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            _prepared = HasCandidates(context);
            return _prepared;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared)
            {
                return false;
            }

            _prepared = false;
            Play();
            return visualTarget != null;
        }

        public void ClearPreparedState() => _prepared = false;

        public void SetPaused(bool paused) { }

        private void OnDisable()
        {
            ResetToInitialState();
        }

        private IEnumerator ShowAfterDelay()
        {
            yield return new WaitForSeconds(AppearanceDelay);
            _displayRoutine = null;
            ShowAndOptionallyHide();
        }

        private void ShowAndOptionallyHide()
        {
            visualTarget.SetActive(true);
            if (VisibleDuration > 0f)
            {
                _displayRoutine = StartCoroutine(HideAfterDuration());
            }
        }

        private IEnumerator HideAfterDuration()
        {
            yield return new WaitForSeconds(VisibleDuration);
            _displayRoutine = null;
            if (visualTarget != null)
            {
                visualTarget.SetActive(false);
            }
        }

        private void StopDisplayRoutine()
        {
            if (_displayRoutine == null)
            {
                return;
            }

            StopCoroutine(_displayRoutine);
            _displayRoutine = null;
        }
    }
}
