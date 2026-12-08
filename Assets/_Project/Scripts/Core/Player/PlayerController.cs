using UnityEngine;
using NightShiftJanitor.Core.Interfaces;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Master orchestrator for Player components (Inputs, Movement, Look).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    [RequireComponent(typeof(PlayerInputs))]
    [RequireComponent(typeof(PlayerMovement))]
    [RequireComponent(typeof(PlayerLook))]
    [RequireComponent(typeof(PlayerInteraction))]
    public class PlayerController : MonoBehaviour
    {
        private PlayerInputs _inputs;
        private PlayerMovement _movement;
        private PlayerLook _look;
        private PlayerInteraction _interaction;
        private Object _scriptedControlOwner;
        private bool _blockScriptedInteraction;
        private IInteractable _scriptedInteraction;
        private bool _waitForInteractRelease;
        private bool _allowScriptedMovement;
        private bool _allowScriptedLook;

        public bool HasScriptedControls => _scriptedControlOwner != null;
        public bool IsScriptedMovementLocked => HasScriptedControls && !_allowScriptedMovement;
        public bool IsScriptedLookLocked => HasScriptedControls && !_allowScriptedLook;

        public void LockScriptedControls(Object owner, bool blockInteraction = false, IInteractable scriptedInteraction = null)
        {
            _scriptedControlOwner = owner;
            _allowScriptedMovement = false;
            _allowScriptedLook = false;
            _blockScriptedInteraction = blockInteraction;
            if (blockInteraction) _interaction?.CancelCurrentInteraction();
            _scriptedInteraction = scriptedInteraction;
            _waitForInteractRelease = scriptedInteraction != null && _inputs != null && _inputs.IsInteractHeld;
            if (_inputs != null) _inputs.InventoryInputBlocked = blockInteraction || scriptedInteraction != null;
            _movement?.RestoreVelocity(Vector3.zero);
            // Scenes are staged for a standing player (unless he is still under a desk).
            _movement?.TryStand();
        }

        public void UnlockScriptedControls(Object owner)
        {
            if (_scriptedControlOwner != owner) return;
            _scriptedControlOwner = null;
            _scriptedInteraction = null;
            if (_inputs != null) _inputs.InventoryInputBlocked = false;
        }

        public void SetScriptedControlPermissions(Object owner, bool allowMovement = false, bool allowLook = false,
            IInteractable scriptedInteraction = null)
        {
            if (owner == null || _scriptedControlOwner != owner) return;
            _allowScriptedMovement = allowMovement;
            _allowScriptedLook = allowLook;
            if (scriptedInteraction != null)
            {
                _scriptedInteraction = scriptedInteraction;
                _waitForInteractRelease = _inputs != null && _inputs.IsInteractHeld;
                if (_inputs != null) _inputs.InventoryInputBlocked = true;
            }
        }

        private void Awake()
        {
            _inputs = GetComponent<PlayerInputs>();
            _movement = GetComponent<PlayerMovement>();
            _look = GetComponent<PlayerLook>();
            _interaction = GetComponent<PlayerInteraction>();
        }

        private void Update()
        {
            if (_inputs == null || _movement == null || _look == null || _interaction == null) return;

            // 1. Process First-Person Camera & Body Rotation
            bool controlsLocked = _scriptedControlOwner != null;
            if (!IsScriptedLookLocked)
                _look.ProcessLook(_inputs.LookInput);
            if (!IsScriptedMovementLocked)
            {
                if (_inputs.CrouchPressed) _movement.ToggleCrouch();
                _movement.ProcessMovement(_inputs.MoveInput, _inputs.SprintHeld, _inputs.JumpPressed);
            }

            // Process Interaction
            if (controlsLocked && _scriptedInteraction != null)
            {
                if (!_inputs.IsInteractHeld) _waitForInteractRelease = false;
                _interaction.ProcessInteraction(_inputs.IsInteractHeld && !_waitForInteractRelease, false, _scriptedInteraction);
            }
            else if (!controlsLocked || !_blockScriptedInteraction)
                _interaction.ProcessInteraction(_inputs.IsInteractHeld, !controlsLocked && _inputs.AttackPressed);

            // 3. Reset trigger inputs after consumption
            _inputs.ConsumeJump();
            _inputs.ConsumeCrouch();
            _inputs.ConsumeAttack();


        }
    }
}

