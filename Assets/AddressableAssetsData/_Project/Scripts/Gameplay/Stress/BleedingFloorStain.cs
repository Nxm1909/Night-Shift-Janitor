using UnityEngine;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Save;
using System.Collections;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Owns the single persistent floor stain used by the bleeding event.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class BleedingFloorStain : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer stainRenderer;
        [SerializeField] private MeshRenderer bloodPoolRenderer;
        [SerializeField] private Collider interactionCollider;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private bool _cleanedThisActivation;
        private bool _missionActivationEnabled;
        private bool _objectiveActivated;
        private Coroutine _cleanFade;
        private Vector3 _shownScale;
        private Color _shownColor;
        private Vector3 _shownPoolScale;
        private Color _shownPoolColor;
        private MaterialPropertyBlock _poolPropertyBlock;
        private bool _visualDefaultsCaptured;

        public bool IsVisible => stainRenderer != null && stainRenderer.enabled ||
                                 bloodPoolRenderer != null && bloodPoolRenderer.enabled;
        public bool IsCleanedThisActivation => _cleanedThisActivation;

        public void CaptureSaveData(BleedingStainSaveData data)
        {
            if (data == null) return;
            data.stableId = PersistentWorldObject.EnsureIdentity(gameObject).StableId;
            data.position = transform.position;
            data.rotation = transform.rotation;
            data.visible = IsVisible;
            data.cleanedThisActivation = _cleanedThisActivation;
            data.missionActivationEnabled = _missionActivationEnabled;
            data.objectiveActivated = _objectiveActivated;
        }

        public bool CanRestoreSaveData(BleedingStainSaveData data)
        {
            return data != null && data.stableId == PersistentWorldObject.EnsureIdentity(gameObject).StableId &&
                   IsFinite(data.position) && IsFinite(data.rotation) &&
                   (!data.cleanedThisActivation || !data.visible) && (!data.objectiveActivated || data.missionActivationEnabled);
        }

        public bool RestoreSaveData(BleedingStainSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            ResolveRenderer();
            ResolvePoolRenderer();
            ResolveCollider();
            CaptureVisualDefaults();
            transform.SetPositionAndRotation(data.position, data.rotation);
            _cleanedThisActivation = data.cleanedThisActivation;
            _missionActivationEnabled = data.missionActivationEnabled;
            _objectiveActivated = data.objectiveActivated;
            if (stainRenderer != null)
            {
                stainRenderer.enabled = data.visible;
                stainRenderer.transform.localScale = _shownScale;
                stainRenderer.color = _shownColor;
            }
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.enabled = data.visible;
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
            }
            if (interactionCollider != null) interactionCollider.enabled = data.visible && !_cleanedThisActivation;
            return true;
        }

        private void Awake()
        {
            ResolveRenderer();
            ResolvePoolRenderer();
            ResolveCollider();
            CaptureVisualDefaults();
            ClearStain();
        }

        private void OnEnable()
        {
            if (_cleanedThisActivation) ClearStain();
        }

        private void OnDisable()
        {
            StopCleaningFade();
        }

        public void ShowAt(Vector3 position, Quaternion rotation)
        {
            ResolveRenderer();
            ResolvePoolRenderer();
            ResolveCollider();
            CaptureVisualDefaults();
            if (_cleanedThisActivation) return;
            if (stainRenderer == null)
            {
                Debug.LogError($"[{nameof(BleedingFloorStain)}] '{name}' requires a SpriteRenderer.", this);
                return;
            }

            transform.SetPositionAndRotation(position, rotation);
            stainRenderer.enabled = true;
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
                bloodPoolRenderer.enabled = true;
            }
            if (interactionCollider != null) interactionCollider.enabled = true;
            if (_missionActivationEnabled && !_objectiveActivated)
            {
                _objectiveActivated = true;
                MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);
            }
        }

        public void BeginActivation(bool activateMissionObjective)
        {
            ResolveRenderer();
            ResolvePoolRenderer();
            CaptureVisualDefaults();
            StopCleaningFade();
            _cleanedThisActivation = false;
            _missionActivationEnabled = activateMissionObjective;
            _objectiveActivated = false;
            ClearStain();
        }

        public void CleanByPlayer()
        {
            if (_cleanedThisActivation) return;
            _cleanedThisActivation = true;
            ResolveRenderer();
            ResolvePoolRenderer();
            ResolveCollider();
            CaptureVisualDefaults();
            if (interactionCollider != null) interactionCollider.enabled = false;
            if (stainRenderer == null && bloodPoolRenderer == null) { ClearStain(); return; }
            StopCleaningFade();
            _cleanFade = StartCoroutine(FadeStainOut());
        }

        private IEnumerator FadeStainOut()
        {
            const float duration = 0.8f;
            float elapsed = 0f;
            Color startColor = stainRenderer.color;
            while (elapsed < duration && (stainRenderer != null || bloodPoolRenderer != null))
            {
                elapsed += Time.deltaTime;
                float remaining = 1f - Mathf.Clamp01(elapsed / duration);
                if (stainRenderer != null)
                {
                    stainRenderer.transform.localScale = _shownScale * remaining;
                    Color color = startColor;
                    color.a = _shownColor.a * remaining;
                    stainRenderer.color = color;
                }
                if (bloodPoolRenderer != null)
                {
                    bloodPoolRenderer.transform.localScale = _shownPoolScale * remaining;
                    SetPoolAlpha(remaining);
                }
                yield return null;
            }
            _cleanFade = null;
            if (stainRenderer != null) stainRenderer.enabled = false;
            if (bloodPoolRenderer != null) bloodPoolRenderer.enabled = false;
            if (interactionCollider != null) interactionCollider.enabled = false;
            if (stainRenderer != null)
            {
                stainRenderer.transform.localScale = _shownScale;
                stainRenderer.color = _shownColor;
            }
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
            }
        }

        private void StopCleaningFade()
        {
            if (_cleanFade != null) StopCoroutine(_cleanFade);
            _cleanFade = null;
            if (stainRenderer != null)
            {
                stainRenderer.transform.localScale = _shownScale;
                stainRenderer.color = _shownColor;
            }
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
            }
        }

        /// <summary>
        /// Future cleaning-tool hook. Hides the stain without destroying the scene object.
        /// </summary>
        public void ClearStain()
        {
            ResolveRenderer();
            ResolvePoolRenderer();
            CaptureVisualDefaults();
            StopCleaningFade();
            if (stainRenderer != null)
            {
                stainRenderer.enabled = false;
            }
            if (bloodPoolRenderer != null) bloodPoolRenderer.enabled = false;

            ResolveCollider();
            if (interactionCollider != null) interactionCollider.enabled = false;
        }

        private void ResolveRenderer()
        {
            if (stainRenderer == null)
            {
                stainRenderer = GetComponent<SpriteRenderer>();
            }
        }

        private void ResolveCollider()
        {
            if (interactionCollider == null) interactionCollider = GetComponent<Collider>();
        }

        private void ResolvePoolRenderer()
        {
            if (bloodPoolRenderer != null) return;
            Transform visual = transform.Find("BloodPoolVisual");
            if (visual != null) bloodPoolRenderer = visual.GetComponent<MeshRenderer>();
        }

        private void CaptureVisualDefaults()
        {
            if (_visualDefaultsCaptured || stainRenderer == null && bloodPoolRenderer == null) return;
            if (stainRenderer != null)
            {
                _shownScale = stainRenderer.transform.localScale;
                _shownColor = stainRenderer.color;
            }
            if (bloodPoolRenderer != null)
            {
                _shownPoolScale = bloodPoolRenderer.transform.localScale;
                Material material = bloodPoolRenderer.sharedMaterial;
                _shownPoolColor = material != null && material.HasProperty(BaseColorId)
                    ? material.GetColor(BaseColorId)
                    : Color.white;
                _poolPropertyBlock = new MaterialPropertyBlock();
            }
            _visualDefaultsCaptured = true;
        }

        private void SetPoolAlpha(float multiplier)
        {
            if (bloodPoolRenderer == null) return;
            _poolPropertyBlock ??= new MaterialPropertyBlock();
            bloodPoolRenderer.GetPropertyBlock(_poolPropertyBlock);
            Color color = _shownPoolColor;
            color.a *= Mathf.Clamp01(multiplier);
            _poolPropertyBlock.SetColor(BaseColorId, color);
            bloodPoolRenderer.SetPropertyBlock(_poolPropertyBlock);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
    }
}
