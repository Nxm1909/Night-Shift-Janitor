using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// State written by the on-screen touch HUD and read by gameplay. The HUD owns the joystick, look area and
    /// buttons; <see cref="PlayerInputs"/> merges them with the keyboard/mouse/gamepad actions.
    /// Scenes with their own keys (skip a cutscene, put a note down, peek out of a door) ask for a context button
    /// each frame with <see cref="Request"/> and read it with <see cref="Pressed"/> / <see cref="Held"/>.
    /// </summary>
    public static class TouchControls
    {
        /// <summary>Joystick direction, magnitude 0..1.</summary>
        public static Vector2 Move { get; set; }
        public static bool SprintToggled { get; set; }
        public static bool InteractHeld { get; set; }

        /// <summary>Screen pixels to mouse-delta units: a full-width swipe turns about 180 degrees at default sensitivity.</summary>
        public const float LookScale = 1f;

        private static Vector2 _lookAccumulated;
        private static Vector2 _lookThisFrame;
        private static int _lookFrame = -1;

        /// <summary>Set by the HUD: true when a screen point lies on one of its controls.</summary>
        public static Func<Vector2, bool> IsOverControl;

        public sealed class ContextAction
        {
            public string Id;
            public string Label;
            public bool Hold;
            public int RequestedFrame;
            public int Order;
            internal bool Down;
            internal int PressedFrame = -10;
            internal bool PressConsumed = true;
        }

        private static readonly Dictionary<string, ContextAction> Actions = new Dictionary<string, ContextAction>();
        private static readonly List<ContextAction> Visible = new List<ContextAction>();
        private static int _requestOrder;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Move = Vector2.zero;
            SprintToggled = InteractHeld = false;
            _lookAccumulated = _lookThisFrame = Vector2.zero;
            _lookFrame = -1;
            IsOverControl = null;
            Actions.Clear();
            Visible.Clear();
        }

        /// <summary>Drag delta from the look area, in screen pixels.</summary>
        public static void AddLook(Vector2 screenPixels)
        {
            float toReference = 1080f / Mathf.Max(1f, Screen.height);
            _lookAccumulated += screenPixels * (toReference * LookScale);
        }

        /// <summary>The look drag for this frame. Every reader in the same frame gets the same value.</summary>
        public static Vector2 LookThisFrame
        {
            get
            {
                if (_lookFrame != Time.frameCount)
                {
                    _lookFrame = Time.frameCount;
                    _lookThisFrame = _lookAccumulated;
                    _lookAccumulated = Vector2.zero;
                }
                return _lookThisFrame;
            }
        }

        /// <summary>Drops held buttons and drags, e.g. when the HUD hides or the app loses focus.</summary>
        public static void ReleaseAll()
        {
            Move = Vector2.zero;
            InteractHeld = false;
            _lookAccumulated = Vector2.zero;
            foreach (var action in Actions.Values) action.Down = false;
        }

        // ---- Context buttons -------------------------------------------------------------------------------

        /// <summary>
        /// Shows a context button this frame (call every frame while it applies). Does nothing on PC.
        /// <paramref name="hold"/> buttons report <see cref="Held"/> while the finger stays down.
        /// </summary>
        public static void Request(string id, string label, bool hold = false)
        {
            if (!MobilePlatform.IsMobile || string.IsNullOrEmpty(id)) return;
            if (!Actions.TryGetValue(id, out var action))
            {
                action = new ContextAction { Id = id };
                Actions.Add(id, action);
            }
            if (action.RequestedFrame < Time.frameCount - 2) action.Order = ++_requestOrder;
            action.Label = label;
            action.Hold = hold;
            action.RequestedFrame = Time.frameCount;
        }

        /// <summary>True once after the context button was tapped.</summary>
        public static bool Pressed(string id)
        {
            if (!Actions.TryGetValue(id, out var action) || action.PressConsumed) return false;
            if (Time.frameCount - action.PressedFrame > 2) { action.PressConsumed = true; return false; }
            action.PressConsumed = true;
            return true;
        }

        public static bool Held(string id) =>
            Actions.TryGetValue(id, out var action) && action.Down && Time.frameCount - action.RequestedFrame <= 2;

        /// <summary>The context buttons requested in the last frames, oldest request first.</summary>
        public static List<ContextAction> VisibleActions()
        {
            Visible.Clear();
            foreach (var action in Actions.Values)
                if (Time.frameCount - action.RequestedFrame <= 2) Visible.Add(action);
                else action.Down = false;
            Visible.Sort((a, b) => a.Order.CompareTo(b.Order));
            return Visible;
        }

        internal static void SetDown(ContextAction action, bool down)
        {
            if (down && !action.Down)
            {
                action.PressedFrame = Time.frameCount;
                action.PressConsumed = false;
            }
            action.Down = down;
        }

        // ---- Pointer ---------------------------------------------------------------------------------------

        private const float TapSeconds = .3f;
        private static int _tapFrame = -1, _trackedFrame = -1;
        private static double _mouseDownTime;
        private static Vector2 _mouseDownPosition;
        private static bool _mouseDownOnControl;

        /// <summary>
        /// PC: a left click (as before). Touch: a quick tap away from the touch controls, so dragging the view
        /// does not also advance dialogue or skip a cinematic. Replaces Mouse.leftButton.wasPressedThisFrame.
        /// </summary>
        public static bool PrimaryPressedThisFrame()
        {
            if (!MobilePlatform.IsMobile) return Mouse.current?.leftButton.wasPressedThisFrame == true;
            TrackTaps();
            return _tapFrame == Time.frameCount;
        }

        /// <summary>Runs once per frame (the touch HUD calls it early; readers call it again harmlessly).</summary>
        public static void TrackTaps()
        {
            if (_trackedFrame == Time.frameCount) return;
            _trackedFrame = Time.frameCount;
            double now = Time.realtimeSinceStartupAsDouble;
            float slop = 24f * Mathf.Max(1f, Screen.height / 1080f);

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 position = mouse.position.ReadValue();
                if (mouse.leftButton.isPressed) _lastTouchTime = now;
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    _mouseDownTime = now;
                    _mouseDownPosition = position;
                    _mouseDownOnControl = IsOverControl != null && IsOverControl(position);
                }
                else if (mouse.leftButton.wasReleasedThisFrame && !_mouseDownOnControl &&
                         now - _mouseDownTime < TapSeconds && (position - _mouseDownPosition).magnitude < slop)
                    _tapFrame = Time.frameCount;
            }

            // Holding still anywhere away from the controls ("hold the screen to skip"). Dragging (looking around)
            // never counts.
            float holdSlop = 2f * slop;
            float held = 0f;
            if (mouse != null && mouse.leftButton.isPressed && !_mouseDownOnControl &&
                (mouse.position.ReadValue() - _mouseDownPosition).magnitude < holdSlop)
                held = (float)(now - _mouseDownTime);

            Touchscreen touch = Touchscreen.current;
            if (touch == null) { _screenHoldSeconds = held; return; }
            double inputNow = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
            held = Mathf.Max(held, HeldStill(touch.primaryTouch, inputNow, holdSlop));
            foreach (var finger in touch.touches) held = Mathf.Max(held, HeldStill(finger, inputNow, holdSlop));
            _screenHoldSeconds = held;

            if (touch.press.isPressed) _lastTouchTime = now;
            foreach (var finger in Fingers(touch))
            {
                if (!finger.press.wasReleasedThisFrame) continue;
                Vector2 start = finger.startPosition.ReadValue();
                if (inputNow - finger.startTime.ReadValue() >= TapSeconds) continue;
                if ((finger.position.ReadValue() - start).magnitude >= slop) continue;
                if (IsOverControl != null && IsOverControl(start)) continue;
                _tapFrame = Time.frameCount;
            }
        }

        private static float _screenHoldSeconds;
        private static double _lastTouchTime = double.NegativeInfinity;

        /// <summary>The primary touch plus every finger slot (some devices only fill one of them).</summary>
        private static IEnumerable<UnityEngine.InputSystem.Controls.TouchControl> Fingers(Touchscreen touch)
        {
            yield return touch.primaryTouch;
            foreach (var finger in touch.touches) yield return finger;
        }

        /// <summary>A finger touched the screen within the last <paramref name="seconds"/> (mobile only).</summary>
        public static bool TouchedWithin(float seconds)
        {
            if (!MobilePlatform.IsMobile) return false;
            TrackTaps();
            return Time.realtimeSinceStartupAsDouble - _lastTouchTime <= seconds;
        }

        private static float HeldStill(UnityEngine.InputSystem.Controls.TouchControl finger, double now, float slop)
        {
            if (!finger.press.isPressed) return 0f;
            Vector2 from = finger.startPosition.ReadValue();
            if ((finger.position.ReadValue() - from).magnitude >= slop) return 0f;
            if (IsOverControl != null && IsOverControl(from)) return 0f;
            return Mathf.Max(0f, (float)(now - finger.startTime.ReadValue()));
        }

        /// <summary>How long a finger (or the mouse in the Editor simulation) has been held still on the screen,
        /// away from the touch controls; 0 when nothing is held. Mobile only.</summary>
        public static float ScreenHoldSeconds
        {
            get
            {
                if (!MobilePlatform.IsMobile) return 0f;
                TrackTaps();
                return _screenHoldSeconds;
            }
        }

        /// <summary>The screen is being held to skip (a short grace so a tap does not start it).</summary>
        public static bool ScreenHeldToSkip => ScreenHoldSeconds > .15f;

        /// <summary>Any finger on the screen (counts as activity, like a held key).</summary>
        public static bool AnyTouchHeld => Touchscreen.current?.press.isPressed == true;
    }
}
