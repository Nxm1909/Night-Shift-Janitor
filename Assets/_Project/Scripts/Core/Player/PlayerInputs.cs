using UnityEngine;
using UnityEngine.InputSystem;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Handles listening to user inputs via Unity's New Input System (InputSystem_Actions).
    /// </summary>
    public class PlayerInputs : MonoBehaviour
    {
        private InputSystem_Actions _inputActions;

        public Vector2 MoveInput { get; private set; }
        public Vector2 LookInput { get; private set; }
        public bool JumpPressed { get; private set; }
        public bool SprintHeld { get; private set; }
        public bool IsInteractHeld { get; private set; }

        private void Awake()
        {
            _inputActions = new InputSystem_Actions();
        }

        private void OnEnable()
        {
            if (_inputActions == null)
            {
                _inputActions = new InputSystem_Actions();
            }

            _inputActions.Player.Enable();

            _inputActions.Player.Move.performed += OnMovePerformed;
            _inputActions.Player.Move.canceled += OnMoveCanceled;

            _inputActions.Player.Look.performed += OnLookPerformed;
            _inputActions.Player.Look.canceled += OnLookCanceled;

            _inputActions.Player.Jump.performed += OnJumpPerformed;

            _inputActions.Player.Interact.started += OnInteractStarted;
            _inputActions.Player.Interact.canceled += OnInteractCanceled;

            _inputActions.Player.Sprint.performed += OnSprintStarted;
            _inputActions.Player.Sprint.canceled += OnSprintCanceled;
        }

        private void OnDisable()
        {
            if (_inputActions != null)
            {
                _inputActions.Player.Move.performed -= OnMovePerformed;
                _inputActions.Player.Move.canceled -= OnMoveCanceled;

                _inputActions.Player.Look.performed -= OnLookPerformed;
                _inputActions.Player.Look.canceled -= OnLookCanceled;

                _inputActions.Player.Jump.performed -= OnJumpPerformed;

                _inputActions.Player.Interact.started -= OnInteractStarted;
                _inputActions.Player.Interact.canceled -= OnInteractCanceled;

                _inputActions.Player.Sprint.performed -= OnSprintStarted;
                _inputActions.Player.Sprint.canceled -= OnSprintCanceled;

                _inputActions.Player.Disable();
            }
        }

        private void OnDestroy()
        {
            _inputActions?.Dispose();
        }

        private void OnMovePerformed(InputAction.CallbackContext ctx) => MoveInput = ctx.ReadValue<Vector2>();
        private void OnMoveCanceled(InputAction.CallbackContext ctx) => MoveInput = Vector2.zero;

        private void OnLookPerformed(InputAction.CallbackContext ctx) => LookInput = ctx.ReadValue<Vector2>();
        private void OnLookCanceled(InputAction.CallbackContext ctx) => LookInput = Vector2.zero;

        private void OnJumpPerformed(InputAction.CallbackContext ctx) => JumpPressed = true;
        private void OnInteractStarted(InputAction.CallbackContext ctx) => IsInteractHeld = true;
        private void OnInteractCanceled(InputAction.CallbackContext ctx) => IsInteractHeld = false;

        private void OnSprintStarted(InputAction.CallbackContext ctx) => SprintHeld = true;
        private void OnSprintCanceled(InputAction.CallbackContext ctx) => SprintHeld = false;

        /// <summary>
        /// Call this after consumption of jump input in Update or FixedUpdate.
        /// </summary>
        public void ConsumeJump()
        {
            JumpPressed = false;
        }
    }
}

