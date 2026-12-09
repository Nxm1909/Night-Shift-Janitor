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

        private Vector2 _actionMove, _actionLook;
        private bool _actionSprint, _actionInteract;

        /// <summary>Gameplay controls are live (not a menu): the touch HUD only feeds them then.</summary>
        public bool GameplayInputActive => _inputActions != null && _inputActions.Player.enabled && !_uiModeRequested;

        public Vector2 MoveInput
        {
            get
            {
                if (!MobilePlatform.IsMobile || !GameplayInputActive) return _actionMove;
                Vector2 touch = TouchControls.Move;
                return touch.sqrMagnitude > _actionMove.sqrMagnitude ? touch : _actionMove;
            }
            private set => _actionMove = value;
        }

        public Vector2 LookInput
        {
            get => MobilePlatform.IsMobile && GameplayInputActive ? _actionLook + TouchControls.LookThisFrame : _actionLook;
            private set => _actionLook = value;
        }

        public bool JumpPressed { get; private set; }
        /// <summary>C was pressed this frame: toggles crouching (consumed by the controller).</summary>
        public bool CrouchPressed { get; private set; }
        public bool AttackPressed { get; private set; }

        public bool SprintHeld
        {
            get => _actionSprint || (MobilePlatform.IsMobile && GameplayInputActive && TouchControls.SprintToggled);
            private set => _actionSprint = value;
        }

        public bool IsInteractHeld
        {
            get => _actionInteract || (MobilePlatform.IsMobile && GameplayInputActive && TouchControls.InteractHeld);
            private set => _actionInteract = value;
        }
        internal bool InventoryInputBlocked { get; set; }

        public event Action<int> OnSlotSelected;
        public event Action OnDropItemPressed;
        /// <summary>[P]: draw the wall hand sigil (Player action map only).</summary>
        public event Action OnHandSigilPressed;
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
            if (MobilePlatform.IsMobile) DisablePointerGameplayBindings(_inputActions);
            _uiModeRequested = MenuEntryRequested;
        }

        /// <summary>
        /// Touch: looking comes from the HUD's look area and the flashlight from its button. Without this every
        /// finger drag (even on the joystick) would turn the camera and every tap would toggle the flashlight.
        /// </summary>
        private static void DisablePointerGameplayBindings(InputSystem_Actions actions)
        {
            DisableBindings(actions.Player.Look, "<Pointer>/", "<Mouse>/", "<Touchscreen>/");
            DisableBindings(actions.Player.Attack, "<Pointer>/", "<Mouse>/", "<Touchscreen>/");
        }

        private static void DisableBindings(InputAction action, params string[] prefixes)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                string path = action.bindings[i].path;
                if (string.IsNullOrEmpty(path)) continue;
                foreach (string prefix in prefixes)
                    if (path.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        action.ApplyBindingOverride(i, string.Empty);
                        break;
                    }
            }
        }

        // ---- Touch HUD buttons ---------------------------------------------------------------------------

        public void PressTouchJump() { if (GameplayInputActive) JumpPressed = true; }
        public void PressTouchCrouch() { if (GameplayInputActive) CrouchPressed = true; }
        public void PressTouchAttack() { if (GameplayInputActive) AttackPressed = true; }
        public void PressTouchDrop() { if (GameplayInputActive && !InventoryInputBlocked) OnDropItemPressed?.Invoke(); }
        public void PressTouchSlot(int slot) { if (GameplayInputActive) SelectSlot(slot); }
        /// <summary>The pause button: same as Escape / Android back.</summary>
        public void PressTouchCancel() => OnCancelPressed?.Invoke();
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

            // Touch: nothing to lock, and a locked cursor would stop the mouse from driving the HUD in the Editor.
            if (MobilePlatform.IsMobile) return;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            _relockCursorUntilFrame = Time.frameCount + CursorRelockFrames;
        }

        // The Editor's Game view frees the cursor when Escape is pressed, after scripts ran that frame,
        // so closing a panel with Escape would leave the OS cursor free. Re-lock until the key is up.
        private const int CursorRelockFrames = 2;
        private int _relockCursorUntilFrame = -1;

        private void LateUpdate()
        {
            Keyboard keyboard = Keyboard.current;
            // Escape during gameplay that did not open a menu (pause refused during a transition, cutscene, etc.)
            // would otherwise leave the Editor's freed cursor visible while the player keeps moving and looking.
            if (!_uiModeRequested && _inputActions != null && _inputActions.Player.enabled &&
                keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
                _relockCursorUntilFrame = Time.frameCount + CursorRelockFrames;

            if (_relockCursorUntilFrame < 0 || MobilePlatform.IsMobile) return;
            if (_uiModeRequested) { _relockCursorUntilFrame = -1; return; }

            if (keyboard != null && keyboard.escapeKey.isPressed)
                _relockCursorUntilFrame = Time.frameCount + CursorRelockFrames;

            AllowEditorCursorLock();
            // The Editor can release the lock while lockState still reports Locked, so force a real re-apply.
            Cursor.lockState = CursorLockMode.None;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (Time.frameCount >= _relockCursorUntilFrame) _relockCursorUntilFrame = -1;
        }

#if UNITY_EDITOR
        private static System.Reflection.MethodInfo s_setAllowCursorLock;
        private static System.Reflection.MethodInfo s_setAllowCursorHide;
        private static object s_cursorLockReason;
        private static bool s_editorCursorApiResolved;
#endif

        /// <summary>
        /// The Game view answers Escape with Unsupported.SetAllowCursorLock(false) and only allows it
        /// again after a click inside the view. Undo that the same way the Game view does on click.
        /// </summary>
        private static void AllowEditorCursorLock()
        {
#if UNITY_EDITOR
            if (!s_editorCursorApiResolved)
            {
                s_editorCursorApiResolved = true;
                Type unsupported = Type.GetType("UnityEditor.Unsupported, UnityEditor.CoreModule");
                if (unsupported == null)
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                        if ((unsupported = assembly.GetType("UnityEditor.Unsupported")) != null) break;
                Type reasons = unsupported?.GetNestedType("DisallowCursorLockReasons",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static |
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                if (reasons != null && Enum.IsDefined(reasons, "Other"))
                {
                    s_cursorLockReason = Enum.Parse(reasons, "Other");
                    s_setAllowCursorLock = unsupported.GetMethod("SetAllowCursorLock", flags, null,
                        new[] { typeof(bool), reasons }, null);
                }
                s_setAllowCursorHide = unsupported?.GetMethod("SetAllowCursorHide", flags, null,
                    new[] { typeof(bool) }, null);
            }

            try
            {
                s_setAllowCursorLock?.Invoke(null, new[] { (object)true, s_cursorLockReason });
                s_setAllowCursorHide?.Invoke(null, new object[] { true });
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Could not re-allow the Editor cursor lock: {exception.Message}");
                s_setAllowCursorLock = s_setAllowCursorHide = null;
            }
#endif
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
            _inputActions.Player.Crouch.performed += OnCrouchPerformed;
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
            _inputActions.Player.HandSigil.performed += OnHandSigilPerformed;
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
                _inputActions.Player.Crouch.performed -= OnCrouchPerformed;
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
                _inputActions.Player.HandSigil.performed -= OnHandSigilPerformed;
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
            CrouchPressed = false;
            AttackPressed = false;
            SprintHeld = false;
            IsInteractHeld = false;
            if (MobilePlatform.IsMobile) TouchControls.ReleaseAll();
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
        private void OnCrouchPerformed(InputAction.CallbackContext ctx) => CrouchPressed = true;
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

        private void OnHandSigilPerformed(InputAction.CallbackContext ctx)
        {
            // The hand sigil uses the PC webcam bridge; the mobile version is pure gameplay.
            if (!MobilePlatform.IsMobile) OnHandSigilPressed?.Invoke();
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
        public void ConsumeCrouch() => CrouchPressed = false;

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

