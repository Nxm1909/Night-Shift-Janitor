using UnityEngine;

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

        public void LockScriptedControls(Object owner)
        {
            _scriptedControlOwner = owner;
            _movement?.RestoreVelocity(Vector3.zero);
        }

        public void UnlockScriptedControls(Object owner)
        {
            if (_scriptedControlOwner == owner) _scriptedControlOwner = null;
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
            _interaction.ProcessInteraction(_inputs.IsInteractHeld, !controlsLocked && _inputs.AttackPressed);

            // 3. Reset trigger inputs after consumption
            _inputs.ConsumeJump();
            _inputs.ConsumeAttack();


        }
    }
}

