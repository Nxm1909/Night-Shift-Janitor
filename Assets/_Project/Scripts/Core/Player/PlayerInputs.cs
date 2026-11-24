using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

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
        internal bool InventoryInputBlocked { get; set; }

        public event Action<int> OnSlotSelected;
        public event Action OnDropItemPressed;
        public event Action OnCancelPressed;
        public static bool MenuEntryRequested { get; set; }
        private bool _uiModeRequested;
        private const double TelexWindowSeconds = .055;
        private double _dropAt = double.PositiveInfinity;
        private double _lastTelexText = double.NegativeInfinity;
        private double _lastWPress = double.NegativeInfinity;
        private Keyboard _dropKeyboard;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            MenuEntryRequested = false;
        }

        private void Awake()
        {
            if( Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            _inputActions = new InputSystem_Actions();
            _uiModeRequested = MenuEntryRequested;
        }
        public void SwitchUIActionMap()
        {
            _uiModeRequested = true;
            ClearBufferedInputs();
            _inputActions.Player.Disable();
            _inputActions.UI.Enable();

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

        }

        public void SwitchPlayerActionMap()
        {
            _uiModeRequested = false;
            ClearBufferedInputs();
            _inputActions.UI.Disable();
            _inputActions.Player.Enable();
            _inputActions.UI.Cancel.Enable();

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void OnEnable()
        {
            if (_inputActions == null)
            {
                _inputActions = new InputSystem_Actions();
            }

            if (_uiModeRequested)
                _inputActions.UI.Enable();
            else
            {
                _inputActions.Player.Enable();
                _inputActions.UI.Cancel.Enable();
            }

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
            foreach (var device in InputSystem.devices) WatchKeyboard(device, InputDeviceChange.Added);
            InputSystem.onDeviceChange += WatchKeyboard;
            InputSystem.onAfterUpdate += TrackTelexKey;
            _inputActions.UI.Cancel.performed += OnCancel;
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
                InputSystem.onDeviceChange -= WatchKeyboard;
                InputSystem.onAfterUpdate -= TrackTelexKey;
                foreach (var device in InputSystem.devices) WatchKeyboard(device, InputDeviceChange.Removed);
                _inputActions.UI.Cancel.performed -= OnCancel;


                _inputActions.Player.Disable();
                _inputActions.UI.Disable();
                ClearBufferedInputs();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            _inputActions?.Dispose();
        }

        public void ClearBufferedInputs()
        {
            CancelPendingDrop();
            _lastTelexText = _lastWPress = double.NegativeInfinity;
            MoveInput = Vector2.zero;
            LookInput = Vector2.zero;
            JumpPressed = false;
            AttackPressed = false;
            SprintHeld = false;
            IsInteractHeld = false;
        }

        public static bool HasAnyPhysicalButtonPressed()
        {
            foreach (InputDevice device in InputSystem.devices)
            {
                foreach (InputControl control in device.allControls)
                {
                    if (control is ButtonControl button && button.isPressed) return true;
                }
            }
            return false;
        }

        private void OnCancel(InputAction.CallbackContext context) => OnCancelPressed?.Invoke();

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
        private void OnHotbar1Performed(InputAction.CallbackContext ctx) => SelectSlot(0);
        private void OnHotbar2Performed(InputAction.CallbackContext ctx) => SelectSlot(1);
        private void OnHotbar3Performed(InputAction.CallbackContext ctx) => SelectSlot(2);
        private void OnHotbar4Performed(InputAction.CallbackContext ctx) => SelectSlot(3);
        private void OnHotbar5Performed(InputAction.CallbackContext ctx) => SelectSlot(4);

        private void SelectSlot(int slot)
        {
            if (!InventoryInputBlocked) OnSlotSelected?.Invoke(slot);
        }

        private void WatchKeyboard(InputDevice device, InputDeviceChange change)
        {
            if (device is not Keyboard keyboard) return;
            if (change == InputDeviceChange.Added) keyboard.onTextInput += OnKeyboardText;
            if (change == InputDeviceChange.Removed)
            {
                keyboard.onTextInput -= OnKeyboardText;
                if (_dropKeyboard == keyboard) CancelPendingDrop();
            }
        }

        private void TrackTelexKey()
        {
            if (_uiModeRequested || Keyboard.current?.wKey.wasPressedThisFrame != true) return;
            _lastWPress = Time.realtimeSinceStartupAsDouble;
            CancelPendingDrop();
        }

        private void OnKeyboardText(char character)
        {
            if (character != '\u01af' && character != '\u01b0') return;
            _lastTelexText = Time.realtimeSinceStartupAsDouble;
            CancelPendingDrop();
        }

        private void OnItemDropPerformed(InputAction.CallbackContext ctx)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (InventoryInputBlocked || now - _lastTelexText <= TelexWindowSeconds) return;
            if (ctx.control.device is not Keyboard keyboard)
            {
                OnDropItemPressed?.Invoke();
                return;
            }

            if (keyboard.wKey.wasPressedThisFrame || now - _lastWPress <= TelexWindowSeconds) return;
            _dropKeyboard = keyboard;
            _dropAt = now + TelexWindowSeconds;
        }

        private void Update()
        {
            if (_dropKeyboard == null) return;
            if (_uiModeRequested || InventoryInputBlocked || _dropKeyboard.wKey.wasPressedThisFrame)
            {
                CancelPendingDrop();
                return;
            }

            if (Time.realtimeSinceStartupAsDouble < _dropAt) return;
            CancelPendingDrop();
            OnDropItemPressed?.Invoke();
        }

        private void CancelPendingDrop()
        {
            _dropKeyboard = null;
            _dropAt = double.PositiveInfinity;
        }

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

