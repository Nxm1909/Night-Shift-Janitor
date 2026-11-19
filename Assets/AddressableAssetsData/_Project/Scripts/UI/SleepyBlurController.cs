using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay.Items;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.UI
{
    [DisallowMultipleComponent]
    public sealed class SleepyBlurController : MonoBehaviour
    {
        private static readonly int BlurStrengthId = Shader.PropertyToID("_SleepyBlurStrength");
        private static readonly int BlurRadiusId = Shader.PropertyToID("_SleepyBlurMaxRadiusPixels");

        [SerializeField] private PlayerEffectManager effects;
        [SerializeField] private FullScreenPassRendererFeature[] blurFeatures;
        [SerializeField, Min(0.01f)] private float blurTransitionSeconds = 0.5f;
        [SerializeField, Range(0f, 1f)] private float maxBlurStrength = 1f;
        [SerializeField, Min(0f), Tooltip("Blur radius at full strength, in pixels at 1080p.")]
        private float maxBlurRadiusPixels = 24f;

        private Coroutine _blurRoutine;
        private float _currentStrength;
        private bool _scareBlur;

        public float CurrentStrength => _scareBlur ? 1f : _currentStrength;

        public void SetScareBlur(bool active)
        {
            if (_scareBlur == active) return;
            _scareBlur = active;
            if (active) ResolveRendererFeaturesIfNeeded();
            SetBlurStrength(_currentStrength);
            SetFeaturesActive(active || _blurRoutine != null);
        }

        private void Awake()
        {
            effects ??= GetComponent<PlayerEffectManager>();
            ResolveRendererFeaturesIfNeeded();
            SetBlurRadius();
            SetBlurStrength(0f);
            SetFeaturesActive(false);
        }

        private void OnValidate()
        {
            maxBlurRadiusPixels = Mathf.Max(0f, maxBlurRadiusPixels);
            SetBlurRadius();
        }

        private void OnEnable()
        {
            if (effects == null)
            {
                return;
            }

            effects.VisionStateChanged += HandleVisionStateChanged;
            HandleVisionStateChanged(effects.IsSleepy);
        }

        private void OnDisable()
        {
            _scareBlur = false;
            if (effects != null)
            {
                effects.VisionStateChanged -= HandleVisionStateChanged;
            }

            StopBlurRoutine();
            SetBlurStrength(0f);
            SetFeaturesActive(false);
        }

        private void HandleVisionStateChanged(bool isSleepy)
        {
            StopBlurRoutine();

            if (!isActiveAndEnabled)
            {
                SetBlurStrength(0f);
                SetFeaturesActive(false);
                return;
            }

            if (isSleepy)
            {
                ResolveRendererFeaturesIfNeeded();
                SetFeaturesActive(true);
                _blurRoutine = StartCoroutine(PulseRoutine());
            }
            else
            {
                _blurRoutine = StartCoroutine(FadeOutRoutine());
            }
        }

        private IEnumerator PulseRoutine()
        {
            float cycleSeconds = effects != null ? effects.SleepyBlurCycleSeconds : 1f;
            float halfCycle = Mathf.Max(0.01f, cycleSeconds * 0.5f);

            while (effects != null && effects.IsSleepy)
            {
                yield return AnimateStrength(maxBlurStrength, halfCycle);
                if (effects == null || !effects.IsSleepy)
                {
                    break;
                }

                yield return AnimateStrength(0f, halfCycle);
                cycleSeconds = effects.SleepyBlurCycleSeconds;
                halfCycle = Mathf.Max(0.01f, cycleSeconds * 0.5f);
            }

            _blurRoutine = null;
        }

        private IEnumerator FadeOutRoutine()
        {
            yield return AnimateStrength(0f, blurTransitionSeconds);
            SetFeaturesActive(false);
            _blurRoutine = null;
        }

        private IEnumerator AnimateStrength(float target, float duration)
        {
            float start = _currentStrength;
            if (duration <= 0f)
            {
                SetBlurStrength(target);
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float normalized = Mathf.Clamp01(elapsed / duration);
                SetBlurStrength(Mathf.SmoothStep(start, target, normalized));
                yield return null;
            }

            SetBlurStrength(target);
        }

        private void StopBlurRoutine()
        {
            if (_blurRoutine == null)
            {
                return;
            }

            StopCoroutine(_blurRoutine);
            _blurRoutine = null;
        }

        private void SetBlurStrength(float value)
        {
            _currentStrength = Mathf.Clamp01(value);
            Shader.SetGlobalFloat(BlurStrengthId, CurrentStrength);
        }

        private void SetBlurRadius()
        {
            Shader.SetGlobalFloat(BlurRadiusId, maxBlurRadiusPixels);
        }

        private void SetFeaturesActive(bool active)
        {
            if (blurFeatures == null)
            {
                return;
            }

            foreach (FullScreenPassRendererFeature feature in blurFeatures)
            {
                feature?.SetActive(active || _scareBlur);
            }
        }

        private void ResolveRendererFeaturesIfNeeded()
        {
            if (blurFeatures != null && blurFeatures.Length > 0)
            {
                return;
            }

            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
            {
                return;
            }

            List<FullScreenPassRendererFeature> discovered = new();
            foreach (ScriptableRendererData rendererData in pipeline.rendererDataList)
            {
                if (rendererData == null)
                {
                    continue;
                }

                foreach (ScriptableRendererFeature feature in rendererData.rendererFeatures)
                {
                    if (feature is FullScreenPassRendererFeature fullScreenFeature &&
                        fullScreenFeature.name == "SleepyBlur")
                    {
                        discovered.Add(fullScreenFeature);
                    }
                }
            }

            blurFeatures = discovered.ToArray();
        }
    }
}
