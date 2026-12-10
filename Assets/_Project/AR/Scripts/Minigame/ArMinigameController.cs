using System.Collections.Generic;
using NightShiftJanitor.AR.Gestures;
using NightShiftJanitor.AR.Sync;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// AR exorcism minigame.
    /// Stand-alone AR app (PC game): 1. Scan the QR code shown by the PC game. 2. Put the area's mini map on the code or
    /// on a table. 3. Play. 4. Result, reported to the PC through the Docker broker (ArPhoneSync) for the reward.
    /// Inside the mobile game (<see cref="ArLaunch.Embedded"/>): the code was found in the game on this very screen, so a
    /// virtual copy of it is hidden on a real surface of the room; the player looks for it with the camera and the map
    /// grows out of it when it is held in the frame. The result goes straight back to the game.
    /// Play: the game's janitor walks the map (joystick or pinch-and-drag) with a flashlight (open hand or ĐÈN button)
    /// and banishes the game's monsters (hold a fist or TRỪ TÀ): Smilly only shows in the light, Snatcher only moves in
    /// the dark, Marce runs away. A monster that catches the janitor costs one of his three nerves.
    /// </summary>
    public sealed class ArMinigameController : MonoBehaviour
    {
        enum Phase { Scanning, Choosing, Locating, Placing, Hunting, Playing, Result }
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

        [Header("Game models")]
        [Tooltip("The game's janitor (CHR_MainChar); empty = primitive chibi.")]
        [SerializeField] GameObject janitorModel;
        [SerializeField] ArMonsterLook smilly = new ArMonsterLook();
        [SerializeField] ArMonsterLook snatcher = new ArMonsterLook { heightScale = 1.15f };
        [SerializeField] ArMonsterLook marce = new ArMonsterLook { heightScale = 1.1f };

        [Header("Mini map")]
        [Tooltip("Size of the area's longer side on the table, in metres. Tab S11 shows ~0.55 x 0.34 m of table at 45 cm, " +
                 "so 0.28 m keeps the whole map in view with room around it.")]
        [SerializeField, Range(0.1f, 2f)] float tableSize = 0.28f;
        [SerializeField, Range(0.05f, 1f)] float minZoom = 0.15f;
        [SerializeField, Range(1f, 5f)] float maxZoom = 3f;
        [Header("Exorcism")]
        [Tooltip("Banishing reach, in map metres (at least 1.6 x the janitor's height on large maps).")]
        [SerializeField] float cleanReach = 4f;
        [Tooltip("Seconds of holding to banish a monster.")]
        [SerializeField] float cleanSeconds = 1.2f;
        [SerializeField, Range(1, 5)] int nerves = 3;
        [Header("Map on the QR code")]
        [Tooltip("Map long side as a multiple of the QR code's width (finder to finder), clamped to tableSize.")]
        [SerializeField, Range(0.5f, 6f)] float qrMapScale = 2.5f;
        [Tooltip("Seconds of locating before falling back to placing on a table.")]
        [SerializeField, Min(3f)] float locateTimeout = 12f;
        [Header("Hidden code (mobile game)")]
        [Tooltip("Side of the virtual code hidden in the room, metres.")]
        [SerializeField, Range(0.08f, 0.4f)] float hiddenQrSize = 0.16f;
        [Tooltip("Seconds the code must stay in the frame to count as scanned.")]
        [SerializeField, Range(0.2f, 3f)] float hiddenScanSeconds = 0.8f;
        [Tooltip("Seconds to wait for a real surface before the code floats in the air instead.")]
        [SerializeField, Range(3f, 30f)] float surfaceWaitSeconds = 10f;
        [Header("View")]
        [Tooltip("Degrees per second while a rotate button is held.")]
        [SerializeField] float rotateSpeed = 90f;
        [SerializeField] float tiltSpeed = 45f;
        [Tooltip("Largest tilt of the map towards the viewer, in degrees.")]
        [SerializeField, Range(0f, 80f)] float maxTilt = 65f;
        [Tooltip("Starting tilt on the QR code: the map stands at the monitor's height, so it is turned towards the player.")]
        [SerializeField, Range(0f, 80f)] float qrStartTilt = 35f;
        [Tooltip("Transparent material for the soft floor discs and the flashlight beam (Materials/ArZone.mat).")]
        [SerializeField] Material zoneMaterial;

        /// <summary>The AR rig is moved this far below the game world when it runs inside the mobile game, out of reach
        /// of the AR camera (50 m far plane) and of the game's lights.</summary>
        static readonly Vector3 EmbeddedOrigin = new Vector3(0f, -2000f, 0f);

        Phase _phase;
        ArAreaDefinition _area;
        float _reach;
        ArWalkGrid _walk;
        Transform _anchor;      // pose on the table
        Transform _view;        // yaw / tilt of the map around its centre
        Transform _mapRoot;     // scaled real-scale map
        ChibiJanitor _chibi;
        ArFlashlight _light;
        readonly List<ArMonster> _monsters = new List<ArMonster>();
        readonly List<ARRaycastHit> _hits = new List<ARRaycastHit>();
        float _zoom = 1f;
        float _yaw;
        float _tilt;
        float _lastTwistAngle;
        bool _twisting;
        float _baseScale = 0.01f;
        float _startTime;
        int _banished;
        int _nervesLeft;
        bool _handsOn = true;
        bool _showLandmarks;
        float _lastPinchDistance;
        Pose _pendingPose;
        TrackableId _pendingPlane;
        bool _poseValid;
        float _fps;
        GameObject _reticle;
        int _gestureBanishes;
        int _buttonBanishes;
        GestureClass _lastGesture = GestureClass.None;
        float _lightToggledAt;
        ArPhoneSync _sync;
        System.Func<string> _resultText;
        PlaceMode _placeMode = PlaceMode.Table;
        readonly QrTriangulator _triangulator = new QrTriangulator();
        float _locateStarted;
        float _scanInterval;
        bool _placingOnQr;
        // mobile game
        bool _embedded;
        ArVirtualQr _hiddenQr;
        float _huntStarted;
        float _huntScan;
        bool _qrWasOnScreen;
        bool _mapShown;
        Pose _mapPose;
        float _mapSize;
        ArMinigameOutcome _outcome;
        bool _closed;
        int _sleepTimeout;

        void Awake()
        {
            _embedded = ArLaunch.Embedded;
            _sleepTimeout = Screen.sleepTimeout;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            if (_embedded && arCamera != null)
            {
                var origin = arCamera.GetComponentInParent<XROrigin>();
                if (origin != null) origin.transform.position = EmbeddedOrigin;
            }
            if (ui == null) ui = new GameObject("AR UI", typeof(RectTransform)).AddComponent<ArMinigameUI>();
            ui.Build();
            ui.SetEmbedded(_embedded);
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
                if (_embedded) PlaceMapAt(_mapPose, _mapSize);
                else if (_placeMode == PlaceMode.OnQr) EnterLocating();
                else EnterPlacing();
            };
            ui.PlaceOnQr += () => { _placeMode = PlaceMode.OnQr; EnterLocating(); };
            ui.PlaceOnTable += () => { _placeMode = PlaceMode.Table; EnterPlacing(); };
            ui.Rescan += () => { if (_embedded) CloseEmbedded(); else EnterScanning(); };
            ui.PlayAgain += () => { if (_embedded) CloseEmbedded(); else EnterScanning(); };
            ui.ShowQrHere += ShowHiddenQrHere;
            ui.ToggleLight += () => _light?.Toggle();
            ui.ToggleHands += () => { _handsOn = !_handsOn; ApplyHandsEnabled(); };
            ui.ToggleDebug += () => _showLandmarks = !_showLandmarks;
            ui.SaveFrame += () =>
            {
                string path = hands.SaveDebugFrame();
                string file = path != null ? System.IO.Path.GetFileName(path) : null;
                ui.SetHint(file != null ? L("Đã lưu khung: " + file, "Frame saved: " + file) : L("Chưa có khung hình để lưu", "No frame to save yet"));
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
            if (_embedded) EnterHunting(); else EnterScanning();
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
            if (_hiddenQr != null) Destroy(_hiddenQr.gameObject);
            if (_reticle != null) Destroy(_reticle);
            if (_embedded) Screen.sleepTimeout = _sleepTimeout;
        }

        // ── phases (stand-alone app) ───────────────────────────────────────────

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
            ui.SetHint(L("Hướng camera vào mã QR nhiệm vụ AR trong game", "Point the camera at the AR task QR code in the game"));
        }

        void OnScanned(ArQrPayload payload)
        {
            if (_phase != Phase.Scanning) return;
            var area = catalog != null ? catalog.Find(payload.AreaId) : null;
            if (area == null || area.prefab == null)
            {
                string id = payload.AreaId;
                ui.SetHint(L($"Mã QR của khu \"{id}\" chưa có map AR trong bản app này", $"The QR code for area \"{id}\" has no AR map in this version of the app"));
                return;
            }
            _area = area;
            StopSync();
            if (ArPhoneSync.TryStart(payload, out _sync))
            {
                _sync.ShiftEnded += () => ui.SetHint(L("Ca trực trên máy tính đã kết thúc, kết quả không còn được đồng bộ",
                    "The shift on the PC has ended, results are no longer synced"));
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
            ui.SetTitle(AreaName, SyncStatus);
            ui.SetHint(L("Chọn nơi hiện map", "Choose where to show the map"));
        }

        /// <summary>Keeps reading the code while the player slides the device a little, until its 3D position is known.</summary>
        void EnterLocating()
        {
            _phase = Phase.Locating;
            _triangulator.Clear();
            _locateStarted = ArTime.Now;
            scanner.Interval = 0.1f;
            scanner.enabled = true;
            hands.enabled = false;
            SetPlanesVisible(false);
            _reticle.SetActive(false);
            ui.SetMode(scanning: true, playing: false, result: false);
            ui.ShowLocating(true);
            ui.SetTitle(AreaName, SyncStatus);
            ui.SetHint(L("Giữ mã QR trong khung và trượt nhẹ máy sang ngang", "Keep the QR code in frame and slowly slide the device sideways"));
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
                    ? ArText.T("Chưa thấy mã QR, hướng camera vào mã", "No QR code in sight, point the camera at it")
                    : ArText.T($"Đã thấy mã {_triangulator.Count} lần · góc nhìn {_triangulator.SpreadDegrees:0.0}°/{_triangulator.MinSpreadDegrees:0}°",
                        $"Code seen {_triangulator.Count} times · view angle {_triangulator.SpreadDegrees:0.0}°/{_triangulator.MinSpreadDegrees:0}°"));
            if (_placingOnQr || ArTime.Now - _locateStarted < locateTimeout) return;
            _placeMode = PlaceMode.Table;
            EnterPlacing();
            ui.SetHint(L("Chưa định vị được mã QR, hãy chạm lên mặt bàn để đặt map", "Couldn't locate the QR code, tap a table top to place the map"));
        }

        void PlaceOnQr(QrLocation qr)
        {
            _placingOnQr = true;
            scanner.enabled = false;
            scanner.Interval = _scanInterval;
            Vibrate();
            float size = Mathf.Clamp(qr.Width * qrMapScale, 0.1f, tableSize);
            Debug.Log($"[AR] QR located: centre {qr.Centre}, width {qr.Width * 100f:0.0} cm, rms {_triangulator.LastRms * 1000f:0.0} mm, " +
                      $"{_triangulator.Count} sightings, spread {_triangulator.SpreadDegrees:0.0} deg; map {size * 100f:0} cm");
            PlaceMapAt(MapPoseAt(qr, size), size, Phase.Locating);
        }

        Pose MapPoseAt(QrLocation qr, float size)
        {
            float longest = Mathf.Max(_area.walkableSize.x, _area.walkableSize.y, 1f);
            float depth = _area.walkableSize.y * size / longest;
            return QrTriangulator.MapPose(qr, arCamera.transform.position, depth);
        }

        /// <summary>Builds the map on a free anchor at <paramref name="pose"/>, unless the player left <paramref name="phase"/> meanwhile.</summary>
        async void PlaceMapAt(Pose pose, float size, Phase? phase = null)
        {
            Phase expected = phase ?? _phase;
            Transform root = await CreateFreeAnchor(pose);
            _placingOnQr = false;
            if (_phase != expected && phase != null)
            {
                // the player left this step while the anchor was being made
                var stray = root.GetComponentInParent<ARAnchor>();
                Destroy(stray != null ? stray.gameObject : root.gameObject);
                return;
            }
            ui.ShowLocating(false);
            ui.ShowHunt(false);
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

        string SyncStatus()
        {
            if (_embedded) return ArText.T("Nhiệm vụ AR", "AR task");
            if (_sync == null) return "Offline";
            if (_sync.Connected) return ArText.T($"Đồng bộ PC · ca {_sync.SessionId}", $"PC sync · shift {_sync.SessionId}");
            return _sync.LastError != null
                ? ArText.T($"Không kết nối được PC ({_sync.Server})", $"Can't reach the PC ({_sync.Server})")
                : ArText.T("Đang kết nối PC...", "Connecting to the PC...");
        }

        /// <summary>The area's name in the current language.</summary>
        string AreaName() => _area != null ? _area.DisplayName : "";

        /// <summary>A text that stays on screen: resolved again when the language changes.</summary>
        static System.Func<string> L(string vietnamese, string english) => () => ArText.T(vietnamese, english);

        void EnterPlacing()
        {
            _phase = Phase.Placing;
            scanner.enabled = false;
            scanner.Interval = _scanInterval;
            hands.enabled = false;
            SetPlanesVisible(true);
            ui.SetMode(scanning: false, playing: false, result: false);
            ui.SetTitle(AreaName, SyncStatus);
            ui.SetHint(L("Đưa camera quét mặt bàn, rồi chạm vào màn hình để đặt map", "Sweep the camera over a table, then tap the screen to place the map"));
        }

        void Place(Pose pose, TrackableId plane)
        {
            // the map's +Z points away from the player
            var rotation = Quaternion.identity;
            Vector3 forward = Vector3.ProjectOnPlane(arCamera.transform.forward + arCamera.transform.up, Vector3.up);
            if (forward.sqrMagnitude > 1e-4f) rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            BuildMap(CreateAnchor(new Pose(pose.position, rotation), plane), tableSize);
        }

        // ── hidden code (mobile game) ──────────────────────────────────────────

        void EnterHunting()
        {
            _phase = Phase.Hunting;
            scanner.enabled = false;
            hands.enabled = false;
            _reticle.SetActive(false);
            var request = ArLaunch.Pending;
            _area = catalog != null && request != null ? catalog.Find(request.AreaId) : null;
            if (_area == null || _area.prefab == null)
            {
                string id = request?.AreaId;
                Fail(new ArPhrase($"khu \"{id}\" chưa có map AR", $"area \"{id}\" has no AR map"));
                return;
            }
            if (planeManager != null) planeManager.requestedDetectionMode = PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;
            SetPlanesVisible(false);
            _huntStarted = ArTime.Now;
            _huntScan = 0f;
            _qrWasOnScreen = false;
            ui.SetMode(scanning: true, playing: false, result: false);
            ui.ShowHunt(true);
            ui.SetTitle(AreaName, L("Nhiệm vụ AR", "AR task"));
            ui.SetHint(L("Mã QR vừa tìm thấy đã trốn vào căn phòng của bạn. Lia camera chậm quanh phòng để tìm nó.",
                "The QR code you just found has hidden somewhere in your room. Pan the camera slowly around the room to find it."));
        }

        void UpdateHunting()
        {
            if (ARSession.state == ARSessionState.Unsupported)
            {
                Fail(new ArPhrase("máy này không hỗ trợ ARCore", "this device does not support ARCore"));
                return;
            }
            float dt = ArTime.Delta;
            if (_hiddenQr == null)
            {
                float waited = ArTime.Now - _huntStarted;
                ui.SetHuntProgress(0f, ARSession.state < ARSessionState.SessionTracking
                    ? ArText.T("Đang mở camera AR...", "Opening the AR camera...")
                    : ArText.T("Lia camera quanh phòng: sàn, mặt bàn, bức tường...", "Pan the camera around the room: floor, tables, walls..."));
                ui.SetFinderArrow(false, 0f);
                if (ARSession.state < ARSessionState.SessionTracking) return;
                if (waited > 2.5f && TryPickSurface(waited > 6f, out var pose, out bool wall)) HideQr(pose, true, wall);
                else if (waited > surfaceWaitSeconds) HideQrInTheAir();
                return;
            }

            Transform cam = arCamera.transform;
            Vector3 toQr = _hiddenQr.transform.position - cam.position;
            float distance = toQr.magnitude;
            Vector3 viewport = arCamera.WorldToViewportPoint(_hiddenQr.transform.position);
            bool inFront = viewport.z > 0f;
            bool onScreen = inFront && viewport.x > 0f && viewport.x < 1f && viewport.y > 0f && viewport.y < 1f;
            bool centred = inFront && Mathf.Abs(viewport.x - 0.5f) < 0.22f && Mathf.Abs(viewport.y - 0.5f) < 0.26f;
            bool facing = Vector3.Dot(_hiddenQr.Normal, -toQr.normalized) > 0.3f;
            bool close = distance < Mathf.Max(1.2f, _hiddenQr.Size * 14f);
            if (onScreen && !_qrWasOnScreen) Vibrate(30);
            _qrWasOnScreen = onScreen;

            if (centred && facing && close) _huntScan += dt / hiddenScanSeconds;
            else _huntScan = Mathf.Max(0f, _huntScan - dt / hiddenScanSeconds * 0.5f);

            if (!onScreen)
            {
                Vector2 v = new Vector2(viewport.x - 0.5f, viewport.y - 0.5f);
                if (!inFront) v = -v;
                ui.SetFinderArrow(true, Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg);
            }
            else ui.SetFinderArrow(false, 0f);

            string text = !onScreen ? ArText.T("Mã đang trốn đâu đó quanh bạn... đi theo mũi tên", "The code is hiding somewhere around you... follow the arrow")
                : !close ? ArText.T("Thấy rồi! Lại gần mã hơn", "There it is! Get closer to the code")
                : !facing ? ArText.T("Nhìn thẳng vào mặt mã", "Face the code head-on")
                : !centred ? ArText.T("Đưa mã vào giữa khung", "Put the code in the middle of the frame")
                : ArText.T("Đang quét...", "Scanning...");
            ui.SetHuntProgress(_huntScan, text);
            if (_huntScan >= 1f) FoundHiddenQr();
        }

        /// <summary>A detected surface for the code, preferring one outside the current view (behind or beside the player)
        /// and walls, 0.6-3.5 m away. With <paramref name="anyDirection"/> a surface in view is fine too.</summary>
        bool TryPickSurface(bool anyDirection, out Pose pose, out bool wall)
        {
            pose = default;
            wall = false;
            if (planeManager == null) return false;
            Transform cam = arCamera.transform;
            Vector3 look = Vector3.ProjectOnPlane(cam.forward, Vector3.up);
            float bestScore = float.MinValue;
            foreach (var plane in planeManager.trackables)
            {
                if (plane.trackingState != TrackingState.Tracking || plane.subsumedBy != null) continue;
                if (plane.size.x * plane.size.y < 0.06f) continue;
                Vector3 centre = plane.center;
                Vector3 to = centre - cam.position;
                float distance = to.magnitude;
                if (distance < 0.6f || distance > 3.5f) continue;
                float angle = Vector3.Angle(look, Vector3.ProjectOnPlane(to, Vector3.up));
                if (!anyDirection && angle < 60f) continue;
                bool vertical = Mathf.Abs(Vector3.Dot(plane.normal, Vector3.up)) < 0.3f;
                float score = angle / 180f + (vertical ? 0.35f : 0f) + (distance > 0.9f && distance < 2.8f ? 0.3f : 0f) + Random.value * 0.25f;
                if (score <= bestScore) continue;
                bestScore = score;
                wall = vertical;
                Vector3 position = centre;
                if (vertical) position.y = Mathf.Clamp(position.y, cam.position.y - 0.6f, cam.position.y + 0.3f);
                Vector3 normal = Vector3.Dot(plane.normal, cam.position - centre) < 0f ? -plane.normal : plane.normal;
                pose = ArVirtualQr.Facing(position, normal, cam.position);
            }
            return bestScore > float.MinValue;
        }

        /// <summary>No surface found (dark or bare room): the code floats behind or beside the player.</summary>
        void HideQrInTheAir()
        {
            Transform cam = arCamera.transform;
            Vector3 look = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            if (look.sqrMagnitude < 1e-4f) look = Vector3.forward;
            float turn = Random.Range(100f, 170f) * (Random.value < 0.5f ? -1f : 1f);
            Vector3 dir = Quaternion.AngleAxis(turn, Vector3.up) * look;
            Vector3 position = cam.position + dir * 1.4f + Vector3.down * 0.15f;
            HideQr(ArVirtualQr.Facing(position, -dir, cam.position), false, false);
        }

        /// <summary>"Hiện mã trước mặt": the code comes to the player (no room to turn around).</summary>
        void ShowHiddenQrHere()
        {
            if (_phase != Phase.Hunting) return;
            Transform cam = arCamera.transform;
            Vector3 look = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            if (look.sqrMagnitude < 1e-4f) look = Vector3.forward;
            Vector3 position = cam.position + look * 0.6f + Vector3.down * 0.1f;
            if (_hiddenQr != null) Destroy(_hiddenQr.gameObject);
            HideQr(ArVirtualQr.Facing(position, -look, cam.position), false, false);
        }

        void HideQr(Pose pose, bool onSurface, bool wall)
        {
            string payload = new ArQrPayload(_area.id).ToString();
            _hiddenQr = ArVirtualQr.Create(payload, pose, hiddenQrSize, onSurface, primitiveMaterial, zoneMaterial);
            _huntScan = 0f;
            SetPlanesVisible(false);
            Debug.Log($"[AR] hidden code for {_area.id} {(onSurface ? wall ? "on a wall" : "on a floor/table" : "in the air")} at " +
                      $"{Vector3.Distance(pose.position, arCamera.transform.position):0.00} m");
        }

        void FoundHiddenQr()
        {
            Vibrate(120);
            _hiddenQr.MarkFound();
            ui.SetFinderArrow(false, 0f);
            float size = tableSize;
            _mapSize = size;
            _mapPose = MapPoseAt(_hiddenQr.Location(), size);
            _phase = Phase.Locating;   // waiting for the anchor
            PlaceMapAt(_mapPose, size, Phase.Locating);
        }

        // ── map ────────────────────────────────────────────────────────────────

        /// <summary>The area's mini map, janitor and monsters under <paramref name="root"/>, <paramref name="longSide"/> metres long.</summary>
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

            float janitorHeight = Mathf.Max(2.5f, longest / 18f);
            _reach = Mathf.Max(cleanReach, janitorHeight * 1.6f);
            var half = _area.walkableSize * 0.5f;
            var walkable = new Rect(-half.x, -half.y, _area.walkableSize.x, _area.walkableSize.y);

            // Where the janitor can really go on this map (before the characters add renderers).
            _walk = ArWalkGrid.Build(_mapRoot, map.GetComponentsInChildren<Collider>(), walkable,
                Mathf.Max(0.5f, janitorHeight * 0.3f), janitorHeight, _area.janitorStart);
            bool useGrid = _walk.ReachableCount >= 4;
            Debug.Log($"[AR] walk grid {_area.id}: {_walk.FloorCount} floor cells, {_walk.ReachableCount} reachable, " +
                      $"cell {_walk.Cell:0.00} m{(useGrid ? "" : " (too small, ignored)")}");

            _chibi = ChibiJanitor.Create(_mapRoot, janitorHeight, primitiveMaterial, janitorModel);
            _chibi.transform.localPosition = useGrid ? _walk.Start : _area.janitorStart;
            _chibi.Speed = Mathf.Max(6f, longest / 7f);
            _chibi.Walkable = walkable;
            if (useGrid) _chibi.CanStand = _walk.CanStand;
            _light = ArFlashlight.Create(_chibi.transform, janitorHeight, _reach * 3f, zoneMaterial, primitiveMaterial);

            SpawnMonsters(janitorHeight, useGrid, walkable);
            _banished = 0;
            _nervesLeft = nerves;
            _gestureBanishes = _buttonBanishes = 0;
            _startTime = ArTime.Now;
            _phase = Phase.Playing;
            _reticle.SetActive(false);
            SetPlanesVisible(false);
            ApplyHandsEnabled();
            ui.SetMode(scanning: false, playing: true, result: false);
            if (_embedded && !_mapShown)
            {
                _mapShown = true;
                ArLaunch.NotifyMapShown();
            }
        }

        /// <summary>
        /// One monster of each kind, on spots of the area (its trash spots from the PC game, moved onto the reachable floor),
        /// as far from the janitor and from each other as possible: Snatcher farthest, then Smilly, then Marce.
        /// </summary>
        void SpawnMonsters(float janitorHeight, bool useGrid, Rect walkable)
        {
            var candidates = new List<Vector3>();
            foreach (var point in _area.trash)
            {
                var p = new Vector3(point.localPosition.x, 0f, point.localPosition.z);
                if (useGrid && !_walk.CanStand(p)) p = _walk.Nearest(p, candidates, janitorHeight);
                candidates.Add(p);
            }
            if (candidates.Count == 0) candidates.Add(_chibi.transform.localPosition + new Vector3(janitorHeight * 3f, 0f, janitorHeight * 3f));

            var taken = new List<Vector3> { _chibi.transform.localPosition };
            ArMonsterKind[] order = { ArMonsterKind.Snatcher, ArMonsterKind.Smilly, ArMonsterKind.Marce };
            float speed = _chibi.Speed;
            foreach (var kind in order)
            {
                Vector3 best = candidates[0];
                float bestDistance = -1f;
                foreach (var c in candidates)
                {
                    float nearest = float.MaxValue;
                    foreach (var t in taken) nearest = Mathf.Min(nearest, new Vector2(c.x - t.x, c.z - t.z).magnitude);
                    if (nearest > bestDistance) { bestDistance = nearest; best = c; }
                }
                taken.Add(best);
                var look = kind == ArMonsterKind.Smilly ? smilly : kind == ArMonsterKind.Snatcher ? snatcher : marce;
                float monsterSpeed = kind == ArMonsterKind.Snatcher ? speed * 0.45f : kind == ArMonsterKind.Marce ? speed * 0.7f : speed * 0.5f;
                _monsters.Add(ArMonster.Create(_mapRoot, kind, look, best, janitorHeight * (look != null ? look.heightScale : 1f),
                    monsterSpeed, walkable, useGrid ? _walk.CanStand : null, primitiveMaterial, zoneMaterial, _reach));
            }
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

        // ── result ─────────────────────────────────────────────────────────────

        void Finish(bool won)
        {
            _phase = Phase.Result;
            hands.enabled = false;
            ui.SetLandmarks(false, null);
            float seconds = ArTime.Now - _startTime;
            int banished = _banished, total = _monsters.Count, byGesture = _gestureBanishes, byButton = _buttonBanishes;
            var area = _area;
            System.Func<string> text = () =>
            {
                string name = area.DisplayName;
                return won
                    ? ArText.T($"Đã trừ tà {name}!\n\n{banished} con quái trong {seconds:0} giây\n" +
                               $"Bằng cử chỉ tay: {byGesture} · bằng nút: {byButton}",
                               $"{name} exorcised!\n\n{banished} monsters in {seconds:0} seconds\n" +
                               $"By hand gesture: {byGesture} · by button: {byButton}")
                    : ArText.T($"Lao công đã hoảng loạn bỏ chạy...\n\nTrừ được {banished}/{total} con quái ở {name}",
                               $"The janitor panicked and fled...\n\nBanished {banished}/{total} monsters in {name}");
            };
            _resultText = text;

            if (_embedded)
            {
                _outcome = Outcome(won, seconds);
                ui.ShowResult(() => text() + (won
                    ? "\n\n" + ArText.T("Phần thưởng được cộng khi quay lại game.", "The reward is paid when you return to the game.")
                    : "\n\n" + ArText.T("Mã QR của ca này đã dùng.", "This shift's QR code is used up.")));
                ui.SetHint(L("Quay lại ca trực", "Back to your shift"));
                return;
            }

            System.Func<string> reward;
            if (_sync == null) reward = L("Mã QR này không kèm ca trực: hãy bật đồng bộ (Docker) trên PC để nhận thưởng",
                "This QR code has no shift attached: turn on sync (Docker) on the PC to get the reward");
            else if (!won) reward = L("Chưa trừ hết quái nên không có thưởng", "Not every monster was banished, so no reward");
            else
            {
                // the PC pays (one reward per day) and answers on the reward topic; queued if the link is down right now
                _sync.ReportDone(_banished, seconds, _gestureBanishes, _buttonBanishes);
                reward = _sync.Connected
                    ? L("Đang gửi kết quả về game PC để nhận thưởng...", "Sending the result to the PC game for your reward...")
                    : L("Chưa kết nối được PC, sẽ gửi kết quả khi kết nối lại...", "Can't reach the PC yet, the result will be sent once it reconnects...");
            }
            ui.ShowResult(() => text() + "\n\n" + reward());
            ui.SetHint(L("Quay lại game trên máy tính và tiếp tục ca trực", "Go back to the game on the PC and carry on with your shift"));
        }

        ArMinigameOutcome Outcome(bool won, float seconds) => new ArMinigameOutcome
        {
            Started = _mapShown,
            Won = won,
            Banished = _banished,
            Total = _monsters.Count,
            Seconds = seconds,
            ByGesture = _gestureBanishes,
            ByButton = _buttonBanishes,
        };

        void OnReward(ArSyncReward reward)
        {
            if (_phase != Phase.Result || _resultText == null || _area == null || reward.area != _area.id) return;
            var text = _resultText;
            bool granted = reward.granted;
            string amount = $"{reward.amount:N0}";
            ui.ShowResult(() => text() + "\n\n" + (granted
                ? ArText.T($"Đã nhận ${amount} trong game PC!", $"Received ${amount} in the PC game!")
                : ArText.T("Hôm nay đã nhận thưởng minigame AR rồi, mai quay lại nhé", "Today's AR minigame reward is already claimed, come back tomorrow")));
            if (reward.granted) Vibrate(200);
        }

        /// <summary>AR cannot run here (mobile game): say why; the code is not used up.</summary>
        void Fail(ArPhrase reason)
        {
            _phase = Phase.Result;
            hands.enabled = false;
            _outcome = new ArMinigameOutcome { Started = _mapShown, Failure = reason };
            ui.ShowHunt(false);
            ui.ShowResult(() => ArText.T("Không mở được nhiệm vụ AR", "Could not open the AR task") + "\n\n" + reason.Text);
            ui.SetHint("");
        }

        /// <summary>Back to the mobile game (result button, or Thoát at any time).</summary>
        void CloseEmbedded()
        {
            if (_closed) return;
            _closed = true;
            hands.enabled = false;
            var outcome = _outcome ?? Outcome(false, _mapShown ? ArTime.Now - _startTime : 0f);
            ArLaunch.Close(outcome);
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
            _light = null;
            _monsters.Clear();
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
                case Phase.Locating: if (!_embedded) UpdateLocating(); break;
                case Phase.Hunting: UpdateHunting(); break;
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
            float dt = ArTime.Delta;
            Vector2 stick = ui.Joystick.Value;
            bool gestureBanish = false;
            if (hands.enabled)
            {
                var state = hands.State;
                if (stick.sqrMagnitude < 0.01f) stick = state.Move;
                gestureBanish = state.CleanHeld;
                // showing an open hand switches the flashlight on or off
                if (state.Stable == GestureClass.Open && _lastGesture != GestureClass.Open && ArTime.Now - _lightToggledAt > 0.6f)
                {
                    _light.Toggle();
                    _lightToggledAt = ArTime.Now;
                }
                _lastGesture = state.Stable;
                ui.SetGesture(GestureText(state) + $"\n{hands.InferenceMilliseconds:0} ms", hands.LastProbabilities);
                ui.SetLandmarks(hands.HandVisible, hands.SmoothedLandmarks);
            }
            _fps = Mathf.Lerp(_fps <= 0f ? 30f : _fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
            ui.SetDebug(_showLandmarks, $"{hands.DebugLine}\n{hands.InferenceMilliseconds:0} {ArText.T("ms/lượt", "ms/pass")} · {_fps:0} FPS");
            bool buttonBanish = ui.CleanButton.Held;
            bool banishing = gestureBanish || buttonBanish;

            // screen-relative movement on the table
            UpdateView(dt);
            var (right, forward) = TableAxes(arCamera.transform, _mapRoot.up);
            _chibi.Move(banishing ? Vector3.zero : right * stick.x + forward * stick.y, dt);
            _chibi.PlayClean(banishing, dt);
            _light.Tick(dt);
            ui.SetLight(_light.On, _light.Battery);

            Vector3 janitor = _chibi.transform.localPosition;
            float catchDistance = _chibi.Height * 0.55f;
            float fleeDistance = _reach * 2.5f;
            ArMonster target = null;
            float targetDistance = _reach;
            bool hiddenSmilly = false;
            foreach (var monster in _monsters)
            {
                if (monster.Banished) continue;
                bool lit = _light.Lights(monster.transform.localPosition, _mapRoot);
                if (monster.Tick(dt, janitor, lit, catchDistance, fleeDistance))
                {
                    Scare(monster);
                    if (_phase != Phase.Playing) return;
                }
                if (!monster.Visible)
                {
                    hiddenSmilly = true;
                    continue;
                }
                Vector3 d = monster.transform.localPosition - janitor;
                d.y = 0f;
                if (d.magnitude < targetDistance)
                {
                    targetDistance = d.magnitude;
                    target = monster;
                }
            }
            foreach (var monster in _monsters) monster.SetTargeted(monster == target);

            float progress = 0f;
            if (target != null)
            {
                if (banishing && target.Banishable)
                {
                    if (target.AddBanish(dt / cleanSeconds))
                    {
                        _banished++;
                        if (gestureBanish) _gestureBanishes++; else _buttonBanishes++;
                        Vibrate(90);
                    }
                }
                else if (!banishing) target.ResetBanish();
                progress = target.Banished ? 0f : target.Progress;
            }
            ui.SetProgress(progress);
            UpdatePinchZoom();

            float elapsed = ArTime.Now - _startTime;
            string status = _sync != null ? "   " + SyncStatus() : "";
            ui.SetTitle(AreaName(),
                $"{ArText.T("Quái", "Monsters")}: {_banished}/{_monsters.Count}   {ArText.T("Tinh thần", "Nerve")}: {new string('♥', Mathf.Max(0, _nervesLeft))}   ⏱ {elapsed:0}s{status}");
            ui.SetHint(HintFor(target, banishing, hiddenSmilly));
            if (_banished >= _monsters.Count) Finish(true);
        }

        string HintFor(ArMonster target, bool banishing, bool hiddenSmilly)
        {
            string act = hands.enabled ? "nắm tay" : "giữ nút TRỪ TÀ";
            string actEnglish = hands.enabled ? "make a fist" : "hold BANISH";
            if (target != null)
            {
                if (target.Kind == ArMonsterKind.Snatcher && !target.Banishable)
                    return ArText.T("Snatcher chỉ đứng im khi bị soi đèn. Soi đèn vào nó rồi " + act + "!",
                        "Snatcher only freezes in the light. Shine the light on it, then " + actEnglish + "!");
                if (target.Banishable)
                    return banishing
                        ? ArText.T("Đang trừ tà...", "Banishing...")
                        : ArText.T($"Trong tầm! {char.ToUpper(act[0]) + act.Substring(1)} để trừ tà {Name(target.Kind)}",
                            $"In reach! {char.ToUpper(actEnglish[0]) + actEnglish.Substring(1)} to banish {Name(target.Kind)}");
            }
            if (!_light.On && _light.Battery < 0.05f)
                return ArText.T("Đèn hết pin, đợi một chút cho pin hồi lại", "The flashlight is dead, wait a moment for it to recharge");
            if (hiddenSmilly)
                return ArText.T("Có thứ gì đó vô hình quanh đây... bật đèn (" + (hands.enabled ? "xoè bàn tay" : "nút ĐÈN") + ") để soi",
                    "Something invisible is lurking nearby... turn on the light (" + (hands.enabled ? "open your hand" : "LIGHT button") + ") to see it");
            foreach (var m in _monsters)
                if (!m.Banished && m.Kind == ArMonsterKind.Marce)
                    return ArText.T("Marce bỏ chạy khi bạn lại gần, dồn cô bé vào góc tường", "Marce runs when you get close, corner her against a wall");
            return hands.enabled
                ? ArText.T("Chụm ngón cái + ngón trỏ rồi kéo tay để đi, xoè tay để bật/tắt đèn", "Pinch thumb + index finger and drag to walk, open your hand to toggle the light")
                : ArText.T("Dùng joystick để đi, nút ĐÈN để soi", "Use the joystick to walk, the LIGHT button to shine");
        }

        static string Name(ArMonsterKind kind) => kind == ArMonsterKind.Smilly ? "Smilly" : kind == ArMonsterKind.Snatcher ? "Snatcher" : "Marce";

        void Scare(ArMonster monster)
        {
            _nervesLeft--;
            Vibrate(350);
            ui.Flash(new Color(0.8f, 0f, 0f, 0.55f));
            ui.SetHint(monster.Kind == ArMonsterKind.Snatcher
                ? ArText.T("Snatcher đã tóm được bạn trong bóng tối!", "Snatcher got you in the dark!")
                : ArText.T("Smilly hiện ra ngay trước mặt!", "Smilly appears right in your face!"));
            if (_nervesLeft <= 0) Finish(false);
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

        static string GestureText(GestureStateMachine state)
        {
            if (!state.HandVisible) return ArText.T("Chưa thấy tay", "No hand in sight");
            return state.Stable switch
            {
                GestureClass.Pinch => ArText.T("CHỤM: đang điều khiển", "PINCH: steering"),
                GestureClass.Fist => ArText.T("NẮM: trừ tà", "FIST: banish"),
                GestureClass.Open => ArText.T("XOÈ: bật/tắt đèn", "OPEN: light on/off"),
                _ => ArText.T("Không thao tác", "No action"),
            };
        }

        void ApplyHandsEnabled()
        {
            hands.enabled = _handsOn && _phase == Phase.Playing;
            ui.SetHandsEnabled(_handsOn);
            ui.ShowGesturePanel(_handsOn);
            if (!_handsOn) ui.SetLandmarks(false, null);
        }

        float StartTilt() => _placeMode == PlaceMode.OnQr || _embedded ? qrStartTilt : 0f;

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

        /// <summary>Plane detection runs while placing on a table and while the hidden code waits for a surface; the
        /// planes are only drawn while placing.</summary>
        void SetPlanesVisible(bool visible)
        {
            if (planeManager == null) return;
            planeManager.enabled = visible || _phase == Phase.Placing || (_phase == Phase.Hunting && _hiddenQr == null);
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
