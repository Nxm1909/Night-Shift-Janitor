using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Handles listening to user inputs via Unity's New Input System (InputSystem_Actions).
    /// </summary>
    public class PlayerInputs : MonoBehaviour
    {
        public static PlayerInputs Instance { get; private set; }
        private InputSystem_Actions _inputActions;

        public Vector2 MoveInput { get; private set; }
        public Vector2 LookInput { get; private set; }
        public bool JumpPressed { get; private set; }
        public bool AttackPressed { get; private set; }
        public bool SprintHeld { get; private set; }
        public bool IsInteractHeld { get; private set; }

        public event Action<int> OnSlotSelected;
        public event Action OnDropItemPressed;

        private void Awake()
        {
            if( Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            _inputActions = new InputSystem_Actions();
        }
        public void SwitchUIActionMap()
        {
            _inputActions.Player.Disable();
            _inputActions.UI.Enable();

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            MoveInput = Vector2.zero;
            LookInput = Vector2.zero;
            SprintHeld = false;

        }

        public void SwitchPlayerActionMap()
        {
            _inputActions.UI.Disable();
            _inputActions.Player.Enable();

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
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
            _inputActions.Player.Attack.performed += OnAttackPerformed;

            _inputActions.Player.Interact.started += OnInteractStarted;
            _inputActions.Player.Interact.canceled += OnInteractCanceled;

            _inputActions.Player.Sprint.performed += OnSprintStarted;
            _inputActions.Player.Sprint.canceled += OnSprintCanceled;

            //--Hotbars
            _inputActions.Player.Hotbar1.performed += OnHotbar1Performed;
            _inputActions.Player.Hotbar2.performed += OnHotbar2Performed;
            _inputActions.Player.Hotbar3.performed += OnHotbar3Performed;
            _inputActions.Player.Hotbar4.performed += OnHotbar4Performed;
            _inputActions.Player.Hotbar5.performed += OnHotbar5Performed;

            //--Drop item
            _inputActions.Player.DropItem.performed += OnItemDropPerformed;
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
                _inputActions.Player.Attack.performed -= OnAttackPerformed;

                _inputActions.Player.Interact.started -= OnInteractStarted;
                _inputActions.Player.Interact.canceled -= OnInteractCanceled;

                _inputActions.Player.Sprint.performed -= OnSprintStarted;
                _inputActions.Player.Sprint.canceled -= OnSprintCanceled;

                _inputActions.Player.Hotbar1.performed -= OnHotbar1Performed;
                _inputActions.Player.Hotbar2.performed -= OnHotbar2Performed;
                _inputActions.Player.Hotbar3.performed -= OnHotbar3Performed;
                _inputActions.Player.Hotbar4.performed -= OnHotbar4Performed;
                _inputActions.Player.Hotbar5.performed -= OnHotbar5Performed;

                //--Drop item
                _inputActions.Player.DropItem.performed -= OnItemDropPerformed;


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
        private void OnAttackPerformed(InputAction.CallbackContext ctx) => AttackPressed = true;
        private void OnInteractStarted(InputAction.CallbackContext ctx) => IsInteractHeld = true;
        private void OnInteractCanceled(InputAction.CallbackContext ctx) => IsInteractHeld = false;

        private void OnSprintStarted(InputAction.CallbackContext ctx) => SprintHeld = true;
        private void OnSprintCanceled(InputAction.CallbackContext ctx) => SprintHeld = false;

        //Callbacks cho hotbars
        private void OnHotbar1Performed(InputAction.CallbackContext ctx) => OnSlotSelected?.Invoke(0);
        private void OnHotbar2Performed(InputAction.CallbackContext ctx) => OnSlotSelected?.Invoke(1);
        private void OnHotbar3Performed(InputAction.CallbackContext ctx) => OnSlotSelected?.Invoke(2);
        private void OnHotbar4Performed(InputAction.CallbackContext ctx) => OnSlotSelected?.Invoke(3);
        private void OnHotbar5Performed(InputAction.CallbackContext ctx) => OnSlotSelected?.Invoke(4);

        private void OnItemDropPerformed(InputAction.CallbackContext ctx) => OnDropItemPressed?.Invoke();
        /// <summary>
        /// Call this after consumption of jump input in Update or FixedUpdate.
        /// </summary>
        public void ConsumeJump()
        {
            JumpPressed = false;
        }

        public void ConsumeAttack()
        {
            AttackPressed = false;
        }
    }
}

