using System.Collections.Generic;
using NightShiftJanitor.AR.Gestures;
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
    /// Full-screen hand-sigil view, built in code: the wall symbol enlarged on the left, the mirrored webcam on the
    /// right with the glowing hand skeleton, the player's ink and sparkles. One hand: pinch = pen down, release = pen up,
    /// fist held = submit, open hand held = clear. The mouse works too (hold to draw, buttons / Enter). Pauses the game
    /// while open (DayBootstrapper.PauseGameplay), so everything runs on unscaled time.
    /// </summary>
    public sealed class HandSigilPanel : MonoBehaviour
    {
        static readonly int[][] Bones =
        {
            new[] { 0, 1, 2, 3, 4 }, new[] { 0, 5, 6, 7, 8 }, new[] { 5, 9, 10, 11, 12 },
            new[] { 9, 13, 14, 15, 16 }, new[] { 13, 17, 18, 19, 20 }, new[] { 0, 17 }
        };
        static readonly Color Gold = new Color(1f, 0.78f, 0.35f);

        [SerializeField] private WebcamHandTracker tracker;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField, Min(0.2f)] private float submitHoldSeconds = 1f;
        [SerializeField, Min(0.2f)] private float clearHoldSeconds = 1.5f;
        [Tooltip("Faint copy of the symbol over the webcam (0 = off; the symbol is already on the left).")]
        [SerializeField, Range(0f, 0.6f)] private float ghostAlpha = 0f;
        [SerializeField, Range(10, 120)] private int sortingOrder = 95;

        private HandSigilWall _wall;
        private GameObject _root;
        private RawImage _card, _video, _ghost;
        private AspectRatioFitter _videoFitter;
        private SoftLineLayer _skeleton, _ink;
        private bool _inkRedraw = true;
        private int _inkDrawn;
        private RectTransform _videoRect, _sparkleLayer;
        private Image _holdRing;
        private TMP_Text _holdLabel, _status, _feedback, _hint;
        private readonly List<List<Vector2>> _strokes = new List<List<Vector2>>();
        private List<Vector2> _stroke;
        private bool _handPen, _mousePen;
        private float _fistHeld, _openHeld;
        private bool _fistSpent, _openSpent;
        private float _feedbackUntil, _closeAt = -1f, _nextSparkle;
        private readonly List<Sparkle> _sparkles = new List<Sparkle>();
        private static Sprite _dotSprite;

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
            Build();
            _root.SetActive(false);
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
            HorrorScreens.HideGameplayHud(this);
            _card.texture = wall.Current.cardTexture;
            _ghost.texture = wall.Current.cardTexture;
            _ghost.color = new Color(1f, 1f, 1f, ghostAlpha);
            _ghost.enabled = ghostAlpha > 0f && wall.Current.cardTexture != null;
            ResetDrawing();
            _feedback.text = string.Empty;
            _closeAt = -1f;
            _root.SetActive(true);
            if (tracker != null) tracker.Begin();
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
            _root.SetActive(false);
            _wall = null;
            HorrorScreens.RestoreGameplayHud(this);
            if (bootstrapper != null) bootstrapper.ResumeGameplay();
        }

        private void OnDestroy()
        {
            _skeleton?.Dispose();
            _ink?.Dispose();
        }

        private void OnDisable()
        {
            if (!IsOpen) return;
            if (tracker != null) tracker.End();
            _root.SetActive(false);
            HorrorScreens.RestoreGameplayHud(this);
        }

        // ── per frame ─────────────────────────────────────────────────────────

        private void Update()
        {
            if (!IsOpen) return;
            float now = Time.unscaledTime;
            if (_closeAt >= 0f)
            {
                UpdateSparkles(now);
                if (now >= _closeAt) Close();
                return;
            }

            UpdateVideo();
            PrepareLayers();
            UpdateHand(now);
            _skeleton.Flush();
            if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
                Submit();
            DrawInk();
            UpdateSparkles(now);
            if (_feedback.text.Length > 0 && now > _feedbackUntil) _feedback.text = string.Empty;
        }

        private void UpdateVideo()
        {
            bool live = tracker != null && tracker.HasFrame && !tracker.Failed;
            _video.texture = live ? tracker.Video : null;
            _video.color = live ? Color.white : new Color(0.06f, 0.07f, 0.08f, 1f);
            if (live && tracker.Video.height > 0) _videoFitter.aspectRatio = tracker.Video.width / (float)tracker.Video.height;
            if (tracker == null || tracker.Failed)
                _status.text = GameLocalization.Pair("Không mở được camera — vẽ bằng chuột", "No camera — draw with the mouse");
            else if (!tracker.HasFrame)
                _status.text = GameLocalization.Pair("Đang bật camera…", "Starting the camera…");
            else if (!tracker.HandFound && _strokes.Count == 0 && _stroke == null)
                _status.text = GameLocalization.Pair("Giơ một bàn tay lên", "Hold a hand up");
            else
                _status.text = string.Empty;
        }

        private void UpdateHand(float now)
        {
            _skeleton.Clear();
            GestureClass gesture = GestureClass.None;
            if (tracker != null && tracker.Active && !tracker.Failed && tracker.Pipeline != null)
            {
                gesture = tracker.Pipeline.State.Stable;
                if (tracker.HandFound) DrawSkeleton();
            }
            bool tracked = tracker != null && tracker.HandFound;

            // Pen: thumb and index tips together draw. Either the classifier says pinch (the state machine holds it through
            // short flicker and brief losses) or the landmarks show the tips touching (with hysteresis, so it does not
            // flicker on the threshold). A fist never draws: it is the submit gesture.
            bool pinch = !_mousePen && gesture != GestureClass.Fist &&
                         (gesture == GestureClass.Pinch || (tracked && FingersTouch(_handPen ? 0.55f : 0.4f)));
            if (pinch && tracked)
            {
                if (!_handPen) BeginStroke(tracker.PenPoint);
                else AddPoint(tracker.PenPoint, now);
                _handPen = true;
            }
            else if (_handPen && !pinch)
            {
                EndStroke();
                _handPen = false;
            }
            if (_handPen) DrawPenRing(tracker.PenPoint);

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
            _holdRing.color = fist >= open ? Gold : new Color(0.75f, 0.85f, 1f);
            _holdLabel.text = !_holdRing.enabled ? string.Empty
                : fist >= open ? GameLocalization.Pair("NỘP", "SUBMIT") : GameLocalization.Pair("XÓA", "CLEAR");
        }

        private readonly Vector2[] _square = new Vector2[21];

        /// <summary>Thumb and index tips touching, measured on the landmarks with the frame's aspect restored.</summary>
        private bool FingersTouch(float ratio)
        {
            float aspect = Mathf.Max(0.1f, _videoFitter.aspectRatio);
            var points = tracker.ViewLandmarks;
            for (int i = 0; i < _square.Length && i < points.Length; i++) _square[i] = new Vector2(points[i].x * aspect, points[i].y);
            return GestureStateMachine.LooksPinched(_square, ratio);
        }

        static readonly int[] Palm = { 0, 5, 9, 13, 17, 0 };

        /// <summary>Keeps both line textures matched to the camera frame's aspect and the panel's size.</summary>
        private void PrepareLayers()
        {
            float aspect = Mathf.Max(0.1f, _videoFitter.aspectRatio);
            float width = _videoRect.rect.width;
            _skeleton.Prepare(aspect, width);
            if (_ink.Prepare(aspect, width)) _inkRedraw = true;
        }

        private void DrawSkeleton()
        {
            var points = tracker.ViewLandmarks;
            foreach (var bone in Bones)
                for (int k = 1; k < bone.Length; k++) _skeleton.Segment(points[bone[k - 1]], points[bone[k]]);
            for (int k = 1; k < Palm.Length; k++) _skeleton.Segment(points[Palm[k - 1]], points[Palm[k]]);
            for (int i = 0; i < points.Length; i++) _skeleton.Dot(points[i], 1.3f);   // joints
            _skeleton.Dot(points[8], 2.4f);   // index tip: the cursor
        }

        private void DrawPenRing(Vector2 centre)
        {
            float aspect = Mathf.Max(0.1f, _videoFitter.aspectRatio);
            Vector2 previous = default;
            for (int i = 0; i <= 24; i++)
            {
                float a = i / 24f * Mathf.PI * 2f;
                var point = centre + new Vector2(Mathf.Cos(a) * 0.028f / aspect, Mathf.Sin(a) * 0.028f);
                if (i > 0) _skeleton.Segment(previous, point);
                previous = point;
            }
        }

        // ── drawing ───────────────────────────────────────────────────────────

        private void BeginStroke(Vector2 point)
        {
            _stroke = new List<Vector2> { point };
            _inkDrawn = 0;
            Emit(point, 3);
        }

        private void AddPoint(Vector2 point, float now)
        {
            if (_stroke == null) { BeginStroke(point); return; }
            if ((point - _stroke[_stroke.Count - 1]).sqrMagnitude < 0.003f * 0.003f) return;
            _stroke.Add(point);
            if (now >= _nextSparkle) { Emit(point, 1); _nextSparkle = now + 0.03f; }
        }

        private void EndStroke()
        {
            if (_stroke != null && _stroke.Count > 1) _strokes.Add(_stroke);
            else if (_stroke != null) _inkRedraw = true;   // a single dot is not kept: erase it
            _stroke = null;
        }

        /// <summary>Drops every stroke (the ink texture is redrawn empty).</summary>
        private void EraseStrokes()
        {
            _strokes.Clear();
            _stroke = null;
            _inkRedraw = true;
        }

        private void ClearInk()
        {
            EraseStrokes();
            ShowFeedback(GameLocalization.Pair("Đã xóa", "Cleared"), Color.white, 0.8f);
        }

        private void ResetDrawing()
        {
            EraseStrokes();
            _handPen = _mousePen = false;
            _fistHeld = _openHeld = 0f;
            _fistSpent = _openSpent = false;
            _skeleton?.Clear();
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
            if (_handPen || _mousePen) { EndStroke(); _handPen = _mousePen = false; }
            if (_strokes.Count == 0)
            {
                ShowFeedback(GameLocalization.Pair("Chưa vẽ gì cả", "Nothing drawn yet"), Color.white, 1.2f);
                return;
            }
            var match = PointCloudRecognizer.Recognize(_strokes);
            SigilShape target = _wall.Current.shape;
            bool ok = match.Valid && match.Shape == target && match.Distance <= PointCloudRecognizer.DefaultMaxDistance;
            Debug.Log($"[Hand sigil] drew {match.Shape} ({match.Distance:0.00}) for {target}: {(ok ? "match" : "no match")}", this);
            if (!ok)
            {
                EraseStrokes();
                ShowFeedback(GameLocalization.Pair("Sai ký hiệu… thử lại", "Wrong sigil… try again"), HudStyle.BloodLine, 1.6f);
                return;
            }
            string reward = _wall.RewardText();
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

        // Mouse drawing on the webcam frame (fallback, and handy without a camera).
        private void OnPenDown(PointerEventData data)
        {
            if (_closeAt >= 0f || _handPen) return;
            if (TryNormalised(data, out Vector2 point)) { _mousePen = true; BeginStroke(point); }
        }

        private void OnPenDrag(PointerEventData data)
        {
            if (_mousePen && TryNormalised(data, out Vector2 point)) AddPoint(point, Time.unscaledTime);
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
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_videoRect, data.position, data.pressEventCamera, out Vector2 local))
                return false;
            Rect rect = _videoRect.rect;
            point = new Vector2(Mathf.Clamp01((local.x - rect.xMin) / rect.width), Mathf.Clamp01((local.y - rect.yMin) / rect.height));
            return true;
        }

        // ── sparkles ──────────────────────────────────────────────────────────

        private void Emit(Vector2 normalised, int count)
        {
            Rect rect = _videoRect.rect;
            Vector2 local = new Vector2(rect.xMin + normalised.x * rect.width, rect.yMin + normalised.y * rect.height);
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

            Panel("Scrim", root, Vector2.zero, Vector2.one, new Color(0.01f, 0.01f, 0.02f, 0.86f));

            // Left: the symbol, enlarged like the QR code copy.
            Label("SigilTitle", root, new Vector2(0.04f, 0.86f), new Vector2(0.48f, 0.94f), font, 40f,
                GameLocalization.Pair("KÝ HIỆU TRÊN TƯỜNG", "THE WALL SIGIL"), TextAlignmentOptions.Center);
            var leftArea = Panel("SigilArea", root, new Vector2(0.06f, 0.16f), new Vector2(0.46f, 0.84f), Color.clear);
            var cardFrame = Panel("SigilCardFrame", leftArea, Vector2.zero, Vector2.one, new Color(0.85f, 0.82f, 0.74f, 1f));
            var cardFitter = cardFrame.gameObject.AddComponent<AspectRatioFitter>();
            cardFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            cardFitter.aspectRatio = 1f;
            _card = RawImageIn("SigilCard", cardFrame, new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.98f));

            // Right: the mirrored webcam with skeleton, ink and sparkles.
            Label("DrawTitle", root, new Vector2(0.52f, 0.86f), new Vector2(0.96f, 0.94f), font, 40f,
                GameLocalization.Pair("VẼ LẠI BẰNG TAY", "DRAW IT WITH YOUR HAND"), TextAlignmentOptions.Center);
            var rightArea = Panel("CameraArea", root, new Vector2(0.52f, 0.16f), new Vector2(0.96f, 0.84f), Color.clear);
            var videoFrame = Panel("CameraFrame", rightArea, Vector2.zero, Vector2.one, new Color(0.25f, 0.22f, 0.18f, 1f));
            _videoFitter = videoFrame.gameObject.AddComponent<AspectRatioFitter>();
            _videoFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _videoFitter.aspectRatio = 4f / 3f;
            _video = RawImageIn("Camera", videoFrame, new Vector2(0.006f, 0.008f), new Vector2(0.994f, 0.992f));
            _video.uvRect = new Rect(1f, 0f, -1f, 1f);   // mirror
            _videoRect = _video.rectTransform;
            _ghost = RawImageIn("Ghost", _videoRect, new Vector2(0.2f, 0.1f), new Vector2(0.8f, 0.9f));
            _ghost.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            _skeleton = Polyline("Skeleton", _videoRect, 13f, 4.5f, new Color(1f, 0.55f, 0.2f, 0.5f), Color.white);
            _ink = Polyline("Ink", _videoRect, 22f, 6f, new Color(1f, 0.72f, 0.25f, 0.55f), new Color(1f, 0.97f, 0.85f, 1f));
            _sparkleLayer = Panel("Sparkles", _videoRect, Vector2.zero, Vector2.one, Color.clear);
            _status = Label("Status", _videoRect, new Vector2(0f, 0.42f), new Vector2(1f, 0.58f), font, 36f, string.Empty, TextAlignmentOptions.Center);
            _feedback = Label("Feedback", _videoRect, new Vector2(0f, 0.04f), new Vector2(1f, 0.16f), font, 44f, string.Empty, TextAlignmentOptions.Center);

            var ring = new GameObject("HoldRing", typeof(RectTransform), typeof(Image));
            var ringRect = (RectTransform)ring.transform;
            ringRect.SetParent(_videoRect, false);
            ringRect.anchorMin = ringRect.anchorMax = new Vector2(0.5f, 0.5f);
            ringRect.sizeDelta = new Vector2(150f, 150f);
            _holdRing = ring.GetComponent<Image>();
            _holdRing.sprite = DotSprite();
            _holdRing.type = Image.Type.Filled;
            _holdRing.fillMethod = Image.FillMethod.Radial360;
            _holdRing.fillOrigin = (int)Image.Origin360.Top;
            _holdRing.raycastTarget = false;
            _holdRing.enabled = false;
            _holdLabel = Label("HoldLabel", ringRect, Vector2.zero, Vector2.one, font, 30f, string.Empty, TextAlignmentOptions.Center);
            _holdLabel.color = Color.black;

            var events = _video.gameObject.AddComponent<EventTrigger>();
            AddTrigger(events, EventTriggerType.PointerDown, OnPenDown);
            AddTrigger(events, EventTriggerType.Drag, OnPenDrag);
            AddTrigger(events, EventTriggerType.PointerUp, OnPenUp);
            _video.raycastTarget = true;

            // Bottom: how to play, buttons.
            _hint = Label("Hint", root, new Vector2(0.52f, 0.07f), new Vector2(0.96f, 0.15f), font, 26f,
                GameLocalization.Pair("CHỤM ngón cái + trỏ để vẽ   ·   NẮM TAY giữ 1s: nộp   ·   XÒE TAY giữ 1.5s: xóa",
                    "PINCH thumb + index to draw   ·   hold a FIST 1s: submit   ·   hold an OPEN hand 1.5s: clear"),
                TextAlignmentOptions.Center);
            _hint.color = HudStyle.TextDim;
            Button("Submit", root, new Vector2(0.06f, 0.06f), new Vector2(0.2f, 0.13f), font,
                GameLocalization.Pair("NỘP  [ENTER]", "SUBMIT  [ENTER]"), Submit);
            Button("Clear", root, new Vector2(0.21f, 0.06f), new Vector2(0.33f, 0.13f), font,
                GameLocalization.Pair("XÓA", "CLEAR"), EraseStrokes);
            Button("Leave", root, new Vector2(0.34f, 0.06f), new Vector2(0.46f, 0.13f), font,
                GameLocalization.Pair("THOÁT  [ESC]", "LEAVE  [ESC]"), Close);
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
                image.raycastTarget = name == "Scrim";   // the scrim swallows clicks meant for the world
            }
            return rect;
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

        private static void Button(string name, RectTransform parent, Vector2 min, Vector2 max, TMP_FontAsset font, string text,
            UnityEngine.Events.UnityAction onClick)
        {
            var rect = Panel(name, parent, min, max, Color.clear);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(1f, 1f, 1f, 0.06f);
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            var colors = button.colors;
            colors.highlightedColor = new Color(0.76f, 0.16f, 0.13f, 1f);
            colors.pressedColor = new Color(0.55f, 0.1f, 0.08f, 1f);
            button.colors = colors;
            button.onClick.AddListener(onClick);
            Label("Label", rect, Vector2.zero, Vector2.one, font, 30f, text, TextAlignmentOptions.Center);
        }

        /// <summary>Soft round dot, used for sparkles and the hold ring.</summary>
        private static Sprite DotSprite()
        {
            if (_dotSprite != null) return _dotSprite;
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                float a = Mathf.Clamp01(1f - d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * a * a));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            _dotSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            _dotSprite.hideFlags = HideFlags.DontSave;
            return _dotSprite;
        }
    }
}
