using UnityEngine;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Save;
using System.Collections;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Owns the single persistent floor stain used by the bleeding event.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class BleedingFloorStain : MonoBehaviour, IHoldInteractionProgress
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
        private SpriteRenderer _bloodArtworkRenderer;
        private Vector3 _shownArtworkScale;
        private Color _shownArtworkColor;
        private Vector3 _shownPoolScale;
        private Color _shownPoolColor;
        private MaterialPropertyBlock _poolPropertyBlock;
        private bool _visualDefaultsCaptured;

        public bool IsVisible => !_cleanedThisActivation && (stainRenderer != null && stainRenderer.enabled ||
                                 _bloodArtworkRenderer != null && _bloodArtworkRenderer.enabled ||
                                 bloodPoolRenderer != null && bloodPoolRenderer.enabled);
        public bool IsCleanedThisActivation => _cleanedThisActivation;
        public event System.Action Cleaned;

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
            EnsureBloodArtworkVisual();
            CaptureVisualDefaults();
            StopCleaningFade();
            transform.SetPositionAndRotation(data.position, data.rotation);
            _cleanedThisActivation = data.cleanedThisActivation;
            _missionActivationEnabled = data.missionActivationEnabled;
            _objectiveActivated = data.objectiveActivated;
            SetVisibleSprite(data.visible);
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.enabled = data.visible;
                if (_bloodArtworkRenderer != null) bloodPoolRenderer.enabled = false;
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
            EnsureBloodArtworkVisual();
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
            if (_cleanedThisActivation)
            {
                SetVisibleSprite(false);
                if (bloodPoolRenderer != null) bloodPoolRenderer.enabled = false;
                if (interactionCollider != null) interactionCollider.enabled = false;
            }
        }

        public void ShowAt(Vector3 position, Quaternion rotation)
        {
            ResolveRenderer();
            ResolvePoolRenderer();
            ResolveCollider();
            EnsureBloodArtworkVisual();
            CaptureVisualDefaults();
            if (_cleanedThisActivation) return;
            if (stainRenderer == null)
            {
                Debug.LogError($"[{nameof(BleedingFloorStain)}] '{name}' requires a SpriteRenderer.", this);
                return;
            }

            transform.SetPositionAndRotation(position, rotation);
            SetVisibleSprite(true);
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
                bloodPoolRenderer.enabled = _bloodArtworkRenderer == null;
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
            Cleaned?.Invoke();
            ResolveRenderer();
            ResolvePoolRenderer();
            ResolveCollider();
            CaptureVisualDefaults();
            if (interactionCollider != null) interactionCollider.enabled = false;
            if (stainRenderer == null && bloodPoolRenderer == null) { ClearStain(); return; }
            StopCleaningFade(false);
            if (_bloodArtworkRenderer != null && _bloodArtworkRenderer.transform.localScale.sqrMagnitude < 0.000001f)
                FinishCleaningFade();
            else if (Application.isPlaying && isActiveAndEnabled && gameObject.activeInHierarchy)
                _cleanFade = StartCoroutine(FadeStainOut());
            else
                FinishCleaningFade();
        }

        public void SetHoldProgress(float normalizedProgress)
        {
            if (_cleanedThisActivation || !isActiveAndEnabled) return;

            EnsureBloodArtworkVisual();
            CaptureVisualDefaults();
            float remaining = 1f - Mathf.Clamp01(normalizedProgress);
            if (_bloodArtworkRenderer != null)
            {
                _bloodArtworkRenderer.transform.localScale = _shownArtworkScale * remaining;
            }
            else if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.transform.localScale = _shownPoolScale * remaining;
            }
        }

        private IEnumerator FadeStainOut()
        {
            const float duration = 0.8f;
            float elapsed = 0f;
            SpriteRenderer visibleSprite = GetVisibleSprite();
            Vector3 startSpriteScale = visibleSprite != null ? visibleSprite.transform.localScale : Vector3.one;
            Color startSpriteColor = visibleSprite != null ? visibleSprite.color : Color.white;
            Vector3 startPoolScale = bloodPoolRenderer != null ? bloodPoolRenderer.transform.localScale : Vector3.one;
            while (elapsed < duration && (visibleSprite != null || bloodPoolRenderer != null))
            {
                elapsed += Time.deltaTime;
                float remaining = 1f - Mathf.Clamp01(elapsed / duration);
                if (visibleSprite != null)
                {
                    visibleSprite.transform.localScale = startSpriteScale * remaining;
                    Color color = startSpriteColor;
                    color.a = startSpriteColor.a * remaining;
                    visibleSprite.color = color;
                }
                if (bloodPoolRenderer != null)
                {
                    bloodPoolRenderer.transform.localScale = startPoolScale * remaining;
                    SetPoolAlpha(remaining);
                }
                yield return null;
            }
            FinishCleaningFade();
        }

        private void FinishCleaningFade()
        {
            _cleanFade = null;
            SetVisibleSprite(false);
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.enabled = false;
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
            }
            if (interactionCollider != null) interactionCollider.enabled = false;
            ResetVisualTransforms();
        }

        private void StopCleaningFade(bool restoreVisuals = true)
        {
            if (_cleanFade != null) StopCoroutine(_cleanFade);
            _cleanFade = null;
            if (restoreVisuals) ResetVisualTransforms();
        }

        private void ResetVisualTransforms()
        {
            if (stainRenderer != null)
            {
                stainRenderer.transform.localScale = _shownScale;
                stainRenderer.color = _shownColor;
            }
            if (_bloodArtworkRenderer != null)
            {
                _bloodArtworkRenderer.transform.localScale = _shownArtworkScale;
                _bloodArtworkRenderer.color = _shownArtworkColor;
            }
            if (bloodPoolRenderer != null)
            {
                bloodPoolRenderer.transform.localScale = _shownPoolScale;
                SetPoolAlpha(1f);
            }
        }

        private void SetVisibleSprite(bool visible)
        {
            if (stainRenderer != null) stainRenderer.enabled = visible && _bloodArtworkRenderer == null;
            if (_bloodArtworkRenderer != null) _bloodArtworkRenderer.enabled = visible;
        }

        /// <summary>
        /// Future cleaning-tool hook. Hides the stain without destroying the scene object.
        /// </summary>
        public void ClearStain()
        {
            ResolveRenderer();
            ResolvePoolRenderer();
            EnsureBloodArtworkVisual();
            CaptureVisualDefaults();
            StopCleaningFade();
            SetVisibleSprite(false);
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

        private void EnsureBloodArtworkVisual()
        {
            if (_bloodArtworkRenderer != null || stainRenderer == null || stainRenderer.sprite == null) return;

            GameObject artworkObject = new GameObject("BloodArtworkVisual");
            artworkObject.transform.SetParent(transform, false);
            _bloodArtworkRenderer = artworkObject.AddComponent<SpriteRenderer>();
            _bloodArtworkRenderer.sprite = stainRenderer.sprite;
            _bloodArtworkRenderer.color = stainRenderer.color;
            _bloodArtworkRenderer.sharedMaterial = stainRenderer.sharedMaterial;
            _bloodArtworkRenderer.sortingLayerID = stainRenderer.sortingLayerID;
            _bloodArtworkRenderer.sortingOrder = stainRenderer.sortingOrder;
            _bloodArtworkRenderer.flipX = stainRenderer.flipX;
            _bloodArtworkRenderer.flipY = stainRenderer.flipY;
            _bloodArtworkRenderer.maskInteraction = stainRenderer.maskInteraction;
            _bloodArtworkRenderer.enabled = false;
            stainRenderer.enabled = false;
        }

        private void CaptureVisualDefaults()
        {
            if (_visualDefaultsCaptured || stainRenderer == null && bloodPoolRenderer == null && _bloodArtworkRenderer == null) return;
            if (stainRenderer != null)
            {
                _shownScale = stainRenderer.transform.localScale;
                _shownColor = stainRenderer.color;
            }
            if (_bloodArtworkRenderer != null)
            {
                _shownArtworkScale = _bloodArtworkRenderer.transform.localScale;
                _shownArtworkColor = _bloodArtworkRenderer.color;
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

        private SpriteRenderer GetVisibleSprite()
        {
            if (_bloodArtworkRenderer != null) return _bloodArtworkRenderer;
            return stainRenderer != null && stainRenderer.sprite != null ? stainRenderer : null;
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
