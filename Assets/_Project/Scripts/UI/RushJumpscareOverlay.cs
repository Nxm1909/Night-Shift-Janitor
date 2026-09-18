using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Shared full-screen Rush image used by prototype interactions.
    /// </summary>
    [RequireComponent(typeof(CanvasGroup))]
    [RequireComponent(typeof(Image))]
    public sealed class RushJumpscareOverlay : MonoBehaviour
    {
        [SerializeField] private Image image;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField, Min(0f)] private float displayDuration = 1f;
        [SerializeField, Min(0f)] private float fadeOutDuration;

        private Coroutine _playRoutine;

        public bool IsPlaying => _playRoutine != null;
        public float DisplayDuration => Mathf.Max(0f, displayDuration);
        public float FadeOutDuration => Mathf.Max(0f, fadeOutDuration);

        private void Reset()
        {
            image = GetComponent<Image>();
            canvasGroup = GetComponent<CanvasGroup>();
        }

        private void Awake()
        {
            if (image == null)
            {
                image = GetComponent<Image>();
            }

            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
            }

            SetHidden();
        }

        private void OnDisable()
        {
            if (_playRoutine != null)
            {
                StopCoroutine(_playRoutine);
                _playRoutine = null;
            }

            if (canvasGroup != null && image != null)
            {
                SetHidden();
            }
        }

        public bool Play(Action onHidden = null)
        {
            if (_playRoutine != null)
            {
                return false;
            }

            if (image == null || canvasGroup == null)
            {
                Debug.LogError("RushJumpscareOverlay requires an Image and CanvasGroup.", this);
                return false;
            }

            _playRoutine = StartCoroutine(PlaySequence(onHidden));
            return true;
        }

        /// <summary>
        /// Stops the active preview/sequence and restores the hidden overlay state.
        /// </summary>
        public void ResetToHidden()
        {
            if (_playRoutine != null)
            {
                StopCoroutine(_playRoutine);
                _playRoutine = null;
            }

            if (image != null && canvasGroup != null)
            {
                SetHidden();
            }
        }

        private IEnumerator PlaySequence(Action onHidden)
        {
            image.enabled = true;
            canvasGroup.alpha = 1f;

            // Always yield once so a zero-duration configuration still leaves
            // StartCoroutine with a valid active handle before this routine ends.
            yield return null;

            if (DisplayDuration > 0f)
            {
                yield return new WaitForSeconds(DisplayDuration);
            }

            if (FadeOutDuration > 0f)
            {
                float elapsed = 0f;
                while (elapsed < FadeOutDuration)
                {
                    elapsed += Time.deltaTime;
                    canvasGroup.alpha = Mathf.Lerp(1f, 0f, elapsed / FadeOutDuration);
                    yield return null;
                }
            }

            SetHidden();
            _playRoutine = null;
            onHidden?.Invoke();
        }

        private void SetHidden()
        {
            canvasGroup.alpha = 0f;
            image.enabled = false;
        }
    }
}
