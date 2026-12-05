using System;
using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    [RequireComponent(typeof(AudioSource))]
    [DisallowMultipleComponent]
    public sealed class PlayerItemUseController : MonoBehaviour, IInteractable
    {
        [SerializeField] private InventorySystem inventory;
        [SerializeField] private PlayerEffectManager effects;
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private AudioSource itemUseAudioSource;
        [Header("Near-Player Visibility")]
        [SerializeField] private Light nearVisibilityLight;
        [SerializeField] private Light nearVisibilityBounceLight;
        [SerializeField, Min(0.1f)] private float flashlightOnVisibilityRange = 2.7f;
        [SerializeField, Min(0.1f)] private float flashlightOffVisibilityRange = 1f;
        [SerializeField, Min(0f)] private float flashlightOnVisibilityIntensity = 2.9f;
        [SerializeField, Min(0f)] private float flashlightOffVisibilityIntensity = 0.65f;
        [SerializeField, Range(1f, 179f)] private float flashlightOnVisibilitySpotAngle = 75f;
        [SerializeField, Range(1f, 179f)] private float flashlightOffVisibilitySpotAngle = 70f;
        [SerializeField, Range(0f, 179f)] private float flashlightOnVisibilityInnerSpotAngle = 25f;
        [SerializeField, Range(0f, 179f)] private float flashlightOffVisibilityInnerSpotAngle = 55f;
        [SerializeField, Min(0.1f)] private float flashlightOnBounceRange = 1.5f;
        [SerializeField, Min(0.1f)] private float flashlightOffBounceRange = 1f;
        [SerializeField, Min(0f)] private float flashlightOnBounceIntensity = 0.35f;
        [SerializeField, Min(0f)] private float flashlightOffBounceIntensity = 0.12f;

        public event Action<string> FeedbackRequested;

        private Coroutine _useSfxFadeRoutine;
        private bool _isUseSfxPlaying;
        private float _sourceBaseVolume = 1f;
        private float _sourceBasePitch = 1f;
        private bool _flashlightSuppressed;
        private FlashlightHeldVisual _suppressedFlashlight;

        public bool CanInteract
        {
            get
            {
                ItemDataSO item = ActiveItem;
                return item != null && item.CanUse && item.UseSettings.Kind != ItemUseKind.FlashlightToggle &&
                    inventory != null && inventory.ActiveHeldVisual != null;
            }
        }

        public ItemDataSO ActiveItem => inventory != null ? inventory.ActiveItemData : null;

        public float InteractionSpeedMultiplier => effects == null
            ? 1f
            : Mathf.Max(0.01f, effects.InteractionSpeedMultiplier);

        public string InteractionPrompt
        {
            get
            {
                ItemDataSO item = ActiveItem;
                return item == null ? string.Empty : item.UseSettings.GetPrompt(item.ItemName);
            }
        }

        public float HoldDuration
        {
            get
            {
                ItemDataSO item = ActiveItem;
                return item == null ? 0.4f : item.UseSettings.HoldDuration;
            }
        }

        public float GetEffectiveHoldDuration(float baseDuration)
        {
            return Mathf.Max(0f, baseDuration) / InteractionSpeedMultiplier;
        }

        private void Awake()
        {
            inventory ??= GetComponent<InventorySystem>();
            effects ??= GetComponent<PlayerEffectManager>();
            itemUseAudioSource ??= GetComponent<AudioSource>();
            if (nearVisibilityLight == null)
                nearVisibilityLight = transform.Find("NearVisibilityLight")?.GetComponent<Light>();
            if (nearVisibilityBounceLight == null)
                nearVisibilityBounceLight = transform.Find("NearVisibilityBounceLight")?.GetComponent<Light>();

            if (itemUseAudioSource == null)
            {
                itemUseAudioSource = gameObject.AddComponent<AudioSource>();
                itemUseAudioSource.playOnAwake = false;
                itemUseAudioSource.spatialBlend = 0f;
            }

            _sourceBaseVolume = itemUseAudioSource.volume;
            _sourceBasePitch = itemUseAudioSource.pitch;
            ApplyNearVisibilityProfile(IsFlashlightOn());
        }

        private void OnEnable()
        {
            if (inventory != null) inventory.OnActiveSlotChanged += HandleActiveSlotChanged;
            ApplyNearVisibilityProfile(IsFlashlightOn());
        }

        private void OnDisable()
        {
            if (inventory != null) inventory.OnActiveSlotChanged -= HandleActiveSlotChanged;
            SetCinematicFlashlightSuppressed(false);
            StopUseAudioImmediately();
            ApplyNearVisibilityProfile(false);
        }

        private void HandleActiveSlotChanged(int _) => RefreshCinematicFlashlight();

        private FlashlightHeldVisual CurrentFlashlight()
        {
            return inventory != null && inventory.ActiveHeldVisual != null
                ? inventory.ActiveHeldVisual.GetComponentInChildren<FlashlightHeldVisual>(true)
                : null;
        }

        private bool IsFlashlightOn() => CurrentFlashlight()?.IsOn == true;

        internal void SetCinematicFlashlightSuppressed(bool suppressed)
        {
            _flashlightSuppressed = suppressed;
            RefreshCinematicFlashlight();
        }

        private void RefreshCinematicFlashlight()
        {
            var current = CurrentFlashlight();
            var suppress = _flashlightSuppressed ? current : null;
            if (_suppressedFlashlight != suppress)
            {
                if (_suppressedFlashlight != null) _suppressedFlashlight.SetBeamSuppressed(false);
                _suppressedFlashlight = suppress;
                if (suppress != null) suppress.SetBeamSuppressed(true);
            }
            ApplyNearVisibilityProfile(current?.IsOn == true);
        }

        private void ApplyNearVisibilityProfile(bool flashlightOn)
        {
            if (nearVisibilityLight == null) return;
            flashlightOn &= !_flashlightSuppressed;
            nearVisibilityLight.range = flashlightOn ? flashlightOnVisibilityRange : flashlightOffVisibilityRange;
            nearVisibilityLight.intensity = flashlightOn ? flashlightOnVisibilityIntensity : flashlightOffVisibilityIntensity;
            nearVisibilityLight.spotAngle = flashlightOn ? flashlightOnVisibilitySpotAngle : flashlightOffVisibilitySpotAngle;
            nearVisibilityLight.innerSpotAngle = flashlightOn ? flashlightOnVisibilityInnerSpotAngle : flashlightOffVisibilityInnerSpotAngle;
            if (nearVisibilityBounceLight != null)
            {
                nearVisibilityBounceLight.range = flashlightOn ? flashlightOnBounceRange : flashlightOffBounceRange;
                nearVisibilityBounceLight.intensity = flashlightOn ? flashlightOnBounceIntensity : flashlightOffBounceIntensity;
            }
        }

        public void Interact(GameObject interactor)
        {
            ItemDataSO item = ActiveItem;
            if (!CanInteract || item == null)
            {
                return;
            }

            if (!TryUse(item))
            {
                EndUseAudio();
                FeedbackRequested?.Invoke(item.UseSettings.GetUnavailableMessage(item.ItemName));
                return;
            }

            CompleteUseAudio(item.UseSettings);

            if (item.UseSettings.ConsumesOnSuccess)
            {
                inventory.TryConsumeActiveItem(item);
            }
        }

        public void TryUsePrimaryAction()
        {
            ItemDataSO item = ActiveItem;
            if (item == null || inventory == null || inventory.ActiveHeldVisual == null ||
                item.UseSettings.Kind != ItemUseKind.FlashlightToggle)
            {
                return;
            }

            if (TryToggleFlashlight())
            {
                PlayUseSfx(item.UseSettings);
            }
        }

        public bool BeginUseAudio()
        {
            ItemDataSO item = ActiveItem;
            if (!CanInteract || item == null || !CanUseNow(item))
            {
                return false;
            }

            ItemUseSettings settings = item.UseSettings;
            if (itemUseAudioSource == null || settings.UseSfx == null)
            {
                return false;
            }

            StopUseAudioImmediately();
            itemUseAudioSource.clip = settings.UseSfx;
            itemUseAudioSource.loop = settings.LoopSfxWhileUsing;
            itemUseAudioSource.volume = _sourceBaseVolume * settings.SfxVolume;
            itemUseAudioSource.pitch = _sourceBasePitch * InteractionSpeedMultiplier;
            itemUseAudioSource.Play();
            _isUseSfxPlaying = true;
            return true;
        }

        public void EndUseAudio()
        {
            if (!_isUseSfxPlaying || itemUseAudioSource == null)
            {
                return;
            }

            float fadeOutSeconds = ActiveItem != null ? ActiveItem.UseSettings.SfxFadeOutSeconds : 0f;
            if (fadeOutSeconds <= 0f)
            {
                StopUseAudioImmediately();
                return;
            }

            if (_useSfxFadeRoutine != null)
            {
                StopCoroutine(_useSfxFadeRoutine);
            }

            _useSfxFadeRoutine = StartCoroutine(FadeOutUseAudio(fadeOutSeconds));
        }

        private void CompleteUseAudio(ItemUseSettings settings)
        {
            if (_isUseSfxPlaying)
            {
                EndUseAudio();
                return;
            }

            PlayUseSfx(settings);
        }

        private void PlayUseSfx(ItemUseSettings settings)
        {
            if (itemUseAudioSource != null && settings.UseSfx != null)
            {
                itemUseAudioSource.PlayOneShot(settings.UseSfx, settings.SfxVolume);
            }
        }

        private bool TryUse(ItemDataSO item)
        {
            ItemUseSettings settings = item.UseSettings;
            switch (settings.Kind)
            {
                case ItemUseKind.FlashlightToggle:
                    return TryToggleFlashlight();
                case ItemUseKind.ColaSpeed:
                    if (effects == null) return false;
                    effects.ApplyCola(settings.ColaSpeedMultiplier, settings.ColaInteractionMultiplier, settings.ColaDurationSeconds);
                    return true;
                case ItemUseKind.PythonSleepy:
                    return TryUsePython(settings);
                case ItemUseKind.TeddyStressRelief:
                    return TryUseTeddy(settings);
                default:
                    return false;
            }
        }

        private bool CanUseNow(ItemDataSO item)
        {
            ItemUseSettings settings = item.UseSettings;
            return settings.Kind switch
            {
                ItemUseKind.ColaSpeed => effects != null,
                ItemUseKind.PythonSleepy => effects != null && stressSystem != null && stressSystem.IsReady &&
                    stressSystem.CurrentStress > settings.SafeStressTarget,
                ItemUseKind.TeddyStressRelief => stressSystem != null && stressSystem.IsReady &&
                    stressSystem.CurrentStress > 0 && settings.StressDefinition != null,
                _ => false
            };
        }

        private bool TryToggleFlashlight()
        {
            FlashlightHeldVisual visual = inventory.ActiveHeldVisual.GetComponentInChildren<FlashlightHeldVisual>(true);
            if (visual == null)
            {
                return false;
            }

            visual.Toggle();
            ApplyNearVisibilityProfile(visual.IsOn);
            return true;
        }

        private bool TryUsePython(ItemUseSettings settings)
        {
            if (effects == null || stressSystem == null || !stressSystem.IsReady ||
                stressSystem.CurrentStress <= settings.SafeStressTarget)
            {
                return false;
            }

            if (!stressSystem.SetStress(settings.SafeStressTarget, this))
            {
                return false;
            }

            effects.StartSleepy(settings.SleepyDurationSeconds, settings.SleepyBlurCycleSeconds);
            return true;
        }

        private bool TryUseTeddy(ItemUseSettings settings)
        {
            if (stressSystem == null || !stressSystem.IsReady ||
                stressSystem.CurrentStress <= 0 || settings.StressDefinition == null)
            {
                return false;
            }

            return stressSystem.ApplyEvent(settings.StressDefinition, this).IsApplied;
        }

        private IEnumerator FadeOutUseAudio(float fadeOutSeconds)
        {
            float startVolume = itemUseAudioSource.volume;
            for (float elapsed = 0f; elapsed < fadeOutSeconds; elapsed += Time.deltaTime)
            {
                itemUseAudioSource.volume = Mathf.Lerp(startVolume, 0f, elapsed / fadeOutSeconds);
                yield return null;
            }

            _useSfxFadeRoutine = null;
            StopUseAudioImmediately();
        }

        private void StopUseAudioImmediately()
        {
            if (_useSfxFadeRoutine != null)
            {
                StopCoroutine(_useSfxFadeRoutine);
                _useSfxFadeRoutine = null;
            }

            if (itemUseAudioSource != null)
            {
                itemUseAudioSource.Stop();
                itemUseAudioSource.clip = null;
                itemUseAudioSource.loop = false;
                itemUseAudioSource.volume = _sourceBaseVolume;
                itemUseAudioSource.pitch = _sourceBasePitch;
            }

            _isUseSfxPlaying = false;
        }

    }
}
