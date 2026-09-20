using System;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    [DisallowMultipleComponent]
    public sealed class PlayerItemUseController : MonoBehaviour, IInteractable
    {
        [SerializeField] private InventorySystem inventory;
        [SerializeField] private PlayerEffectManager effects;
        [SerializeField] private StressSystem stressSystem;

        public event Action<string> FeedbackRequested;

        public bool CanInteract
        {
            get
            {
                ItemDataSO item = ActiveItem;
                return item != null && item.CanUse && inventory != null && inventory.ActiveHeldVisual != null;
            }
        }

        public ItemDataSO ActiveItem => inventory != null ? inventory.ActiveItemData : null;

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

        private void Awake()
        {
            inventory ??= GetComponent<InventorySystem>();
            effects ??= GetComponent<PlayerEffectManager>();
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
                FeedbackRequested?.Invoke(item.UseSettings.GetUnavailableMessage(item.ItemName));
                return;
            }

            if (item.UseSettings.ConsumesOnSuccess)
            {
                inventory.TryConsumeActiveItem(item);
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
                    effects.ApplyCola(settings.ColaSpeedMultiplier, settings.ColaDurationSeconds);
                    return true;
                case ItemUseKind.PythonSleepy:
                    return TryUsePython(settings);
                case ItemUseKind.TeddyStressRelief:
                    return TryUseTeddy(settings);
                default:
                    return false;
            }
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
    }
}
