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
        // The old near-player fill lights (a pool of light under the player's feet) are gone; a scene that still has
        // them gets them removed at start.
        private static readonly string[] RemovedFootLights = { "NearVisibilityLight", "NearVisibilityBounceLight" };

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
            foreach (string footLight in RemovedFootLights)
            {
                Transform leftover = transform.Find(footLight);
                if (leftover != null && leftover.GetComponent<Light>() != null) Destroy(leftover.gameObject);
            }

            if (itemUseAudioSource == null)
            {
                itemUseAudioSource = gameObject.AddComponent<AudioSource>();
                itemUseAudioSource.playOnAwake = false;
                itemUseAudioSource.spatialBlend = 0f;
            }

            _sourceBaseVolume = itemUseAudioSource.volume;
            _sourceBasePitch = itemUseAudioSource.pitch;
        }

        private void OnEnable()
        {
            if (inventory != null) inventory.OnActiveSlotChanged += HandleActiveSlotChanged;
        }

        private void OnDisable()
        {
            if (inventory != null) inventory.OnActiveSlotChanged -= HandleActiveSlotChanged;
            SetCinematicFlashlightSuppressed(false);
            StopUseAudioImmediately();
        }

        private void HandleActiveSlotChanged(int _) => RefreshCinematicFlashlight();

        private FlashlightHeldVisual CurrentFlashlight()
        {
            return inventory != null && inventory.ActiveHeldVisual != null
                ? inventory.ActiveHeldVisual.GetComponentInChildren<FlashlightHeldVisual>(true)
                : null;
        }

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
