using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class LightFlickerAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [SerializeField] private Renderer emissiveRenderer;
        [SerializeField] private Light targetLight;
        [SerializeField, Min(1)] private int pulseCount = 6;
        [SerializeField, Min(0.02f)] private float pulseInterval = 0.2f;
        [SerializeField, Min(0f)] private float createdLightIntensity = 1.5f;
        [SerializeField, Min(0f)] private float createdLightRange = 4f;
        [SerializeField] private Color createdLightColor = new(1f, 0.92f, 0.72f, 1f);

        private MaterialPropertyBlock _propertyBlock;
        private Coroutine _flickerRoutine;
        private Color _initialEmissionColor;
        private bool _hasEmissionColor;
        private bool _initialLightEnabled;
        private float _initialLightIntensity;
        private bool _initialized;
        private bool _prepared;

        private void Awake()
        {
            _propertyBlock = new MaterialPropertyBlock();
            ResolveTargets();
            CaptureInitialState();
        }

        private void OnDisable()
        {
            ResetToInitialState();
        }

        public void Play()
        {
            if (!_initialized)
            {
                return;
            }

            ResetToInitialState();
            _flickerRoutine = StartCoroutine(FlickerRoutine());
        }

        public void ResetToInitialState()
        {
            if (_flickerRoutine != null)
            {
                StopCoroutine(_flickerRoutine);
                _flickerRoutine = null;
            }

            if (!_initialized)
            {
                return;
            }

            SetEmission(_initialEmissionColor);

            if (targetLight != null)
            {
                targetLight.enabled = _initialLightEnabled;
                targetLight.intensity = _initialLightIntensity;
            }
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _flickerRoutine == null;

        public bool HasCandidates(in AbnormalContext context) => _initialized;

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
            return true;
        }

        public void ClearPreparedState() => _prepared = false;

        public void SetPaused(bool paused) { }

        private IEnumerator FlickerRoutine()
        {
            SetOff();

            float halfPulse = pulseInterval * 0.5f;
            for (int index = 0; index < pulseCount; index++)
            {
                yield return new WaitForSeconds(halfPulse);
                SetOn();
                yield return new WaitForSeconds(halfPulse);
                SetOff();
            }

            _flickerRoutine = null;
        }

        private void ResolveTargets()
        {
            if (emissiveRenderer == null)
            {
                foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
                {
                    if (candidate.transform.name == "CeilingLight")
                    {
                        emissiveRenderer = candidate;
                        break;
                    }
                }
            }

            if (emissiveRenderer == null)
            {
                emissiveRenderer = GetComponentInChildren<Renderer>(true);
            }

            if (targetLight == null && emissiveRenderer != null)
            {
                targetLight = emissiveRenderer.GetComponent<Light>();
                if (targetLight == null)
                {
                    targetLight = emissiveRenderer.gameObject.AddComponent<Light>();
                    targetLight.type = LightType.Point;
                    targetLight.range = createdLightRange;
                    targetLight.intensity = createdLightIntensity;
                    targetLight.color = createdLightColor;
                    targetLight.shadows = LightShadows.None;
                    targetLight.enabled = false;
                }
            }
        }

        private void CaptureInitialState()
        {
            if (emissiveRenderer != null && emissiveRenderer.sharedMaterial != null && emissiveRenderer.sharedMaterial.HasProperty(EmissionColorId))
            {
                _initialEmissionColor = emissiveRenderer.sharedMaterial.GetColor(EmissionColorId);
                _hasEmissionColor = true;
            }

            if (targetLight != null)
            {
                _initialLightEnabled = targetLight.enabled;
                _initialLightIntensity = targetLight.intensity;
            }

            _initialized = emissiveRenderer != null && (_hasEmissionColor || targetLight != null);
        }

        private void SetOn()
        {
            SetEmission(_initialEmissionColor);
            if (targetLight != null)
            {
                targetLight.enabled = true;
                targetLight.intensity = _initialLightIntensity;
            }
        }

        private void SetOff()
        {
            SetEmission(Color.black);
            if (targetLight != null)
            {
                targetLight.enabled = false;
            }
        }

        private void SetEmission(Color color)
        {
            if (!_hasEmissionColor || emissiveRenderer == null)
            {
                return;
            }

            emissiveRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetColor(EmissionColorId, color);
            emissiveRenderer.SetPropertyBlock(_propertyBlock);
        }
    }
}
