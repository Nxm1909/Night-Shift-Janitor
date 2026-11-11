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
        private IInteractable _forwardInteraction;

        public void LockScriptedControls(Object owner, bool blockInteraction = false, IInteractable forwardInteraction = null)
        {
            _scriptedControlOwner = owner;
            _blockScriptedInteraction = blockInteraction;
            _forwardInteraction = forwardInteraction;
            if (_inputs != null) _inputs.InventoryInputBlocked = blockInteraction || forwardInteraction != null;
            _movement?.RestoreVelocity(Vector3.zero);
        }

        public void UnlockScriptedControls(Object owner)
        {
            if (_scriptedControlOwner != owner) return;
            _scriptedControlOwner = null;
            _forwardInteraction = null;
            if (_inputs != null) _inputs.InventoryInputBlocked = false;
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
            if (!controlsLocked)
            {
                _look.ProcessLook(_inputs.LookInput);
                _movement.ProcessMovement(_inputs.MoveInput, _inputs.SprintHeld, _inputs.JumpPressed);
            }

            // Process Interaction
            if (controlsLocked && _forwardInteraction != null)
                _interaction.ProcessInteraction(_inputs.ForwardKeyPressed, false, _forwardInteraction);
            else if (!controlsLocked || !_blockScriptedInteraction)
                _interaction.ProcessInteraction(_inputs.IsInteractHeld, !controlsLocked && _inputs.AttackPressed);

            // 3. Reset trigger inputs after consumption
            _inputs.ConsumeJump();
            _inputs.ConsumeAttack();


        }
    }
}

