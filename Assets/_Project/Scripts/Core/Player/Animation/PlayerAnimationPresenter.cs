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

        [Header("Fallback Action Durations")]
        [SerializeField, Min(0.1f)] private float equipBroomDuration = 0.6f;
        [SerializeField, Min(0.1f)] private float pickUpDuration = 1.47f;
        [SerializeField, Min(0.1f)] private float pushDoorDuration = 1.07f;

        [Header("Floor Pickup Detection")]
        [SerializeField, Min(0.05f)] private float maxFloorPickupHeight = 0.45f;

        [Header("Right Arm Sway (When Holding Item)")]
        [SerializeField, Range(0f, 2f)] private float armSwayAmount = 1f;
        [SerializeField, Min(0.01f)] private float armAimFollowTime = 0.11f;

        private CharacterController _characterController;
        private PlayerLook _playerLook;
        private Transform _rightUpperArm;
        private Quaternion _followViewRotation;
        private bool _hasFollowViewRotation;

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

        private float _pickUpClipLength;
        private float _pushDoor1HandClipLength;
        private float _pushDoor2HandClipLength;

        private void Awake()
        {
            animator ??= GetComponentInChildren<Animator>(true);
            movement ??= GetComponent<PlayerMovement>();
            interaction ??= GetComponent<PlayerInteraction>();
            inventory ??= GetComponent<InventorySystem>();
            _characterController = GetComponent<CharacterController>();
            _playerLook = GetComponent<PlayerLook>();
            if (animator != null && animator.isHuman)
                _rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);

            ResolveClipLengths();

            _stateMachine = new PlayerAnimStateMachine();
            _emptyHandState = new EmptyHandAnimState(this);
            _holdToolState = new HoldToolAnimState(this);
            _sweepState = new CleaningAnimState(this, SweepHash);
            _mopState = new CleaningAnimState(this, MopHash);
            _equipBroomState = new TimedActionAnimState(this, EquipBroomHash, equipBroomDuration);
            _pickUpState = new TimedActionAnimState(this, PickUpHash, _pickUpClipLength);
            _pushDoor1HandLState = new TimedActionAnimState(this, PushDoor1HandLHash, _pushDoor1HandClipLength);
            _pushDoor2HandState = new TimedActionAnimState(this, PushDoor2HandHash, _pushDoor2HandClipLength);

            _stateMachine.Initialize(HasEquippedItem() ? _holdToolState : _emptyHandState);
        }

        private void OnEnable()
        {
            if (inventory != null)
                inventory.OnActiveSlotChanged += HandleActiveSlotChanged;

            if (interaction != null)
            {
                interaction.HoldDurationOverride = GetHoldDurationOverride;
                interaction.CleaningStarted += HandleCleaningStarted;
                interaction.CleaningStopped += HandleCleaningStopped;
                interaction.HoldInteractionStarted += HandleHoldInteractionStarted;
                interaction.HoldInteractionCancelled += HandleHoldInteractionCancelled;
            }
        }

        private void OnDisable()
        {
            if (inventory != null)
                inventory.OnActiveSlotChanged -= HandleActiveSlotChanged;

            if (interaction != null)
            {
                if (interaction.HoldDurationOverride == GetHoldDurationOverride)
                    interaction.HoldDurationOverride = null;
                interaction.CleaningStarted -= HandleCleaningStarted;
                interaction.CleaningStopped -= HandleCleaningStopped;
                interaction.HoldInteractionStarted -= HandleHoldInteractionStarted;
                interaction.HoldInteractionCancelled -= HandleHoldInteractionCancelled;
            }
        }

        private void Update()
        {
            UpdateLocomotion();
            _stateMachine.Tick();
        }

        private void LateUpdate()
        {
            ApplyRightArmSway();
        }

        private void ApplyRightArmSway()
        {
            if (_rightUpperArm == null || armSwayAmount <= 0f) return;

            Transform view = _playerLook != null ? _playerLook.PlayerCamera : null;
            if (view == null) return;

            if (!HasEquippedItem())
            {
                _hasFollowViewRotation = false;
                return;
            }

            if (!_hasFollowViewRotation)
            {
                _followViewRotation = view.rotation;
                _hasFollowViewRotation = true;
            }

            _followViewRotation = Quaternion.Slerp(
                _followViewRotation,
                view.rotation,
                1f - Mathf.Exp(-Time.deltaTime / armAimFollowTime));

            Vector3 lag = (Quaternion.Inverse(view.rotation) * _followViewRotation).eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, lag.x), -5f, 5f) * armSwayAmount;
            float yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, lag.y), -6f, 6f) * armSwayAmount;

            Quaternion sway = Quaternion.AngleAxis(yaw, view.up) * Quaternion.AngleAxis(pitch, view.right);
            _rightUpperArm.rotation = sway * _rightUpperArm.rotation;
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

        public void ResetTrigger(int paramHash)
        {
            if (animator != null) animator.ResetTrigger(paramHash);
        }

        public void CrossFadeDefaultLayers()
        {
            if (animator == null) return;
            animator.CrossFade("Locomotion", 0.1f, 0);
            if (animator.layerCount > 1)
            {
                string upperTarget = HasEquippedItem() ? "HoldTool" : "Empty";
                animator.CrossFade(upperTarget, 0.1f, 1);
            }
        }

        public void ReturnToDefaultHandState()
        {
            _stateMachine.ChangeState(HasEquippedItem() ? _holdToolState : _emptyHandState);
        }

        private void ResolveClipLengths()
        {
            _pickUpClipLength = pickUpDuration;
            _pushDoor1HandClipLength = pushDoorDuration;
            _pushDoor2HandClipLength = pushDoorDuration;

            if (animator == null || animator.runtimeAnimatorController == null) return;

            foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
            {
                if (clip == null) continue;
                if (clip.name.IndexOf("PickUp", StringComparison.OrdinalIgnoreCase) >= 0)
                    _pickUpClipLength = clip.length;
                else if (clip.name.IndexOf("PushDoor_1HandL", StringComparison.OrdinalIgnoreCase) >= 0)
                    _pushDoor1HandClipLength = clip.length;
                else if (clip.name.IndexOf("PushDoor_2Hand", StringComparison.OrdinalIgnoreCase) >= 0)
                    _pushDoor2HandClipLength = clip.length;
                else if (clip.name.IndexOf("EquipBroom", StringComparison.OrdinalIgnoreCase) >= 0)
                    equipBroomDuration = clip.length;
            }
        }

        private float? GetHoldDurationOverride(IInteractable interactable)
        {
            if (interactable is WorldItemPickup pickup && ShouldUseFloorPickupAnim(pickup))
                return _pickUpClipLength;

            if (interactable is DoorHandleInteractable && interactable.HoldDuration > 0f)
                return HasEquippedItem() ? _pushDoor1HandClipLength : _pushDoor2HandClipLength;

            return null;
        }

        private bool ShouldUseFloorPickupAnim(WorldItemPickup pickup)
        {
            if (pickup == null) return false;
            if (pickup.GetComponentInParent<CartToolSlot>() != null ||
                pickup.GetComponentInParent<PushableCart>() != null)
            {
                return false;
            }

            float feetY = _characterController != null
                ? transform.position.y + _characterController.center.y - _characterController.height * 0.5f
                : transform.position.y - 1f;

            return pickup.transform.position.y <= feetY + maxFloorPickupHeight;
        }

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
                _equipBroomState.SetDuration(equipBroomDuration);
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

        private void HandleHoldInteractionStarted(IInteractable interactable, float duration)
        {
            if (interactable is WorldItemPickup pickup && ShouldUseFloorPickupAnim(pickup))
            {
                _pickUpState.SetDuration(duration);
                _stateMachine.ChangeState(_pickUpState);
            }
            else if (interactable is DoorHandleInteractable)
            {
                TimedActionAnimState doorState = HasEquippedItem() ? _pushDoor1HandLState : _pushDoor2HandState;
                doorState.SetDuration(duration);
                _stateMachine.ChangeState(doorState);
            }
        }

        private void HandleHoldInteractionCancelled()
        {
            if (ReferenceEquals(_stateMachine.CurrentState, _pickUpState) ||
                ReferenceEquals(_stateMachine.CurrentState, _pushDoor1HandLState) ||
                ReferenceEquals(_stateMachine.CurrentState, _pushDoor2HandState))
            {
                ReturnToDefaultHandState();
            }
        }
    }
}
