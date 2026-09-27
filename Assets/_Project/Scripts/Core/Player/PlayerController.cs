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
            _look.ProcessLook(_inputs.LookInput);

            // 2. Process Character Movement, Sprinting & Jump Physics
            _movement.ProcessMovement(_inputs.MoveInput, _inputs.SprintHeld, _inputs.JumpPressed);

            // Process Interaction
            _interaction.ProcessInteraction(_inputs.IsInteractHeld, _inputs.AttackPressed);

            // 3. Reset trigger inputs after consumption
            _inputs.ConsumeJump();
            _inputs.ConsumeAttack();


        }
    }
}

