using System;
using NightShiftJanitor.Core.Interfaces;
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

        [Header("Floor Pickup Detection")]
        [SerializeField, Min(0.05f)] private float maxFloorPickupHeight = 0.45f;

        [Header("Right Arm Sway (When Holding Item)")]
        [SerializeField, Range(0f, 2f)] private float armSwayAmount = 1f;
        [SerializeField, Min(0.01f)] private float armAimFollowTime = 0.11f;

        [Header("Cleaning Tool Hand Alignment")]
        [SerializeField] private bool alignCleaningToolBetweenHands = true;
        [SerializeField] private Vector3 sweepToolEulerOffset = new Vector3(0f, 90f, 0f);
        [SerializeField] private Vector3 mopToolEulerOffset = Vector3.zero;

        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int IsHoldingToolHash = Animator.StringToHash("IsHoldingTool");
        private static readonly int SweepHash = Animator.StringToHash("Sweep");
        private static readonly int MopHash = Animator.StringToHash("Mop");
        private static readonly int EquipBroomHash = Animator.StringToHash("EquipBroom");
        private static readonly int CrouchHash = Animator.StringToHash("Crouch");
        private static readonly int PushCartStateHash = Animator.StringToHash("PushCart");

        private CharacterController _characterController;
        private PlayerLook _playerLook;
        private Transform _rightUpperArm;
        private Transform _leftHandSocket;
        private Transform _rightHandSocket;
        private Quaternion _followViewRotation;
        private bool _hasFollowViewRotation;
        private bool _wasAligningCleaningTool;

        private PlayerAnimStateMachine _stateMachine;
        private EmptyHandAnimState _emptyHandState;
        private HoldToolAnimState _holdToolState;
        private CleaningAnimState _sweepState;
        private CleaningAnimState _mopState;
        private TimedActionAnimState _equipBroomState;
        private PushCartAnimState _pushCartState;
        private bool _hasCrouchParameter;
        private bool IsPushingCart => ReferenceEquals(_stateMachine?.CurrentState, _pushCartState);
        public bool IsBodyActionActive => _stateMachine != null &&
            (ReferenceEquals(_stateMachine.CurrentState, _sweepState) ||
             ReferenceEquals(_stateMachine.CurrentState, _mopState) ||
             animator != null && (animator.GetCurrentAnimatorStateInfo(0).IsName("PickUp") ||
                animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsName("PickUp")));

        private void Awake()
        {
            animator ??= GetComponentInChildren<Animator>(true);
            movement ??= GetComponent<PlayerMovement>();
            interaction ??= GetComponent<PlayerInteraction>();
            inventory ??= GetComponent<InventorySystem>();
            _characterController = GetComponent<CharacterController>();
            _playerLook = GetComponent<PlayerLook>();

            if (animator != null && animator.isHuman)
            {
                _rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                _leftHandSocket = FindChildByName(animator.transform, "Socket_Hand_L")
                                  ?? animator.GetBoneTransform(HumanBodyBones.LeftHand);
                _rightHandSocket = FindChildByName(animator.transform, "Socket_Hand_R")
                                   ?? animator.GetBoneTransform(HumanBodyBones.RightHand);
            }

            ResolveClipLengths();

            _stateMachine = new PlayerAnimStateMachine();
            _emptyHandState = new EmptyHandAnimState(this);
            _holdToolState = new HoldToolAnimState(this);
            _sweepState = new CleaningAnimState(this, SweepHash, "Sweep");
            _mopState = new CleaningAnimState(this, MopHash, "Mop");
            _equipBroomState = new TimedActionAnimState(this, EquipBroomHash, equipBroomDuration);
            _pushCartState = new PushCartAnimState(this);
            if (animator != null)
            {
                foreach (AnimatorControllerParameter parameter in animator.parameters)
                    if (parameter.nameHash == CrouchHash) _hasCrouchParameter = true;
                if (!animator.TryGetComponent(out CartPushHandIK handIK)) handIK = animator.gameObject.AddComponent<CartPushHandIK>();
                handIK.Init(transform);
            }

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
            }
            PushableCart.PushingStateChanged += HandlePushingStateChanged;
            if (PushableCart.Active != null && PushableCart.Active.IsPushedBy(transform)) HandlePushingStateChanged(true);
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
            }
            PushableCart.PushingStateChanged -= HandlePushingStateChanged;
        }

        private void HandlePushingStateChanged(bool pushing)
        {
            if (_stateMachine == null) return;
            if (pushing && PushableCart.Active != null && PushableCart.Active.IsPushedBy(transform))
                _stateMachine.ChangeState(_pushCartState);
            else if (IsPushingCart)
                ReturnToDefaultHandState();
        }

        /// <summary>Both hands on the cart handle (UpperBody PushCart pose, hands placed by <see cref="CartPushHandIK"/>).</summary>
        public void CrossFadeToPushCart(bool on)
        {
            if (animator == null || animator.layerCount < 2) return;
            if (on && animator.HasState(1, PushCartStateHash)) animator.CrossFade(PushCartStateHash, .2f, 1);
            else if (!on) CrossFadeUpperBody(HasEquippedItem() ? "HoldTool" : "Empty", .2f);
        }

        private void Update()
        {
            UpdateLocomotion();
            _stateMachine.Tick();
        }

        private void LateUpdate()
        {
            ApplyRightArmSway();
            AlignCleaningToolInHands();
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
            // Soft limits (and a bounded lag) instead of hard clamps: a clamped sway sticks at the limit while turning
            // and snaps loose afterwards, which shook the held flashlight and its beam.
            _followViewRotation = Quaternion.RotateTowards(view.rotation, _followViewRotation, 15f);

            Vector3 lag = (Quaternion.Inverse(view.rotation) * _followViewRotation).eulerAngles;
            float pitch = SwayMath.SoftLimit(Mathf.DeltaAngle(0f, lag.x), 5f) * armSwayAmount;
            float yaw = SwayMath.SoftLimit(Mathf.DeltaAngle(0f, lag.y), 6f) * armSwayAmount;

            Quaternion sway = Quaternion.AngleAxis(yaw, view.up) * Quaternion.AngleAxis(pitch, view.right);
            _rightUpperArm.rotation = sway * _rightUpperArm.rotation;
        }

        private void AlignCleaningToolInHands()
        {
            GameObject heldVisual = inventory != null ? inventory.ActiveHeldVisual : null;
            bool isSweeping = ReferenceEquals(_stateMachine.CurrentState, _sweepState);
            bool isMopping = ReferenceEquals(_stateMachine.CurrentState, _mopState);
            bool isCleaning = alignCleaningToolBetweenHands && (isSweeping || isMopping);

            if (!isCleaning || heldVisual == null || _leftHandSocket == null || _rightHandSocket == null)
            {
                if (_wasAligningCleaningTool && heldVisual != null)
                {
                    heldVisual.transform.localPosition = Vector3.zero;
                    heldVisual.transform.localRotation = Quaternion.identity;
                }
                _wasAligningCleaningTool = false;
                return;
            }

            Vector3 leftPos = _leftHandSocket.position;
            Vector3 rightPos = _rightHandSocket.position;
            Vector3 gripDir = leftPos.y >= rightPos.y ? (leftPos - rightPos) : (rightPos - leftPos);
            if (gripDir.sqrMagnitude < 0.0001f) return;

            Vector3 handleUp = gripDir.normalized;
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, handleUp);
            if (forward.sqrMagnitude < 0.0001f)
                forward = Vector3.ProjectOnPlane(transform.right, handleUp);

            Quaternion baseRot = Quaternion.LookRotation(forward.normalized, handleUp);
            Vector3 eulerOffset = isSweeping ? sweepToolEulerOffset : mopToolEulerOffset;

            heldVisual.transform.position = Vector3.Lerp(rightPos, leftPos, 0.5f);
            heldVisual.transform.rotation = baseRot * Quaternion.Euler(eulerOffset);
            _wasAligningCleaningTool = true;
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

        public void CrossFadeBaseToLocomotion()
        {
            if (animator != null) animator.CrossFade("Locomotion", 0.1f, 0);
        }

        public void CrossFadeUpperBody(string stateName, float duration = 0.1f)
        {
            if (animator != null && animator.layerCount > 1)
                animator.CrossFade(stateName, duration, 1);
        }

        public void CrossFadeDefaultLayers()
        {
            CrossFadeBaseToLocomotion();
            CrossFadeUpperBody(HasEquippedItem() ? "HoldTool" : "Empty", 0.1f);
        }

        public void ReturnToDefaultHandState()
        {
            _stateMachine.ChangeState(HasEquippedItem() ? _holdToolState : _emptyHandState);
        }

        private void ResolveClipLengths()
        {
            if (animator == null || animator.runtimeAnimatorController == null) return;

            foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
            {
                if (clip == null) continue;
                if (clip.name.IndexOf("EquipBroom", StringComparison.OrdinalIgnoreCase) >= 0)
                    equipBroomDuration = clip.length;
            }
        }

        private float? GetHoldDurationOverride(IInteractable interactable)
        {
            if (interactable is WorldItemPickup)
                return 0f;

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

        public void StopLocomotion()
        {
            if (animator) animator.SetFloat(SpeedHash, 0f);
        }

        private void UpdateLocomotion()
        {
            if (animator == null || movement == null) return;

            Vector3 velocity = movement.CurrentVelocity;
            float planarSpeed = new Vector2(velocity.x, velocity.z).magnitude;
            float normalizedSpeed = Mathf.Clamp01(planarSpeed / maxLocomotionSpeed);
            animator.SetFloat(SpeedHash, normalizedSpeed, speedDampTime, Time.deltaTime);
            if (_hasCrouchParameter) animator.SetBool(CrouchHash, movement.IsCrouching);
        }

        private bool HasEquippedItem() => inventory != null && inventory.ActiveItemData != null;

        private void HandleActiveSlotChanged(int _)
        {
            // Hands stay on the cart; the inventory puts the held item away while pushing.
            if (IsPushingCart) return;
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
                CrossFadeUpperBody("EquipBroom", 0.08f);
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

        private static readonly int PickUpStateHash = Animator.StringToHash("PickUp");

        /// <summary>
        /// Starts the floor pick-up clip when <paramref name="pickup"/> lies near the feet (PlayerPickupController
        /// times the grab and the hand-over on it). False for tables, carts, or when the controller has no PickUp state.
        /// </summary>
        internal bool TryPlayFloorPickup(WorldItemPickup pickup)
        {
            if (animator == null || !animator.isActiveAndEnabled || !ShouldUseFloorPickupAnim(pickup) ||
                !animator.HasState(0, PickUpStateHash)) return false;
            // Base layer directly, without a sticky trigger and without cancelling UpperBody EquipBroom.
            animator.CrossFade(PickUpStateHash, 0.08f, 0);
            return true;
        }

        /// <summary>Normalized time of the PickUp clip while it plays (also while blending in or out of it).</summary>
        internal bool TryGetPickUpProgress(out float progress)
        {
            progress = 0f;
            if (animator == null) return false;
            if (animator.IsInTransition(0))
            {
                AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
                if (next.shortNameHash == PickUpStateHash) { progress = next.normalizedTime; return true; }
            }
            AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
            if (current.shortNameHash != PickUpStateHash) return false;
            progress = current.normalizedTime;
            return true;
        }

        private static Transform FindChildByName(Transform root, string targetName)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == targetName) return child;
            }
            return null;
        }
    }
}
