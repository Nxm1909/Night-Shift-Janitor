using System.Collections.Generic;
using NightShiftJanitor.AR.Gestures;
using NightShiftJanitor.AR.Sync;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// AR minigame flow on the phone:
    /// 1. Scan  - point the camera at a QR board shown by the PC game (area id).
    /// 2. Place - aim at a table, tap: the area's mini map is put on the detected plane.
    /// 3. Play  - move the chibi janitor (joystick or pinch-and-drag) and clean each trash spot
    ///            (hold the button or hold a fist for about a second).
    /// 4. Result.
    /// When the code carries a shift session (PC game connected to the Docker broker), the map follows the PC:
    /// trash picked up there disappears here, and trash cleaned here disappears from the PC game (ArPhoneSync).
    /// </summary>
    public sealed class ArMinigameController : MonoBehaviour
    {
        enum Phase { Scanning, Placing, Playing, Result }

        [SerializeField] ArAreaCatalog catalog;
        [SerializeField] ARRaycastManager raycastManager;
        [SerializeField] ARPlaneManager planeManager;
        [Tooltip("Optional: keeps the placed map attached to its plane as ARCore refines tracking.")]
        [SerializeField] ARAnchorManager anchorManager;
        [SerializeField] ARCameraManager cameraManager;
        [SerializeField] Camera arCamera;
        [SerializeField] QrScanner scanner;
        [SerializeField] HandGestureTracker hands;
        [SerializeField] ArMinigameUI ui;
        [Tooltip("URP material for runtime primitives (chibi, markers, reticle); CreatePrimitive's default is missing in the player.")]
        [SerializeField] Material primitiveMaterial;

        [Header("Mini map")]
        [Tooltip("Size of the area's longer side on the table, in metres. Tab S11 shows ~0.55 x 0.34 m of table at 45 cm.")]
        [SerializeField, Range(0.2f, 2f)] float tableSize = 0.4f;
        [SerializeField, Range(0.1f, 1f)] float minZoom = 0.25f;
        [SerializeField, Range(1f, 5f)] float maxZoom = 3f;
        [Header("Cleaning")]
        [Tooltip("Reach of the janitor's broom, in map metres.")]
        [SerializeField] float cleanReach = 3f;
        [SerializeField] float cleanSeconds = 1f;

        Phase _phase;
        ArAreaDefinition _area;
        Transform _anchor;      // pose on the table
        Transform _mapRoot;     // scaled real-scale map
        ChibiJanitor _chibi;
        readonly List<ArTrash> _trash = new List<ArTrash>();
        readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();
        float _zoom = 1f;
        float _baseScale = 0.01f;
        float _startTime;
        int _cleared;
        bool _handsOn = true;
        bool _showLandmarks;
        float _lastPinchDistance;
        Pose _pendingPose;
        TrackableId _pendingPlane;
        bool _poseValid;
        float _fps;
        GameObject _reticle;
        int _gestureCleans;
        int _buttonCleans;
        ArPhoneSync _sync;
        int _removedByPc;

        void Awake()
        {
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            if (ui == null) ui = new GameObject("AR UI", typeof(RectTransform)).AddComponent<ArMinigameUI>();
            ui.Build();
            ui.ZoomIn += () => SetZoom(_zoom * 1.25f);
            ui.ZoomOut += () => SetZoom(_zoom / 1.25f);
            ui.Replace += () => { ClearMap(keepArea: true); EnterPlacing(); };
            ui.Rescan += EnterScanning;
            ui.PlayAgain += EnterScanning;
            ui.ToggleHands += () => { _handsOn = !_handsOn; ApplyHandsEnabled(); };
            ui.ToggleDebug += () => _showLandmarks = !_showLandmarks;
            ui.SaveFrame += () =>
            {
                string path = hands.SaveDebugFrame();
                ui.SetHint(path != null ? "Đã lưu khung: " + System.IO.Path.GetFileName(path) : "Chưa có khung hình để lưu");
            };
            scanner.Scanned += OnScanned;
            _reticle = MakeReticle(primitiveMaterial);
        }

        void Start()
        {
            if (cameraManager != null) cameraManager.frameReceived += LogCameraConfigurations;
            EnterScanning();
        }

        /// <summary>Lists what ARCore offers on this device (CPU image size / fps) once the camera runs, so camera choices are evidence-based.</summary>
        void LogCameraConfigurations(ARCameraFrameEventArgs _)
        {
            cameraManager.frameReceived -= LogCameraConfigurations;
            try
            {
                using var configurations = cameraManager.GetConfigurations(Unity.Collections.Allocator.Temp);
                var current = cameraManager.currentConfiguration;
                foreach (var configuration in configurations)
                    Debug.Log($"[AR] camera config {configuration}{(current.HasValue && current.Value == configuration ? " (current)" : "")}");
            }
            catch (System.Exception e)
            {
                Debug.Log("[AR] camera configs unavailable: " + e.Message);
            }
        }

        void OnDestroy()
        {
            StopSync();
            if (cameraManager != null) cameraManager.frameReceived -= LogCameraConfigurations;
        }

        // ── phases ─────────────────────────────────────────────────────────────

        void EnterScanning()
        {
            ClearMap(keepArea: false);
            StopSync();
            _phase = Phase.Scanning;
            scanner.enabled = true;
            hands.enabled = false;
            SetPlanesVisible(false);
            _reticle.SetActive(false);
            ui.SetMode(scanning: true, playing: false, result: false);
            ui.SetTitle("Night Shift Janitor AR", "");
            ui.SetHint("Hướng camera vào mã QR trên bảng \"Nhiệm vụ AR\" trong game");
        }

        void OnScanned(ArQrPayload payload)
        {
            if (_phase != Phase.Scanning) return;
            var area = catalog != null ? catalog.Find(payload.AreaId) : null;
            if (area == null || area.prefab == null)
            {
                ui.SetHint($"Mã QR của khu \"{payload.AreaId}\" chưa có map AR trong bản app này");
                return;
            }
            _area = area;
            StopSync();
            if (ArPhoneSync.TryStart(payload, out _sync))
            {
                _sync.HiddenChanged += ApplyHidden;
                _sync.ShiftEnded += () => ui.SetHint("Ca trực trên máy tính đã kết thúc, kết quả không còn được đồng bộ");
            }
            Vibrate();
            EnterPlacing();
        }

        void StopSync()
        {
            _sync?.Dispose();
            _sync = null;
        }

        /// <summary>The PC says these spots are gone (picked up there, or not part of today's shift): drop them from the map.</summary>
        void ApplyHidden(HashSet<string> hidden)
        {
            for (int i = _trash.Count - 1; i >= 0; i--)
            {
                var trash = _trash[i];
                if (trash.Cleared || !hidden.Contains(trash.Point.id)) continue;
                Destroy(trash.gameObject);
                _trash.RemoveAt(i);
                _removedByPc++;
            }
        }

        string SyncStatus()
        {
            if (_sync == null) return "Offline";
            if (_sync.Connected) return $"Đồng bộ PC · ca {_sync.SessionId}";
            return _sync.LastError != null ? $"Không kết nối được PC ({_sync.Server})" : "Đang kết nối PC...";
        }

        void EnterPlacing()
        {
            _phase = Phase.Placing;
            scanner.enabled = false;
            hands.enabled = false;
            SetPlanesVisible(true);
            ui.SetMode(scanning: false, playing: false, result: false);
            ui.SetTitle(_area.displayName, SyncStatus());
            ui.SetHint("Đưa camera quét mặt bàn, rồi chạm vào màn hình để đặt map");
        }

        void Place(Pose pose, TrackableId plane)
        {
            // the map's +Z points away from the player
            var rotation = Quaternion.identity;
            Vector3 forward = Vector3.ProjectOnPlane(arCamera.transform.forward + arCamera.transform.up, Vector3.up);
            if (forward.sqrMagnitude > 1e-4f) rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            _anchor = CreateAnchor(new Pose(pose.position, rotation), plane);

            float longest = Mathf.Max(_area.walkableSize.x, _area.walkableSize.y, 1f);
            _baseScale = tableSize / longest;
            _zoom = 1f;
            _mapRoot = new GameObject(_area.displayName).transform;
            _mapRoot.SetParent(_anchor, false);
            _mapRoot.localScale = Vector3.one * _baseScale;
            Instantiate(_area.prefab, _mapRoot, false);

            float chibiHeight = Mathf.Max(2.5f, longest / 18f);
            _chibi = ChibiJanitor.Create(_mapRoot, chibiHeight, primitiveMaterial);
            _chibi.transform.localPosition = _area.janitorStart;
            _chibi.Speed = Mathf.Max(6f, longest / 7f);
            var half = _area.walkableSize * 0.5f;
            _chibi.Walkable = new Rect(-half.x, -half.y, _area.walkableSize.x, _area.walkableSize.y);

            _removedByPc = 0;
            foreach (var point in _area.trash)
                if (_sync != null && _sync.Hidden.Contains(point.id)) _removedByPc++;
                else _trash.Add(ArTrash.Create(_mapRoot, point, point.visual != null ? point.visual : catalog.defaultTrashVisual, chibiHeight * 0.45f, primitiveMaterial));
            _cleared = 0;
            _gestureCleans = _buttonCleans = 0;
            _startTime = Time.time;
            _phase = Phase.Playing;
            _reticle.SetActive(false);
            SetPlanesVisible(false);
            ApplyHandsEnabled();
            ui.SetMode(scanning: false, playing: true, result: false);
        }

        /// <summary>
        /// Map root that follows ARCore's refinements: an ARAnchor attached to the plane that was hit, so the map
        /// does not drift as tracking improves (AR Foundation anchors guide). Plain transform if anchoring fails.
        /// The yaw lives on a child because a plane anchor keeps the plane's own orientation.
        /// </summary>
        Transform CreateAnchor(Pose pose, TrackableId planeId)
        {
            ARAnchor anchor = null;
            var plane = planeManager != null ? planeManager.GetPlane(planeId) : null;
            if (anchorManager != null && anchorManager.enabled && anchorManager.subsystem != null && plane != null)
            {
                try { anchor = anchorManager.AttachAnchor(plane, new Pose(pose.position, plane.transform.rotation)); }
                catch (System.Exception e) { Debug.LogWarning("[AR] anchor not attached: " + e.Message); }
            }
            var root = new GameObject("AR Area Root").transform;
            if (anchor != null)
            {
                root.SetParent(anchor.transform, false);
                root.SetPositionAndRotation(pose.position, pose.rotation);
            }
            else root.SetPositionAndRotation(pose.position, pose.rotation);
            return root;
        }

        void Finish()
        {
            _phase = Phase.Result;
            hands.enabled = false;
            float seconds = Time.time - _startTime;
            string text = _cleared == 0
                ? $"{_area.displayName} đã sạch!\n\nRác ở khu này đã được dọn trên máy tính."
                : $"Đã dọn sạch {_area.displayName}!\n\n{_cleared} bãi rác trong {seconds:0.0} giây\n" +
                  $"Dọn bằng cử chỉ tay: {_gestureCleans} · bằng nút: {_buttonCleans}";
            if (_sync != null && _removedByPc > 0) text += $"\n{_removedByPc} bãi đã được nhặt trên máy tính";
            if (_sync != null) text += _sync.Connected ? "\n\nĐã đồng bộ với game PC" : "\n\nChưa đồng bộ được với game PC";
            ui.ShowResult(text);
            ui.SetHint("Quay lại game trên máy tính và tiếp tục ca trực");
        }

        void ClearMap(bool keepArea)
        {
            if (_anchor != null)
            {
                var anchor = _anchor.GetComponentInParent<ARAnchor>();
                Destroy(_anchor.gameObject);   // the map disappears now; the anchor is removed from ARCore below
                bool removed = anchor != null && anchorManager != null && anchorManager.enabled && anchorManager.TryRemoveAnchor(anchor);
                if (anchor != null && !removed) Destroy(anchor.gameObject);
            }
            _anchor = null;
            _mapRoot = null;
            _chibi = null;
            _trash.Clear();
            if (!keepArea) _area = null;
            ui.SetProgress(0f);
        }

        // ── per frame ──────────────────────────────────────────────────────────

        void Update()
        {
            _sync?.Pump();
            switch (_phase)
            {
                case Phase.Placing: UpdatePlacing(); break;
                case Phase.Playing: UpdatePlaying(); break;
            }
        }

        void UpdatePlacing()
        {
            var centre = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            _poseValid = raycastManager.Raycast(centre, _hits, TrackableType.PlaneWithinPolygon);
            _reticle.SetActive(_poseValid);
            if (_poseValid)
            {
                _pendingPose = _hits[0].pose;
                _pendingPlane = _hits[0].trackableId;
                _reticle.transform.position = _pendingPose.position;
            }
            if (_poseValid && TappedThisFrame()) Place(_pendingPose, _pendingPlane);
        }

        void UpdatePlaying()
        {
            float dt = Time.deltaTime;
            Vector2 stick = ui.Joystick.Value;
            bool gestureClean = false;
            if (hands.enabled)
            {
                var state = hands.State;
                if (stick.sqrMagnitude < 0.01f) stick = state.Move;
                gestureClean = state.CleanHeld;
                ui.SetGesture(GestureText(state) + $"\n{hands.InferenceMilliseconds:0} ms", hands.LastProbabilities);
                ui.SetLandmarks(_showLandmarks && hands.HandFound, hands.NormalisedLandmarks);
            }
            _fps = Mathf.Lerp(_fps <= 0f ? 30f : _fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
            ui.SetDebug(_showLandmarks, $"{hands.DebugLine}\n{hands.InferenceMilliseconds:0} ms/lượt · {_fps:0} FPS");
            bool buttonClean = ui.CleanButton.Held;
            bool cleaning = gestureClean || buttonClean;

            // screen-relative movement on the table
            var (right, forward) = TableAxes(arCamera.transform, _anchor.up);
            if (!cleaning) _chibi.Move(right * stick.x + forward * stick.y, dt);
            else _chibi.Move(Vector3.zero, dt);
            _chibi.PlayClean(cleaning, dt);

            ArTrash target = Nearest();
            float progress = 0f;
            if (target != null)
            {
                if (cleaning)
                {
                    if (target.AddCleaning(dt / cleanSeconds))
                    {
                        _cleared++;
                        if (gestureClean) _gestureCleans++; else _buttonCleans++;
                        _sync?.ReportCleaned(target.Point, gestureClean);
                        Vibrate();
                    }
                }
                else target.ResetCleaning();
                progress = target.Cleared ? 0f : target.Progress;
            }
            ui.SetProgress(progress);
            UpdatePinchZoom();

            float elapsed = Time.time - _startTime;
            string status = _sync != null ? "   " + SyncStatus() : "";
            ui.SetTitle(_area.displayName, $"Rác: {_cleared}/{_trash.Count}   ⏱ {elapsed:0}s{status}");
            ui.SetHint(target != null
                ? (cleaning ? "Đang dọn..." : "Giữ nút DỌN hoặc nắm tay để dọn bãi rác này")
                : hands.enabled ? "Chụm ngón cái + ngón trỏ rồi kéo tay để đi, hoặc dùng joystick" : "Dùng joystick để đi tới bãi rác");
            // Online, every spot may already be gone on the PC: the area is clean as soon as the state says so.
            bool allGone = _cleared >= _trash.Count && (_trash.Count > 0 || (_sync != null && _sync.HasState));
            if (allGone) Finish();
        }

        /// <summary>
        /// Table directions that match "screen right" and "screen up". camera.forward alone collapses when the
        /// device looks straight down; forward + up keeps the same horizontal heading from level to top-down.
        /// </summary>
        public static (Vector3 right, Vector3 forward) TableAxes(Transform camera, Vector3 tableUp)
        {
            Vector3 forward = Vector3.ProjectOnPlane(camera.forward + camera.up, tableUp);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(camera.up, tableUp);
            forward.Normalize();
            return (Vector3.Cross(tableUp, forward).normalized, forward);
        }

        ArTrash Nearest()
        {
            ArTrash best = null;
            float bestDistance = cleanReach;
            Vector3 position = _chibi.transform.localPosition;
            foreach (var trash in _trash)
            {
                if (trash.Cleared) continue;
                Vector3 d = trash.transform.localPosition - position;
                d.y = 0f;
                float distance = d.magnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = trash;
                }
            }
            return best;
        }

        static string GestureText(GestureStateMachine state)
        {
            if (!state.HandVisible) return "Chưa thấy tay";
            return state.Stable switch
            {
                GestureClass.Pinch => "CHỤM: đang điều khiển",
                GestureClass.Fist => "NẮM: đang dọn",
                GestureClass.Open => "Tay mở",
                _ => "Không thao tác",
            };
        }

        void ApplyHandsEnabled()
        {
            hands.enabled = _handsOn && _phase == Phase.Playing;
            ui.SetHandsEnabled(_handsOn);
            ui.ShowGesturePanel(_handsOn);
            if (!_handsOn) ui.SetLandmarks(false, null);
        }

        void SetZoom(float zoom)
        {
            _zoom = Mathf.Clamp(zoom, minZoom, maxZoom);
            if (_mapRoot != null) _mapRoot.localScale = Vector3.one * (_baseScale * _zoom);
        }

        /// <summary>Two-finger pinch on the screen also zooms (outside the on-screen buttons).</summary>
        void UpdatePinchZoom()
        {
            var touchscreen = Touchscreen.current;
            if (touchscreen == null) return;
            var touches = touchscreen.touches;
            int active = 0;
            Vector2 a = default, b = default;
            foreach (var touch in touches)
            {
                if (!touch.press.isPressed) continue;
                if (active == 0) a = touch.position.ReadValue(); else b = touch.position.ReadValue();
                if (++active == 2) break;
            }
            if (active < 2)
            {
                _lastPinchDistance = 0f;
                return;
            }
            float distance = Vector2.Distance(a, b);
            if (_lastPinchDistance > 0f) SetZoom(_zoom * distance / _lastPinchDistance);
            _lastPinchDistance = distance;
        }

        bool TappedThisFrame()
        {
            var touchscreen = Touchscreen.current;
            if (touchscreen != null && touchscreen.primaryTouch.press.wasPressedThisFrame)
            {
                int id = touchscreen.primaryTouch.touchId.ReadValue();
                return EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject(id);
            }
            var mouse = Mouse.current;
            return mouse != null && mouse.leftButton.wasPressedThisFrame &&
                   (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject());
        }

        void SetPlanesVisible(bool visible)
        {
            if (planeManager == null) return;
            planeManager.enabled = visible || _phase == Phase.Placing;
            foreach (var plane in planeManager.trackables) plane.gameObject.SetActive(visible);
        }

        /// <summary>Short haptic tick (Android Vibrator service; nothing elsewhere).</summary>
        static void Vibrate(long milliseconds = 60)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                if (vibrator == null) return;
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                if (version.GetStatic<int>("SDK_INT") >= 26)
                {
                    using var effect = new AndroidJavaClass("android.os.VibrationEffect");
                    using var oneShot = effect.CallStatic<AndroidJavaObject>("createOneShot", milliseconds, -1);
                    vibrator.Call("vibrate", oneShot);
                }
                else vibrator.Call("vibrate", milliseconds);
            }
            catch (System.Exception) { /* no vibrator or no permission: haptics are optional */ }
#endif
        }

        static GameObject MakeReticle(Material material)
        {
            var ring = ArPrimitives.Create(PrimitiveType.Cylinder, null, material, new Color(0.2f, 1f, 0.55f, 1f));
            ring.name = "Placement Reticle";
            ring.transform.localScale = new Vector3(0.12f, 0.002f, 0.12f);
            ring.SetActive(false);
            return ring;
        }
    }
}
