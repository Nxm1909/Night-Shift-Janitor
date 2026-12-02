using System;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;

namespace NightShiftJanitor.Core.Animation
{
    /// <summary>
    /// View/Presenter bridging player gameplay systems and the Animator using the State Pattern
    /// (Base Layer locomotion + UpperBody Layer action state machine).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerAnimationPresenter : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Animator animator;
        [SerializeField] private PlayerMovement movement;
        [SerializeField] private PlayerInteraction interaction;
        [SerializeField] private InventorySystem inventory;

        [Header("Locomotion Settings")]
        [SerializeField, Min(0.1f)] private float maxLocomotionSpeed = 7f;
        [SerializeField, Min(0f)] private float speedDampTime = 0.1f;

        [Header("Action Durations")]
        [SerializeField, Min(0.1f)] private float equipBroomDuration = 0.6f;
        [SerializeField, Min(0.1f)] private float pickUpDuration = 0.65f;
        [SerializeField, Min(0.1f)] private float pushDoorDuration = 0.6f;

        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int IsHoldingToolHash = Animator.StringToHash("IsHoldingTool");
        private static readonly int SweepHash = Animator.StringToHash("Sweep");
        private static readonly int MopHash = Animator.StringToHash("Mop");
        private static readonly int EquipBroomHash = Animator.StringToHash("EquipBroom");
        private static readonly int PickUpHash = Animator.StringToHash("PickUp");
        private static readonly int PushDoor1HandLHash = Animator.StringToHash("PushDoor1HandL");
        private static readonly int PushDoor2HandHash = Animator.StringToHash("PushDoor2Hand");

        private PlayerAnimStateMachine _stateMachine;
        private EmptyHandAnimState _emptyHandState;
        private HoldToolAnimState _holdToolState;
        private CleaningAnimState _sweepState;
        private CleaningAnimState _mopState;
        private TimedActionAnimState _equipBroomState;
        private TimedActionAnimState _pickUpState;
        private TimedActionAnimState _pushDoor1HandLState;
        private TimedActionAnimState _pushDoor2HandState;

        private void Awake()
        {
            animator ??= GetComponentInChildren<Animator>(true);
            movement ??= GetComponent<PlayerMovement>();
            interaction ??= GetComponent<PlayerInteraction>();
            inventory ??= GetComponent<InventorySystem>();

            _stateMachine = new PlayerAnimStateMachine();
            _emptyHandState = new EmptyHandAnimState(this);
            _holdToolState = new HoldToolAnimState(this);
            _sweepState = new CleaningAnimState(this, SweepHash);
            _mopState = new CleaningAnimState(this, MopHash);
            _equipBroomState = new TimedActionAnimState(this, EquipBroomHash, equipBroomDuration);
            _pickUpState = new TimedActionAnimState(this, PickUpHash, pickUpDuration);
            _pushDoor1HandLState = new TimedActionAnimState(this, PushDoor1HandLHash, pushDoorDuration);
            _pushDoor2HandState = new TimedActionAnimState(this, PushDoor2HandHash, pushDoorDuration);

            _stateMachine.Initialize(HasEquippedItem() ? _holdToolState : _emptyHandState);
        }

        private void OnEnable()
        {
            if (inventory != null)
                inventory.OnActiveSlotChanged += HandleActiveSlotChanged;

            if (interaction != null)
            {
                interaction.CleaningStarted += HandleCleaningStarted;
                interaction.CleaningStopped += HandleCleaningStopped;
                interaction.InteractionCompleted += HandleInteractionCompleted;
            }
        }

        private void OnDisable()
        {
            if (inventory != null)
                inventory.OnActiveSlotChanged -= HandleActiveSlotChanged;

            if (interaction != null)
            {
                interaction.CleaningStarted -= HandleCleaningStarted;
                interaction.CleaningStopped -= HandleCleaningStopped;
                interaction.InteractionCompleted -= HandleInteractionCompleted;
            }
        }

        private void Update()
        {
            UpdateLocomotion();
            _stateMachine.Tick();
        }

        public void SetHoldingTool(bool holding)
        {
            if (animator != null) animator.SetBool(IsHoldingToolHash, holding);
        }

        public void SetBool(int paramHash, bool value)
        {
            if (animator != null) animator.SetBool(paramHash, value);
        }

        public void SetTrigger(int paramHash)
        {
            if (animator != null) animator.SetTrigger(paramHash);
        }

        public void ReturnToDefaultHandState()
        {
            _stateMachine.ChangeState(HasEquippedItem() ? _holdToolState : _emptyHandState);
        }

        public void PlayPickUp() => _stateMachine.ChangeState(_pickUpState);

        public void PlayPushDoor(bool twoHands = false) =>
            _stateMachine.ChangeState(twoHands ? _pushDoor2HandState : _pushDoor1HandLState);

        private void UpdateLocomotion()
        {
            if (animator == null || movement == null) return;

            Vector3 velocity = movement.CurrentVelocity;
            float planarSpeed = new Vector2(velocity.x, velocity.z).magnitude;
            float normalizedSpeed = Mathf.Clamp01(planarSpeed / maxLocomotionSpeed);
            animator.SetFloat(SpeedHash, normalizedSpeed, speedDampTime, Time.deltaTime);
        }

        private bool HasEquippedItem() => inventory != null && inventory.ActiveItemData != null;

        private void HandleActiveSlotChanged(int _)
        {
            ItemDataSO activeItem = inventory != null ? inventory.ActiveItemData : null;
            if (activeItem == null)
            {
                _stateMachine.ChangeState(_emptyHandState);
                return;
            }

            if (string.Equals(activeItem.ItemId, "broom", StringComparison.OrdinalIgnoreCase))
            {
                SetHoldingTool(true);
                _stateMachine.ChangeState(_equipBroomState);
                return;
            }

            _stateMachine.ChangeState(_holdToolState);
        }

        private void HandleCleaningStarted(HoldAudioKind kind)
        {
            switch (kind)
            {
                case HoldAudioKind.Sweep:
                    _stateMachine.ChangeState(_sweepState);
                    break;
                case HoldAudioKind.Mop:
                    _stateMachine.ChangeState(_mopState);
                    break;
            }
        }

        private void HandleCleaningStopped()
        {
            if (ReferenceEquals(_stateMachine.CurrentState, _sweepState) ||
                ReferenceEquals(_stateMachine.CurrentState, _mopState))
            {
                ReturnToDefaultHandState();
            }
        }

        private void HandleInteractionCompleted(IInteractable interactable)
        {
            if (interactable is WorldItemPickup)
            {
                PlayPickUp();
            }
            else if (interactable is DoorHandleInteractable)
            {
                PlayPushDoor(twoHands: false);
            }
        }
    }
}
