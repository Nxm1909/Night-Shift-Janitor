using System.Collections.Generic;
using NightShiftJanitor.AR.Gestures;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.HandSigil;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Hand-sigil view, built in code. Left column: a live close-up of the sigil on the wall (top) and the mirrored
    /// webcam with the 21-joint hand skeleton (bottom). Right: the drawing area over the game, where the player's own
    /// arm and hand (<see cref="FirstPersonDrawingHand"/>, rendered on its own) reach in from the bottom right and the
    /// index finger tip follows the pen, under the ink, so the hand never hides a stroke.
    /// Webcam pen (<see cref="SigilPenGesture"/>): raise the index finger to confirm, then pinch thumb + index to draw;
    /// opening them lifts the pen at once (ink is kept only once an analysed frame confirms the pinch, so lifting leaves
    /// no tail). Fist held = submit, open hand held = clear. The mouse works too (hold to draw on the right, buttons /
    /// Enter). Pauses the game while open (DayBootstrapper.PauseGameplay), so everything runs on unscaled time.
    /// </summary>
    public sealed class HandSigilPanel : MonoBehaviour
    {
        static readonly Color Gold = new Color(1f, 0.78f, 0.35f);

        [SerializeField] private WebcamHandTracker tracker;
        [SerializeField] private DayBootstrapper bootstrapper;
        [Tooltip("Poses the player's right arm to draw in the game view; added automatically when empty.")]
        [SerializeField] private FirstPersonDrawingHand drawingHand;
        [SerializeField, Min(0.2f)] private float submitHoldSeconds = 1f;
        [SerializeField, Min(0.2f)] private float clearHoldSeconds = 1.5f;
        [Tooltip("Webcam to drawing-area scale around the centre: >1 needs less arm travel to reach the edges.")]
        [SerializeField, Range(1f, 1.6f)] private float drawGain = 1.15f;
        [SerializeField, Range(10, 120)] private int sortingOrder = 95;

        private HandSigilWall _wall;
        private GameObject _root;
        private RawImage _zoomImage, _video, _armImage;
        private GameObject _cameraArea;
        private AspectRatioFitter _videoFitter, _canvasFitter;
        private SoftLineLayer _bones, _joints, _ink;
        private bool _inkRedraw = true;
        private int _inkDrawn;
        private RectTransform _videoRect, _canvasRect, _sparkleLayer, _cursorRect;
        private Image _holdRing, _cursor, _armRing;
        private TMP_Text _holdLabel, _status, _feedback, _penHint;
        // Fixed labels, rewritten by RefreshTexts when the language changes (also mid-shift from the pause menu).
        private TMP_Text _title, _subtitle, _noteTitle, _cameraLabel, _submitLabel, _clearLabel, _leaveLabel, _keys, _hint;
        private readonly List<List<Vector2>> _strokes = new List<List<Vector2>>();
        private readonly List<Vector2> _pending = new List<Vector2>();
        private List<Vector2> _stroke;
        private bool _handPen, _mousePen;
        private Vector2 _mousePoint;
        private float _fistHeld, _openHeld;
        private bool _fistSpent, _openSpent;
        private float _feedbackUntil, _closeAt = -1f, _nextSparkle;
        private readonly List<Sparkle> _sparkles = new List<Sparkle>();
        private readonly SigilPenGesture _pen = new SigilPenGesture();
        private readonly HandSigilZoomView _zoom = new HandSigilZoomView();
        private int _seenResult = -1;
        private static Sprite _dotSprite, _ringSprite;

        private sealed class Sparkle
        {
            public RectTransform Rect;
            public Image Image;
            public Vector2 Velocity;
            public float Born, Life, Size;
        }

        public bool IsOpen => _root != null && _root.activeSelf;

        private void Awake()
        {
            // TryGetComponent: in the editor GetComponent returns a fake null that "??" would keep.
            if (drawingHand == null && !TryGetComponent(out drawingHand)) drawingHand = gameObject.AddComponent<FirstPersonDrawingHand>();
            Build();
            RefreshTexts();
            _root.SetActive(false);
            GameLocalization.Changed += RefreshTexts;
        }

        // ── open / close ──────────────────────────────────────────────────────

        public bool Open(HandSigilWall wall)
        {
            if (IsOpen || wall == null || wall.Current == null) return false;
            if (bootstrapper != null)
            {
                if (!bootstrapper.CanPauseGameplay) return false;
                bootstrapper.PauseGameplay();
            }
            _wall = wall;
            HandGestureTelemetry.ReportLiveMatch(null, PointCloudRecognizer.DefaultMaxDistance);   // nothing drawn yet
            HorrorScreens.HideGameplayHud(this);
            Camera view = PlayerView();
            _zoom.Begin(wall.transform, wall.Size, view);
            _zoomImage.texture = _zoom.Texture != null ? _zoom.Texture : wall.Current.cardTexture;
            if (drawingHand != null && (PlayerLook.Instance == null || !drawingHand.Begin(PlayerLook.Instance.BodyAnimator)))
                Debug.LogWarning("[Hand sigil] No humanoid first-person body with a right arm: the drawing arm is not shown.", this);
            ResetDrawing();
            RefreshTexts();
            _feedback.text = string.Empty;
            _closeAt = -1f;
            _root.SetActive(true);
            if (tracker != null) tracker.Begin();
            _seenResult = tracker != null ? tracker.ResultCount : -1;
            return true;
        }

        /// <summary>Esc (MenuScreenController.HandleCancel): leave without a reward.</summary>
        public void CloseForCancel() => Close();

        private void Close()
        {
            if (!IsOpen) return;
            if (tracker != null) tracker.End();
            ResetDrawing();
            ClearSparkles();
            _zoom.End();
            if (drawingHand != null) drawingHand.End();
            _root.SetActive(false);
            _wall = null;
            HorrorScreens.RestoreGameplayHud(this);
            if (bootstrapper != null) bootstrapper.ResumeGameplay();
        }

        private void OnDestroy()
        {
            GameLocalization.Changed -= RefreshTexts;
            _bones?.Dispose();
            _joints?.Dispose();
            _ink?.Dispose();
            _zoom.Dispose();
        }

        private void OnDisable()
        {
            if (!IsOpen) return;
            if (tracker != null) tracker.End();
            _zoom.End();
            if (drawingHand != null) drawingHand.End();
            _root.SetActive(false);
            HorrorScreens.RestoreGameplayHud(this);
        }

        private static Camera PlayerView()
        {
            Transform view = PlayerLook.Instance != null ? PlayerLook.Instance.PlayerCamera : null;
            Camera camera = view != null ? view.GetComponent<Camera>() : null;
            return camera != null ? camera : Camera.main;
        }

        // ── per frame ─────────────────────────────────────────────────────────

        private void Update()
        {
            if (!IsOpen) return;
            float now = Time.unscaledTime;
            _zoom.Tick(now);
            if (_closeAt >= 0f)
            {
                UpdateSparkles(now);
                if (drawingHand != null) drawingHand.Drive(ArmRestPoint, false);
                ShowArm();
                if (now >= _closeAt) Close();
                return;
            }

            UpdateVideo();
            PrepareLayers();
            UpdateHand(now);
            _bones.Flush();
            _joints.Flush();
            if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
                Submit();
            DrawInk();
            UpdateSparkles(now);
            UpdateCursor(now);
            DriveArm();
            ShowArm();
            if (_feedback.text.Length > 0 && now > _feedbackUntil) _feedback.text = string.Empty;
        }

        private bool CameraLive => tracker != null && tracker.Active && !tracker.Failed && tracker.Pipeline != null;
        private bool HandTracked => CameraLive && tracker.HandFound;

        private void UpdateVideo()
        {
            // The webcam box only appears once the camera sends pictures (nothing while it starts or when it fails).
            bool live = tracker != null && tracker.HasFrame && !tracker.Failed;
            if (_cameraArea.activeSelf != live) _cameraArea.SetActive(live);
            _video.texture = live ? tracker.Video : null;
            if (live && tracker.Video.height > 0)
            {
                float aspect = tracker.Video.width / (float)tracker.Video.height;
                _videoFitter.aspectRatio = aspect;
                _canvasFitter.aspectRatio = aspect;
            }
            _status.text = live && !tracker.HandFound ? GameLocalization.Pair("Giơ một bàn tay lên", "Hold a hand up") : string.Empty;

            _penHint.text = _mousePen ? string.Empty
                : tracker == null || tracker.Failed ? GameLocalization.Pair("Giữ chuột trái để vẽ", "Hold the left mouse button to draw")
                : !HandTracked ? string.Empty
                : _pen.Phase switch
                {
                    PenPhase.Idle => GameLocalization.Pair("Giơ NGÓN TRỎ lên để sẵn sàng", "Raise your INDEX finger to get ready"),
                    PenPhase.Arming => GameLocalization.Pair("Giữ yên…", "Hold it…"),
                    PenPhase.Ready => GameLocalization.Pair("CHỤM ngón cái + trỏ để vẽ", "PINCH thumb + index to draw"),
                    _ => GameLocalization.Pair("Mở hai ngón ra để dừng nét", "Open the fingers to lift the pen"),
                };
        }

        private void UpdateHand(float now)
        {
            _bones.Clear();
            _joints.Clear();
            GestureClass gesture = GestureClass.None;
            if (CameraLive)
            {
                gesture = tracker.Pipeline.State.Stable;
                if (tracker.HandFound) DrawSkeleton();
            }
            // The raised index of the confirmation can read as a fist to the classifier: a straight index is never one.
            if (gesture == GestureClass.Fist && _pen.IndexOut) gesture = GestureClass.None;
            bool tracked = HandTracked;

            // The pen steps once per analysed camera frame, on the raw landmarks (no filter lag in its timing).
            if (CameraLive && tracker.ResultCount != _seenResult)
            {
                _seenResult = tracker.ResultCount;
                HandlePen(tracker.LastResultHadHand ? _pen.Observe(tracker.RawLandmarks, tracker.Aspect, now) : _pen.ObserveNoHand(now));
                // A frame that confirms the pinch keeps the ink taken since the last one.
                if (_handPen && _pen.Firm) CommitPending(now);
            }
            else if (!tracked) HandlePen(_pen.ObserveNoHand(now));
            if (gesture == GestureClass.Fist && _pen.Phase != PenPhase.Idle) HandlePen(_pen.Cancel());

            if (_handPen && tracked)
            {
                Vector2 point = ToCanvas(tracker.PenPoint);
                if (_pending.Count == 0 || (point - _pending[_pending.Count - 1]).sqrMagnitude >= 0.003f * 0.003f) _pending.Add(point);
                DrawPenRing(tracker.PenPoint);
            }

            // Holds: fist submits, open hand clears; each needs the gesture released before it can fire again.
            _fistHeld = gesture == GestureClass.Fist && !_fistSpent ? _fistHeld + Time.unscaledDeltaTime : 0f;
            if (gesture != GestureClass.Fist) _fistSpent = false;
            bool canClear = _strokes.Count > 0 || _stroke != null;
            // Never clear while the pen is down (a pinch with the other fingers spread can read as an open hand).
            _openHeld = gesture == GestureClass.Open && canClear && !_openSpent && !_handPen ? _openHeld + Time.unscaledDeltaTime : 0f;
            if (gesture != GestureClass.Open) _openSpent = false;

            if (_fistHeld >= submitHoldSeconds) { _fistSpent = true; _fistHeld = 0f; Submit(); }
            if (_openHeld >= clearHoldSeconds) { _openSpent = true; _openHeld = 0f; ClearInk(); }

            float fist = _fistHeld / submitHoldSeconds, open = _openHeld / clearHoldSeconds;
            _holdRing.enabled = fist > 0.05f || open > 0.05f;
            _holdRing.fillAmount = Mathf.Max(fist, open);
            _holdRing.color = fist >= open ? HudStyle.BloodLine : HudStyle.Text;   // the menus' red accent / soft white
            _holdLabel.text = !_holdRing.enabled ? string.Empty
                : fist >= open ? GameLocalization.Pair("NỘP", "SUBMIT") : GameLocalization.Pair("XÓA", "CLEAR");
        }

        private void HandlePen(SigilPenGesture.Change change)
        {
            if (change == SigilPenGesture.Change.StrokeStarted && !_mousePen && HandTracked)
            {
                BeginStroke(ToCanvas(tracker.PenPoint));
                _handPen = true;
            }
            else if (change == SigilPenGesture.Change.StrokeEnded && _handPen)
            {
                _pending.Clear();   // taken while the fingers were opening: never ink
                EndStroke();
                _handPen = false;
            }
        }

        private void CommitPending(float now)
        {
            foreach (Vector2 point in _pending) AddPoint(point, now);
            _pending.Clear();
        }

        /// <summary>Mirrored webcam point (0..1) -> drawing area point (0..1), scaled around the centre.</summary>
        private Vector2 ToCanvas(Vector2 view) => new Vector2(
            Mathf.Clamp01(0.5f + (view.x - 0.5f) * drawGain), Mathf.Clamp01(0.5f + (view.y - 0.5f) * drawGain));

        private Vector2 CanvasLocal(Vector2 normalised)
        {
            Rect rect = _canvasRect.rect;
            return new Vector2(rect.xMin + normalised.x * rect.width, rect.yMin + normalised.y * rect.height);
        }

        static readonly int[] PalmLoop = { 0, 5, 9, 13, 17, 0 };

        /// <summary>Keeps the line textures matched to their images' aspect and size.</summary>
        private void PrepareLayers()
        {
            float aspect = Mathf.Max(0.1f, _videoFitter.aspectRatio);
            _bones.Prepare(aspect, _videoRect.rect.width);
            _joints.Prepare(aspect, _videoRect.rect.width);
            if (_ink.Prepare(Mathf.Max(0.1f, _canvasFitter.aspectRatio), _canvasRect.rect.width)) _inkRedraw = true;
        }

        /// <summary>MediaPipe's hand: 21 joints (wrist, 4 per finger), the finger bones and the palm.</summary>
        private void DrawSkeleton() => HandSkeleton.Draw(_bones, _joints, tracker.ViewLandmarks);

        private void DrawPenRing(Vector2 centre)
        {
            float aspect = Mathf.Max(0.1f, _videoFitter.aspectRatio);
            Vector2 previous = default;
            for (int i = 0; i <= 24; i++)
            {
                float a = i / 24f * Mathf.PI * 2f;
                var point = centre + new Vector2(Mathf.Cos(a) * 0.035f / aspect, Mathf.Sin(a) * 0.035f);
                if (i > 0) _bones.Segment(previous, point);
                previous = point;
            }
        }

        /// <summary>The pen on the drawing area: a dot with a ring that fills while the index finger is confirmed.</summary>
        private void UpdateCursor(float now)
        {
            bool hand = HandTracked && !_mousePen;
            bool show = hand || _mousePen;
            _cursor.enabled = show;
            _armRing.enabled = hand && _pen.Phase != PenPhase.Idle;
            if (!show) return;
            Vector2 point = _mousePen ? _mousePoint : ToCanvas(tracker.PenPoint);
            _cursorRect.anchoredPosition = CanvasLocal(point) - _canvasRect.rect.center;
            bool drawing = _mousePen || _pen.Phase == PenPhase.Drawing;
            float size = drawing ? 16f : 22f;
            _cursor.rectTransform.sizeDelta = new Vector2(size, size);
            _cursor.color = drawing ? new Color(1f, 0.97f, 0.85f, 1f)
                : _pen.Phase == PenPhase.Ready ? HudStyle.BloodLine : new Color(1f, 1f, 1f, 0.45f);
            _armRing.fillAmount = _pen.ArmProgress(now);
            _armRing.color = HudStyle.BloodLine;
        }

        /// <summary>
        /// The player's arm stays raised over the drawing area while the panel is open: its index finger tip follows the
        /// pen (the webcam hand, or the mouse), pinched with the thumb while drawing, and waits at
        /// <see cref="ArmRestPoint"/> when there is no hand.
        /// </summary>
        private void DriveArm()
        {
            if (drawingHand == null) return;
            if (_mousePen) drawingHand.Drive(_mousePoint, true);
            else if (HandTracked) drawingHand.Drive(ToCanvas(tracker.PenPoint), _handPen);
            else drawingHand.Drive(ArmRestPoint, false);
        }

        /// <summary>
        /// The arm picture covers the drawing area (its camera sees exactly the area), shifted by the little the finger
        /// tip misses the pen. It sits under the ink, the sparkles and the cursor.
        /// </summary>
        private void ShowArm()
        {
            bool show = drawingHand != null && drawingHand.Showing;
            _armImage.enabled = show;
            if (!show) return;
            Rect rect = _canvasRect.rect;
            float scale = _root.GetComponent<Canvas>().scaleFactor;
            drawingHand.SetOutputSize(Mathf.RoundToInt(rect.width * scale), Mathf.RoundToInt(rect.height * scale));
            _armImage.texture = drawingHand.Texture;
            Vector2 miss = drawingHand.TipMiss;
            miss = new Vector2(Mathf.Clamp(miss.x, -0.15f, 0.15f) * rect.width, Mathf.Clamp(miss.y, -0.15f, 0.15f) * rect.height);
            _armImage.rectTransform.offsetMin = miss;
            _armImage.rectTransform.offsetMax = miss;
        }

        /// <summary>Where the idle finger waits on the drawing area (0..1): a little right of and below the centre.</summary>
        static readonly Vector2 ArmRestPoint = new Vector2(0.62f, 0.38f);

        // ── drawing ───────────────────────────────────────────────────────────

        private void BeginStroke(Vector2 point)
        {
            _stroke = new List<Vector2> { point };
            _pending.Clear();
            _inkDrawn = 0;
            Emit(point, 3);
        }

        private void AddPoint(Vector2 point, float now)
        {
            if (_stroke == null) { BeginStroke(point); return; }
            if ((point - _stroke[_stroke.Count - 1]).sqrMagnitude < 0.003f * 0.003f) return;
            _stroke.Add(point);
            if (now >= _nextSparkle) { Emit(point, 1); _nextSparkle = now + 0.03f; }
            if (now >= _nextAccuracyReport) { ReportAccuracy(); _nextAccuracyReport = now + 0.5f; }
        }

        private void EndStroke()
        {
            if (_stroke != null && _stroke.Count > 1) _strokes.Add(_stroke);
            else if (_stroke != null) _inkRedraw = true;   // a single dot is not kept: erase it
            _stroke = null;
            ReportAccuracy();
        }

        private float _nextAccuracyReport;

        /// <summary>How close the ink so far (with the stroke being drawn) is to the wall's sigil, for the dashboard.</summary>
        private void ReportAccuracy()
        {
            if (_wall == null || _wall.Current == null) return;
            var ink = new List<IReadOnlyList<Vector2>>(_strokes.Count + 1);
            foreach (var stroke in _strokes) ink.Add(stroke);
            if (_stroke != null && _stroke.Count > 1) ink.Add(_stroke);
            float distance = PointCloudRecognizer.DistanceTo(ink, _wall.Current.shape);
            HandGestureTelemetry.ReportLiveMatch(float.IsInfinity(distance) ? (float?)null : distance,
                PointCloudRecognizer.DefaultMaxDistance);
        }

        /// <summary>Drops every stroke (the ink texture is redrawn empty).</summary>
        private void EraseStrokes()
        {
            _strokes.Clear();
            _stroke = null;
            _pending.Clear();
            _handPen = _mousePen = false;
            _pen.Cancel();   // the next stroke needs a new confirmation
            _inkRedraw = true;
        }

        private void ClearInk()
        {
            EraseStrokes();
            if (_wall != null) HandGestureTelemetry.ReportLiveMatch(null, PointCloudRecognizer.DefaultMaxDistance);
            ShowFeedback(GameLocalization.Pair("Đã xóa", "Cleared"), Color.white, 0.8f);
        }

        private void ResetDrawing()
        {
            EraseStrokes();
            _pen.Reset();
            _fistHeld = _openHeld = 0f;
            _fistSpent = _openSpent = false;
            _bones?.Clear();
            _joints?.Clear();
        }

        /// <summary>
        /// The ink stays on its texture: only the new segments of the stroke being drawn are added each frame; the whole
        /// texture is redrawn only after strokes were removed (clear, wrong sigil) or the texture was resized.
        /// </summary>
        private void DrawInk()
        {
            if (_inkRedraw)
            {
                _ink.Clear();
                foreach (var stroke in _strokes) DrawInkFrom(stroke, 0);
                if (_stroke != null) DrawInkFrom(_stroke, 0);
                _inkDrawn = _stroke?.Count ?? 0;
                _inkRedraw = false;
            }
            else if (_stroke != null && _inkDrawn < _stroke.Count)
            {
                DrawInkFrom(_stroke, _inkDrawn);
                _inkDrawn = _stroke.Count;
            }
            _ink.Flush();
        }

        /// <summary>Draws a stroke from point <paramref name="first"/> on (joined to the point before it).</summary>
        private void DrawInkFrom(List<Vector2> stroke, int first)
        {
            if (stroke.Count == 1) { _ink.Segment(stroke[0], stroke[0]); return; }
            for (int i = Mathf.Max(1, first); i < stroke.Count; i++) _ink.Segment(stroke[i - 1], stroke[i]);
        }

        private void Submit()
        {
            if (_wall == null || _closeAt >= 0f) return;
            if (_handPen || _mousePen)
            {
                if (_handPen && _pen.Firm) CommitPending(Time.unscaledTime);
                _pending.Clear();
                EndStroke();
                _handPen = _mousePen = false;
                _pen.Cancel();
            }
            if (_strokes.Count == 0)
            {
                ShowFeedback(GameLocalization.Pair("Chưa vẽ gì cả", "Nothing drawn yet"), Color.white, 1.2f);
                return;
            }
            var match = PointCloudRecognizer.Recognize(_strokes);
            SigilShape target = _wall.Current.shape;
            bool ok = match.Valid && match.Shape == target && match.Distance <= PointCloudRecognizer.DefaultMaxDistance;
            float toTarget = PointCloudRecognizer.DistanceTo(_strokes, target);
            HandGestureTelemetry.ReportSigilAttempt(ok, float.IsInfinity(toTarget) ? (float?)null : toTarget,
                PointCloudRecognizer.DefaultMaxDistance);
            Debug.Log($"[Hand sigil] drew {match.Shape} ({match.Distance:0.00}) for {target}: {(ok ? "match" : "no match")}", this);
            if (!ok)
            {
                EraseStrokes();
                NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.SigilFail, ignorePause: true);
                ShowFeedback(GameLocalization.Pair("Sai ký hiệu… thử lại", "Wrong sigil… try again"), HudStyle.BloodLine, 1.6f);
                return;
            }
            string reward = _wall.RewardText();
            NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.SigilSuccess, ignorePause: true);
            _wall.Solve();
            foreach (var stroke in _strokes)
                for (int i = 0; i < stroke.Count; i += 3) Emit(stroke[i], 1);
            ShowFeedback(reward, Gold, 2f);
            _closeAt = Time.unscaledTime + 1.8f;
        }

        private void ShowFeedback(string text, Color color, float seconds)
        {
            _feedback.text = text;
            _feedback.color = color;
            _feedbackUntil = Time.unscaledTime + seconds;
        }

        // Mouse drawing on the drawing area (fallback, and handy without a camera).
        private void OnPenDown(PointerEventData data)
        {
            if (_closeAt >= 0f || _handPen) return;
            if (TryNormalised(data, out Vector2 point))
            {
                _mousePen = true;
                _mousePoint = point;
                BeginStroke(point);
            }
        }

        private void OnPenDrag(PointerEventData data)
        {
            if (!_mousePen || !TryNormalised(data, out Vector2 point)) return;
            _mousePoint = point;
            AddPoint(point, Time.unscaledTime);
        }

        private void OnPenUp(PointerEventData data)
        {
            if (!_mousePen) return;
            _mousePen = false;
            EndStroke();
        }

        private bool TryNormalised(PointerEventData data, out Vector2 point)
        {
            point = default;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, data.position, data.pressEventCamera, out Vector2 local))
                return false;
            Rect rect = _canvasRect.rect;
            point = new Vector2(Mathf.Clamp01((local.x - rect.xMin) / rect.width), Mathf.Clamp01((local.y - rect.yMin) / rect.height));
            return true;
        }

        // ── sparkles ──────────────────────────────────────────────────────────

        private void Emit(Vector2 normalised, int count)
        {
            Vector2 local = CanvasLocal(normalised) - _canvasRect.rect.center;
            for (int n = 0; n < count; n++)
            {
                Sparkle s = null;
                foreach (var candidate in _sparkles) if (!candidate.Image.enabled) { s = candidate; break; }
                if (s == null)
                {
                    if (_sparkles.Count >= 64) return;
                    var go = new GameObject("Sparkle", typeof(RectTransform), typeof(Image));
                    s = new Sparkle { Rect = (RectTransform)go.transform, Image = go.GetComponent<Image>() };
                    s.Rect.SetParent(_sparkleLayer, false);
                    s.Rect.anchorMin = s.Rect.anchorMax = new Vector2(0.5f, 0.5f);
                    s.Image.sprite = DotSprite();
                    s.Image.raycastTarget = false;
                    _sparkles.Add(s);
                }
                s.Image.enabled = true;
                s.Rect.anchoredPosition = local + Random.insideUnitCircle * 6f;
                s.Velocity = Random.insideUnitCircle * 60f + Vector2.up * 25f;
                s.Born = Time.unscaledTime;
                s.Life = Random.Range(0.45f, 0.8f);
                s.Size = Random.Range(10f, 22f);
            }
        }

        private void UpdateSparkles(float now)
        {
            float dt = Time.unscaledDeltaTime;
            foreach (var s in _sparkles)
            {
                if (!s.Image.enabled) continue;
                float t = (now - s.Born) / s.Life;
                if (t >= 1f) { s.Image.enabled = false; continue; }
                s.Rect.anchoredPosition += s.Velocity * dt;
                s.Velocity *= 1f - 2.5f * dt;
                float size = s.Size * (1f - t * 0.7f);
                s.Rect.sizeDelta = new Vector2(size, size);
                s.Image.color = Color.Lerp(Color.white, Gold, t) * new Color(1f, 1f, 1f, 1f - t);
            }
        }

        private void ClearSparkles()
        {
            foreach (var s in _sparkles) s.Image.enabled = false;
        }

        // ── layout ────────────────────────────────────────────────────────────

        /// <summary>
        /// Laid out like the shop and pause screens: a dark scrim fading out to the right (the game stays in view and is
        /// the drawing area), a big title and a dim subtitle top-left, the sigil close-up taped onto the in-game shift
        /// note, the webcam under it, options with the red ▶ cursor and a key hint bottom-left. No boxes or frames.
        /// </summary>
        private void Build()
        {
            _root = new GameObject("HandSigilCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _root.transform.SetParent(transform, false);
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var root = (RectTransform)_root.transform;
            TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");

            // Swallows clicks meant for the world; the right side stays see-through (the game is the drawing view).
            var blocker = Panel("Blocker", root, Vector2.zero, Vector2.one, Color.clear);
            var blockerImage = blocker.gameObject.AddComponent<Image>();
            blockerImage.color = Color.clear;
            blockerImage.raycastTarget = true;
            var scrim = Panel("Scrim", root, Vector2.zero, new Vector2(0.5f, 1f), Color.clear);
            var scrimImage = scrim.gameObject.AddComponent<Image>();
            scrimImage.sprite = HorrorScreens.LeftScrim();
            scrimImage.color = Color.black;
            scrimImage.raycastTarget = false;

            // Title and subtitle, where the shop shows "CỬA HÀNG" and the balance.
            _title = Label("Title", root, Vector2.zero, Vector2.zero, font, 60f, string.Empty, TextAlignmentOptions.MidlineLeft);
            TopLeft(_title, new Vector2(74f, -58f), new Vector2(760f, 80f));
            _subtitle = Label("Subtitle", root, Vector2.zero, Vector2.zero, font, 26f, string.Empty, TextAlignmentOptions.MidlineLeft);
            TopLeft(_subtitle, new Vector2(76f, -128f), new Vector2(760f, 36f));
            _subtitle.color = HorrorScreens.MenuDim;

            // The sigil close-up, a photo taped onto the shift note. The title sits a little lower than on the shift
            // note, clear of the binder rings.
            const float noteWidth = 380f;
            RectTransform note = HorrorScreens.Note(root, "SigilNote", noteWidth);
            TopLeft(note, new Vector2(74f, -172f), note.sizeDelta);
            note.localRotation = Quaternion.Euler(0f, 0f, 1.4f);
            HorrorScreens.FillNote(note, GameLocalization.Pair("Ký hiệu trên tường", "The wall sigil"),
                new List<HorrorScreens.NoteRow>(), 28f, 20f);
            if (note.Find("NoteText_Title") is RectTransform noteTitle)
            {
                noteTitle.anchoredPosition += new Vector2(0f, -32f * noteWidth / 512f);
                _noteTitle = noteTitle.GetComponent<TMP_Text>();
            }
            var photo = Panel("SigilPhoto", note, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Color(0.93f, 0.91f, 0.86f, 1f));
            photo.pivot = new Vector2(0.5f, 1f);
            photo.anchoredPosition = new Vector2(0f, -150f);
            photo.sizeDelta = new Vector2(296f, 296f);
            photo.localRotation = Quaternion.Euler(0f, 0f, -3f);
            var tape = Panel("Tape", photo, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Color(0.95f, 0.92f, 0.78f, 0.75f));
            tape.sizeDelta = new Vector2(96f, 24f);
            tape.anchoredPosition = new Vector2(0f, 2f);
            tape.localRotation = Quaternion.Euler(0f, 0f, 4f);
            _zoomImage = RawImageIn("SigilZoom", photo, new Vector2(0.035f, 0.035f), new Vector2(0.965f, 0.965f));
            tape.SetAsLastSibling();

            // The mirrored webcam with the hand skeleton, under the note; hidden until the camera sends pictures.
            var cameraArea = Panel("CameraArea", root, Vector2.zero, Vector2.zero, Color.clear);
            TopLeft(cameraArea, new Vector2(74f, -766f), new Vector2(340f, 222f));
            _cameraArea = cameraArea.gameObject;
            _cameraArea.SetActive(false);
            var videoFrame = Panel("CameraFrame", cameraArea, Vector2.zero, Vector2.one, new Color(0f, 0f, 0f, 0.6f));
            _videoFitter = videoFrame.gameObject.AddComponent<AspectRatioFitter>();
            _videoFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _videoFitter.aspectRatio = 4f / 3f;
            _video = RawImageIn("Camera", videoFrame, Vector2.zero, Vector2.one);
            _video.uvRect = new Rect(1f, 0f, -1f, 1f);   // mirror
            _videoRect = _video.rectTransform;
            _bones = HandSkeleton.BonesLayer(RawImageIn("Bones", _videoRect, Vector2.zero, Vector2.one));
            _joints = HandSkeleton.JointsLayer(RawImageIn("Joints", _videoRect, Vector2.zero, Vector2.one));
            _cameraLabel = Label("CameraLabel", videoFrame, new Vector2(0f, 1f), new Vector2(1f, 1f), font, 18f,
                string.Empty, TextAlignmentOptions.TopLeft);
            _cameraLabel.rectTransform.pivot = new Vector2(0f, 1f);
            _cameraLabel.rectTransform.sizeDelta = new Vector2(-20f, 30f);
            _cameraLabel.rectTransform.anchoredPosition = new Vector2(10f, -8f);
            _cameraLabel.color = HorrorScreens.MenuDim;
            _status = Label("Status", _videoRect, new Vector2(0f, 0.4f), new Vector2(1f, 0.6f), font, 24f, string.Empty, TextAlignmentOptions.Center);

            // Options beside the webcam, with the pause screen's red ▶ cursor.
            _submitLabel = Option("Submit", root, new Vector2(470f, -760f), font, Submit);
            _clearLabel = Option("Clear", root, new Vector2(470f, -832f), font, EraseStrokes);
            _leaveLabel = Option("Leave", root, new Vector2(470f, -904f), font, Close);
            _keys = Label("Keys", root, Vector2.zero, Vector2.zero, font, 18f, string.Empty, TextAlignmentOptions.BottomLeft);
            _keys.rectTransform.anchorMin = _keys.rectTransform.anchorMax = _keys.rectTransform.pivot = Vector2.zero;
            _keys.rectTransform.anchoredPosition = new Vector2(74f, 50f);
            _keys.rectTransform.sizeDelta = new Vector2(760f, 30f);
            _keys.color = HorrorScreens.MenuDim;

            // Right: the game view. The drawing area keeps the webcam's aspect so shapes are not stretched.
            var drawArea = Panel("DrawArea", root, new Vector2(0.44f, 0.16f), new Vector2(0.96f, 0.93f), Color.clear);
            _canvasRect = Panel("DrawCanvas", drawArea, Vector2.zero, Vector2.one, Color.clear);
            _canvasFitter = _canvasRect.gameObject.AddComponent<AspectRatioFitter>();
            _canvasFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _canvasFitter.aspectRatio = 4f / 3f;
            // The player's arm first, so the ink, the sparkles and the cursor are always drawn over the hand.
            _armImage = RawImageIn("DrawingArm", _canvasRect, Vector2.zero, Vector2.one);
            _armImage.enabled = false;
            _ink = Polyline("Ink", _canvasRect, 22f, 6f, new Color(1f, 0.74f, 0.42f, 0.5f), new Color(1f, 0.97f, 0.9f, 1f));
            var touch = _ink.Image;
            touch.raycastTarget = true;
            var events = touch.gameObject.AddComponent<EventTrigger>();
            AddTrigger(events, EventTriggerType.PointerDown, OnPenDown);
            AddTrigger(events, EventTriggerType.Drag, OnPenDrag);
            AddTrigger(events, EventTriggerType.PointerUp, OnPenUp);
            _sparkleLayer = Panel("Sparkles", _canvasRect, Vector2.zero, Vector2.one, Color.clear);

            _cursorRect = Panel("Cursor", _canvasRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Color.clear);
            _cursorRect.sizeDelta = new Vector2(64f, 64f);
            _armRing = SpriteImage("ArmRing", _cursorRect, RingSprite(), 64f);
            _armRing.type = Image.Type.Filled;
            _armRing.fillMethod = Image.FillMethod.Radial360;
            _armRing.fillOrigin = (int)Image.Origin360.Top;
            _cursor = SpriteImage("Dot", _cursorRect, DotSprite(), 20f);

            _feedback = Label("Feedback", _canvasRect, new Vector2(0f, 0.04f), new Vector2(1f, 0.16f), font, 44f, string.Empty, TextAlignmentOptions.Center);
            var ring = new GameObject("HoldRing", typeof(RectTransform), typeof(Image));
            var ringRect = (RectTransform)ring.transform;
            ringRect.SetParent(_canvasRect, false);
            ringRect.anchorMin = ringRect.anchorMax = new Vector2(0.5f, 0.5f);
            ringRect.sizeDelta = new Vector2(150f, 150f);
            _holdRing = ring.GetComponent<Image>();
            _holdRing.sprite = RingSprite();
            _holdRing.type = Image.Type.Filled;
            _holdRing.fillMethod = Image.FillMethod.Radial360;
            _holdRing.fillOrigin = (int)Image.Origin360.Top;
            _holdRing.raycastTarget = false;
            _holdRing.enabled = false;
            _holdLabel = Label("HoldLabel", ringRect, Vector2.zero, Vector2.one, font, 32f, string.Empty, TextAlignmentOptions.Center);

            // What the hand does next (follows the pen), then every gesture in one dim line, like the key hint.
            _penHint = Label("PenHint", root, new Vector2(0.44f, 0.085f), new Vector2(0.96f, 0.145f), font, 28f, string.Empty, TextAlignmentOptions.Center);
            _hint = Label("Hint", root, new Vector2(0.44f, 0.03f), new Vector2(0.96f, 0.08f), font, 18f,
                string.Empty, TextAlignmentOptions.Center);
            _hint.color = HorrorScreens.MenuDim;
        }

        /// <summary>
        /// Writes every fixed label in the current language: once after Build, on every Open and whenever the player
        /// switches language (GameLocalization.Changed). The per-frame texts (status, pen hint, hold label) follow on
        /// their own.
        /// </summary>
        private void RefreshTexts()
        {
            if (_root == null) return;
            SetText(_title, GameLocalization.Pair("KÝ HIỆU", "THE SIGIL"));
            SetText(_subtitle, GameLocalization.Pair("Vẽ lại ký hiệu trên tường bằng tay", "Draw the wall sigil with your hand"));
            SetText(_noteTitle, GameLocalization.Pair("Ký hiệu trên tường", "The wall sigil"));
            SetText(_cameraLabel, GameLocalization.Pair("TAY CỦA BẠN", "YOUR HAND"));
            SetText(_submitLabel, GameLocalization.Pair("NỘP", "SUBMIT"));
            SetText(_clearLabel, GameLocalization.Pair("XÓA", "CLEAR"));
            SetText(_leaveLabel, GameLocalization.Pair("RỜI ĐI", "LEAVE"));
            SetText(_keys, GameLocalization.Pair("ESC  RỜI ĐI   ·   ENTER  NỘP", "ESC  LEAVE   ·   ENTER  SUBMIT"));
            SetText(_hint, GameLocalization.Pair("GIƠ NGÓN TRỎ rồi CHỤM cái + trỏ: vẽ   ·   NẮM TAY 1s: nộp   ·   XÒE TAY 1.5s: xóa",
                "RAISE the INDEX, then PINCH: draw   ·   FIST 1s: submit   ·   OPEN hand 1.5s: clear"));
        }

        private static void SetText(TMP_Text label, string text)
        {
            if (label != null) label.text = text;
        }

        private static void TopLeft(Component item, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)item.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void AddTrigger(EventTrigger trigger, EventTriggerType type, System.Action<PointerEventData> action)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(data => action((PointerEventData)data));
            trigger.triggers.Add(entry);
        }

        private static RectTransform Panel(string name, RectTransform parent, Vector2 min, Vector2 max, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            if (color.a > 0f)
            {
                var image = go.AddComponent<Image>();
                image.color = color;
                image.raycastTarget = false;
            }
            return rect;
        }

        private static Image SpriteImage(string name, RectTransform parent, Sprite sprite, float size)
        {
            var rect = Panel(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Color.clear);
            rect.sizeDelta = new Vector2(size, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            image.enabled = false;
            return image;
        }

        private static RawImage RawImageIn(string name, RectTransform parent, Vector2 min, Vector2 max)
        {
            var rect = Panel(name, parent, min, max, Color.clear);
            var image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        private static SoftLineLayer Polyline(string name, RectTransform parent, float outer, float inner, Color glow, Color core) =>
            new SoftLineLayer(RawImageIn(name, parent, Vector2.zero, Vector2.one), outer, inner, glow, core);

        private static TMP_Text Label(string name, RectTransform parent, Vector2 min, Vector2 max, TMP_FontAsset font, float size,
            string text, TextAlignmentOptions alignment)
        {
            var rect = Panel(name, parent, min, max, Color.clear);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.fontSize = size;
            label.alignment = alignment;
            label.color = HudStyle.Text;
            label.text = text;
            label.raycastTarget = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            HudStyle.Outline(label);
            return label;
        }

        /// <summary>A menu option like the shop's MUA / RỜI ĐI: left-aligned text, the red ▶ cursor on focus.</summary>
        private static TMP_Text Option(string name, RectTransform parent, Vector2 topLeft, TMP_FontAsset font,
            UnityEngine.Events.UnityAction onClick)
        {
            var rect = Panel(name, parent, Vector2.zero, Vector2.zero, Color.clear);
            TopLeft(rect, topLeft, new Vector2(320f, 64f));
            var hitArea = rect.gameObject.AddComponent<Image>();
            hitArea.color = Color.clear;
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = hitArea;
            button.onClick.AddListener(onClick);
            TMP_Text label = Label("Label", rect, Vector2.zero, Vector2.one, font, 40f, string.Empty, TextAlignmentOptions.MidlineLeft);
            HorrorMenuCursor.Attach(button, 30f);
            return label;
        }

        /// <summary>Soft round dot, used for sparkles, the cursor and the hold ring.</summary>
        private static Sprite DotSprite()
        {
            if (_dotSprite != null) return _dotSprite;
            _dotSprite = MakeSprite(d => { float a = Mathf.Clamp01(1f - d); return a * a; });
            return _dotSprite;
        }

        /// <summary>Thin soft ring, for the confirmation progress around the cursor.</summary>
        private static Sprite RingSprite()
        {
            if (_ringSprite != null) return _ringSprite;
            _ringSprite = MakeSprite(d => Mathf.Clamp01(1f - Mathf.Abs(d - 0.82f) / 0.1f));
            return _ringSprite;
        }

        private static Sprite MakeSprite(System.Func<float, float> alphaAtDistance)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(alphaAtDistance(d))));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }
    }
}
