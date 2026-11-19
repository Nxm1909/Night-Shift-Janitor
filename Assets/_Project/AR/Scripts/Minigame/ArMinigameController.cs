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
        enum Phase { Scanning, Choosing, Locating, Placing, Playing, Result }
        /// <summary>How the map is placed after a scan (the player chooses each time).</summary>
        enum PlaceMode { Table, OnQr }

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
        [Tooltip("Size of the area's longer side on the table, in metres. Tab S11 shows ~0.55 x 0.34 m of table at 45 cm, " +
                 "so 0.28 m keeps the whole map in view with room around it.")]
        [SerializeField, Range(0.1f, 2f)] float tableSize = 0.28f;
        [SerializeField, Range(0.05f, 1f)] float minZoom = 0.15f;
        [SerializeField, Range(1f, 5f)] float maxZoom = 3f;
        [Header("Cleaning")]
        [Tooltip("Reach of the janitor's broom, in map metres (at least 1.6 x the chibi's height on large maps).")]
        [SerializeField] float cleanReach = 4f;
        [SerializeField] float cleanSeconds = 0.8f;
        [Header("Map on the QR code")]
        [Tooltip("Map long side as a multiple of the QR code's width (finder to finder), clamped to tableSize.")]
        [SerializeField, Range(0.5f, 6f)] float qrMapScale = 2.5f;
        [Tooltip("Seconds of locating before falling back to placing on a table.")]
        [SerializeField, Min(3f)] float locateTimeout = 12f;
        [Header("View")]
        [Tooltip("Degrees per second while a rotate button is held.")]
        [SerializeField] float rotateSpeed = 90f;
        [SerializeField] float tiltSpeed = 45f;
        [Tooltip("Largest tilt of the map towards the viewer, in degrees.")]
        [SerializeField, Range(0f, 80f)] float maxTilt = 65f;
        [Tooltip("Starting tilt on the QR code: the map stands at the monitor's height, so it is turned towards the player.")]
        [SerializeField, Range(0f, 80f)] float qrStartTilt = 35f;
        [Tooltip("Transparent material for the soft cleaning-zone discs under the trash (Materials/ArZone.mat).")]
        [SerializeField] Material zoneMaterial;
        [Tooltip("Trash size as a fraction of the chibi's height.")]
        [SerializeField, Range(0.3f, 1.5f)] float trashSize = 0.75f;

        Phase _phase;
        ArAreaDefinition _area;
        float _reach;
        ArWalkGrid _walk;
        Transform _anchor;      // pose on the table
        Transform _view;        // yaw / tilt of the map around its centre
        Transform _mapRoot;     // scaled real-scale map
        ChibiJanitor _chibi;
        readonly List<ArTrash> _trash = new List<ArTrash>();
        readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();
        float _zoom = 1f;
        float _yaw;
        float _tilt;
        float _lastTwistAngle;
        bool _twisting;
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
        string _resultText;
        PlaceMode _placeMode = PlaceMode.Table;
        readonly QrTriangulator _triangulator = new QrTriangulator();
        float _locateStarted;
        float _scanInterval;
        bool _placingOnQr;

        void Awake()
        {
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            if (ui == null) ui = new GameObject("AR UI", typeof(RectTransform)).AddComponent<ArMinigameUI>();
            ui.Build();
            ui.ZoomIn += () => SetZoom(_zoom * 1.25f);
            ui.ZoomOut += () => SetZoom(_zoom / 1.25f);
            ui.ResetView += () =>
            {
                _yaw = 0f;
                _tilt = StartTilt();
                ApplyView();
            };
            ui.Replace += () =>
            {
                ClearMap(keepArea: true);
                if (_placeMode == PlaceMode.OnQr) EnterLocating(); else EnterPlacing();
            };
            ui.PlaceOnQr += () => { _placeMode = PlaceMode.OnQr; EnterLocating(); };
            ui.PlaceOnTable += () => { _placeMode = PlaceMode.Table; EnterPlacing(); };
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
            scanner.Sighted += OnSighted;
            scanner.CameraTransform = arCamera.transform;
            _scanInterval = scanner.Interval;
            _reticle = MakeReticle(primitiveMaterial);
        }

        void Start()
        {
            int renderer = ArCameraTuning.UseArRenderer(arCamera);
            Debug.Log(renderer >= 0 ? $"[AR] camera uses {ArCameraTuning.ArRendererName} (index {renderer})"
                                    : "[AR] no AR renderer in this quality level, using the default renderer");
            if (cameraManager != null) cameraManager.frameReceived += OnFirstCameraFrame;
            EnterScanning();
        }

        bool _chooseCameraConfig;

        /// <summary>Camera configs are known once the camera runs; switching inside the frame event is avoided.</summary>
        void OnFirstCameraFrame(ARCameraFrameEventArgs _)
        {
            cameraManager.frameReceived -= OnFirstCameraFrame;
            _chooseCameraConfig = true;
        }

        void OnDestroy()
        {
            StopSync();
            if (cameraManager != null) cameraManager.frameReceived -= OnFirstCameraFrame;
        }

        // ── phases ─────────────────────────────────────────────────────────────

        void EnterScanning()
        {
            ClearMap(keepArea: false);
            StopSync();
            _phase = Phase.Scanning;
            scanner.Interval = _scanInterval;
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
                _sync.RewardReceived += OnReward;
            }
            Vibrate();
            EnterChoosing();
        }

        /// <summary>After a scan the player picks: map on the QR code (like a camera filter) or on a table they choose.</summary>
        void EnterChoosing()
        {
            _phase = Phase.Choosing;
            scanner.enabled = false;
            hands.enabled = false;
            SetPlanesVisible(false);
            _reticle.SetActive(false);
            ui.SetMode(scanning: false, playing: false, result: false);
            ui.ShowPlaceChoice(true);
            ui.SetTitle(_area.displayName, SyncStatus());
            ui.SetHint("Chọn nơi hiện map");
        }

        /// <summary>Keeps reading the code while the player slides the device a little, until its 3D position is known.</summary>
        void EnterLocating()
        {
            _phase = Phase.Locating;
            _triangulator.Clear();
            _locateStarted = Time.time;
            scanner.Interval = 0.1f;
            scanner.enabled = true;
            hands.enabled = false;
            SetPlanesVisible(false);
            _reticle.SetActive(false);
            ui.SetMode(scanning: true, playing: false, result: false);
            ui.ShowLocating(true);
            ui.SetTitle(_area.displayName, SyncStatus());
            ui.SetHint("Giữ mã QR trong khung và trượt nhẹ máy sang ngang");
        }

        void OnSighted(ArQrPayload payload, QrSighting sighting)
        {
            if (_phase != Phase.Locating || _placingOnQr || _area == null || payload.AreaId != _area.id) return;
            _triangulator.Add(sighting);
            if (_triangulator.TrySolve(out var qr)) PlaceOnQr(qr);
        }

        void UpdateLocating()
        {
            ui.SetLocatingProgress(Mathf.Clamp01(_triangulator.SpreadDegrees / _triangulator.MinSpreadDegrees),
                _triangulator.Count == 0
                    ? "Chưa thấy mã QR, hướng camera vào mã"
                    : $"Đã thấy mã {_triangulator.Count} lần · góc nhìn {_triangulator.SpreadDegrees:0.0}°/{_triangulator.MinSpreadDegrees:0}°");
            if (_placingOnQr || Time.time - _locateStarted < locateTimeout) return;
            _placeMode = PlaceMode.Table;
            EnterPlacing();
            ui.SetHint("Chưa định vị được mã QR, hãy chạm lên mặt bàn để đặt map");
        }

        async void PlaceOnQr(QrLocation qr)
        {
            _placingOnQr = true;
            scanner.enabled = false;
            scanner.Interval = _scanInterval;
            Vibrate();
            float longest = Mathf.Max(_area.walkableSize.x, _area.walkableSize.y, 1f);
            float size = Mathf.Clamp(qr.Width * qrMapScale, 0.1f, tableSize);
            float depth = _area.walkableSize.y * size / longest;
            var pose = QrTriangulator.MapPose(qr, arCamera.transform.position, depth);
            Debug.Log($"[AR] QR located: centre {qr.Centre}, width {qr.Width * 100f:0.0} cm, rms {_triangulator.LastRms * 1000f:0.0} mm, " +
                      $"{_triangulator.Count} sightings, spread {_triangulator.SpreadDegrees:0.0} deg; map {size * 100f:0} cm");
            Transform root = await CreateFreeAnchor(pose);
            _placingOnQr = false;
            if (_phase != Phase.Locating)
            {
                // the player left this step while the anchor was being made
                var stray = root.GetComponentInParent<ARAnchor>();
                Destroy(stray != null ? stray.gameObject : root.gameObject);
                return;
            }
            ui.ShowLocating(false);
            BuildMap(root, size);
        }

        /// <summary>Anchor at a free pose (there is no AR plane on a monitor); plain transform if ARCore refuses.</summary>
        async Awaitable<Transform> CreateFreeAnchor(Pose pose)
        {
            ARAnchor anchor = null;
            if (anchorManager != null && anchorManager.enabled && anchorManager.subsystem != null)
            {
                try
                {
                    var result = await anchorManager.TryAddAnchorAsync(pose);
                    if (result.status.IsSuccess()) anchor = result.value;
                }
                catch (System.Exception e) { Debug.LogWarning("[AR] free anchor not added: " + e.Message); }
            }
            var root = new GameObject("AR Area Root").transform;
            if (anchor != null) root.SetParent(anchor.transform, false);
            root.SetPositionAndRotation(pose.position, pose.rotation);
            return root;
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
            scanner.Interval = _scanInterval;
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
            BuildMap(CreateAnchor(new Pose(pose.position, rotation), plane), tableSize);
        }

        /// <summary>The area's mini map, chibi and trash under <paramref name="root"/>, <paramref name="longSide"/> metres long.</summary>
        void BuildMap(Transform root, float longSide)
        {
            _anchor = root;
            float longest = Mathf.Max(_area.walkableSize.x, _area.walkableSize.y, 1f);
            _baseScale = longSide / longest;
            _zoom = 1f;
            _view = new GameObject("AR View").transform;
            _view.SetParent(_anchor, false);
            _yaw = 0f;
            _tilt = StartTilt();
            ApplyView();
            _mapRoot = new GameObject(_area.displayName).transform;
            _mapRoot.SetParent(_view, false);
            _mapRoot.localScale = Vector3.one * _baseScale;
            var map = Instantiate(_area.prefab, _mapRoot, false);

            float chibiHeight = Mathf.Max(2.5f, longest / 18f);
            _reach = Mathf.Max(cleanReach, chibiHeight * 1.6f);
            var half = _area.walkableSize * 0.5f;
            var walkable = new Rect(-half.x, -half.y, _area.walkableSize.x, _area.walkableSize.y);

            // Where the chibi can really go on this map (before the chibi and trash add renderers/colliders).
            _walk = ArWalkGrid.Build(_mapRoot, map.GetComponentsInChildren<Collider>(), walkable,
                Mathf.Max(0.5f, chibiHeight * 0.3f), chibiHeight, _area.janitorStart);
            bool useGrid = _walk.ReachableCount >= 4;
            Debug.Log($"[AR] walk grid {_area.id}: {_walk.FloorCount} floor cells, {_walk.ReachableCount} reachable, " +
                      $"cell {_walk.Cell:0.00} m{(useGrid ? "" : " (too small, ignored)")}");

            _chibi = ChibiJanitor.Create(_mapRoot, chibiHeight, primitiveMaterial);
            _chibi.transform.localPosition = useGrid ? _walk.Start : _area.janitorStart;
            _chibi.Speed = Mathf.Max(6f, longest / 7f);
            _chibi.Walkable = walkable;
            if (useGrid) _chibi.CanStand = _walk.CanStand;

            _removedByPc = 0;
            var taken = new List<Vector3>();
            float spacing = chibiHeight * trashSize * 1.1f;   // just enough that two trash models do not overlap
            int moved = 0;
            foreach (var point in _area.trash)
            {
                if (_sync != null && _sync.Hidden.Contains(point.id))
                {
                    _removedByPc++;
                    continue;
                }
                // Trash outside the reachable floor (outside the building, on a wall, under a desk) moves to the nearest
                // reachable spot; it keeps its id, so the PC sync still matches.
                Vector3 position = new Vector3(point.localPosition.x, 0f, point.localPosition.z);
                if (useGrid && (!_walk.CanStand(position) || !FarFrom(position, taken, spacing)))
                {
                    position = _walk.Nearest(position, taken, spacing);
                    moved++;
                }
                taken.Add(position);
                _trash.Add(ArTrash.Create(_mapRoot, point, position, point.visual != null ? point.visual : catalog.defaultTrashVisual,
                    chibiHeight * trashSize, primitiveMaterial, zoneMaterial, _reach));
            }
            if (moved > 0) Debug.Log($"[AR] {moved} trash spots moved onto the reachable floor of {_area.id}");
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
            _resultText = text;
            string reward;
            if (_sync == null) reward = "Mã QR này không kèm ca trực: hãy bật đồng bộ (Docker) trên PC để nhận thưởng";
            else if (_cleared == 0) reward = "Không có rác nào được dọn trên điện thoại nên không có thưởng";
            else
            {
                // the PC pays (one reward per day) and answers on the reward topic; queued if the link is down right now
                _sync.ReportDone(_cleared, seconds, _gestureCleans, _buttonCleans);
                reward = _sync.Connected ? "Đang gửi kết quả về game PC để nhận thưởng..." : "Chưa kết nối được PC, sẽ gửi kết quả khi kết nối lại...";
            }
            ui.ShowResult(_resultText + "\n\n" + reward);
            ui.SetHint("Quay lại game trên máy tính và tiếp tục ca trực");
        }

        void OnReward(ArSyncReward reward)
        {
            if (_phase != Phase.Result || _resultText == null || _area == null || reward.area != _area.id) return;
            string line = reward.granted
                ? $"Đã nhận ${reward.amount:N0} trong game PC!"
                : "Hôm nay đã nhận thưởng minigame AR rồi, mai quay lại nhé";
            ui.ShowResult(_resultText + "\n\n" + line);
            if (reward.granted) Vibrate(200);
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
            _walk = null;
            _view = null;
            _mapRoot = null;
            _chibi = null;
            _trash.Clear();
            if (!keepArea) _area = null;
            ui.SetProgress(0f);
        }

        // ── per frame ──────────────────────────────────────────────────────────

        void Update()
        {
            if (_chooseCameraConfig)
            {
                _chooseCameraConfig = false;
                Debug.Log(ArCameraTuning.ChooseCameraConfiguration(cameraManager, FindFirstObjectByType<ARSession>()));
            }
            _sync?.Pump();
            switch (_phase)
            {
                case Phase.Placing: UpdatePlacing(); break;
                case Phase.Locating: UpdateLocating(); break;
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
            UpdateView(dt);
            var (right, forward) = TableAxes(arCamera.transform, _mapRoot.up);
            if (!cleaning) _chibi.Move(right * stick.x + forward * stick.y, dt);
            else _chibi.Move(Vector3.zero, dt);
            _chibi.PlayClean(cleaning, dt);

            ArTrash target = Nearest();
            foreach (var trash in _trash) trash.SetTargeted(trash == target);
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

        static bool FarFrom(Vector3 p, List<Vector3> taken, float spacing)
        {
            foreach (var t in taken)
                if (new Vector2(p.x - t.x, p.z - t.z).sqrMagnitude < spacing * spacing) return false;
            return true;
        }

        ArTrash Nearest()
        {
            ArTrash best = null;
            float bestDistance = _reach;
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

        float StartTilt() => _placeMode == PlaceMode.OnQr ? qrStartTilt : 0f;

        /// <summary>
        /// Tilt first (about the placement's own right axis, so it always lifts the far edge towards the player who placed
        /// the map), then yaw about the map's own up axis, both around the map centre.
        /// </summary>
        void ApplyView()
        {
            if (_view == null) return;
            _tilt = Mathf.Clamp(_tilt, 0f, maxTilt);
            _yaw = Mathf.Repeat(_yaw, 360f);
            _view.localRotation = Quaternion.AngleAxis(-_tilt, Vector3.right) * Quaternion.AngleAxis(_yaw, Vector3.up);
        }

        void UpdateView(float dt)
        {
            float yaw = (ui.RotateRight.Held ? 1f : 0f) - (ui.RotateLeft.Held ? 1f : 0f);
            float tilt = (ui.TiltUp.Held ? 1f : 0f) - (ui.TiltDown.Held ? 1f : 0f);
            if (yaw == 0f && tilt == 0f) return;
            _yaw += yaw * rotateSpeed * dt;
            _tilt += tilt * tiltSpeed * dt;
            ApplyView();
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
                _twisting = false;
                return;
            }
            float distance = Vector2.Distance(a, b);
            if (_lastPinchDistance > 0f) SetZoom(_zoom * distance / _lastPinchDistance);
            _lastPinchDistance = distance;
            // twist: turning the two fingers anticlockwise on screen turns the map anticlockwise seen from above
            float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            if (_twisting)
            {
                _yaw -= Mathf.DeltaAngle(_lastTwistAngle, angle);
                ApplyView();
            }
            _lastTwistAngle = angle;
            _twisting = true;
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
