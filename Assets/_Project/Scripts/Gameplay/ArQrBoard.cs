using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.AR;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using UnityEngine;
using UnityEngine.UI;
using ZXing;
using ZXing.QrCode;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// A small QR code stuck on a surface of the map (no board, no text) that only darkens the surface, so it is easy to miss.
    /// Every shift it moves to one of the hand-picked ArQrSpot places of its group (tenth floor or schoolyard); the code
    /// carries that spot's zone id, so the phone opens the mini map of the place where the code was found.
    /// [E] shows a clean black-on-white copy full screen for the phone to scan. In the mobile game the code opens the AR
    /// exorcism on this phone instead (MobileArMinigame); once played it is gone for the rest of the shift.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ArQrBoard : MonoBehaviour, IInteractable
    {
        [Tooltip("Zone names for the full-screen caption.")]
        [SerializeField] private ArAreaCatalog catalog;
        [Tooltip("tang-10 or san-truong: the code only uses ArQrSpot places of this group.")]
        [SerializeField] private string group = "tang-10";
        [SerializeField] private ShiftEventChannel shiftEvents;
        [SerializeField] private Renderer codeSurface;
        [SerializeField, Range(0.15f, 0.6f)] private float size = 0.3f;
        [SerializeField, Min(1f)] private float closeDistance = 4.5f;
        [Tooltip("How much the code's squares darken the surface under them (0 = invisible, 1 = black).")]
        [SerializeField, Range(0.1f, 0.9f)] private float darkness = 0.45f;

        [SerializeField, HideInInspector] private string areaId = "phong-hoc-north-b";
        [SerializeField, HideInInspector] private string areaName = "Phòng học North B";

        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static ArQrBoard _shown;
        private static GameObject _overlay;
        private static RawImage _overlayImage;
        private static Text _overlayText;

        private Texture2D _decal;
        private Texture2D _sharp;
        private Transform _viewer;
        private ArQrSpot _spot;
        private bool _placed;   // placed for this shift (hidden until then)

        public string AreaId => areaId;
        public string AreaName => areaName;
        public string Group => group;
        /// <summary>Placed at this shift's spot (codes stay hidden until the shift starts).</summary>
        public bool Placed => _placed;
        public float HoldDuration => 0f;
        public string InteractionPrompt => !isActiveAndEnabled ? string.Empty
            : MobilePlatform.IsMobile ? GameLocalization.Pair("Mở nhiệm vụ AR", "Open the AR task")
            : _shown == this
            ? GameLocalization.Pair("[E] Đóng mã AR", "[E] Close AR code")
            : GameLocalization.Pair("[E] Xem mã nhiệm vụ AR", "[E] Show AR task code");

        /// <summary>Text encoded in the QR code. While the Docker sync is connected it also carries the shift session and server.</summary>
        public string Payload
        {
            get
            {
                var sync = ArSyncHost.Instance;
                return sync != null && sync.Online && !string.IsNullOrEmpty(sync.Server)
                    ? new ArQrPayload(areaId, sync.SessionId, sync.Server).ToString()
                    : new ArQrPayload(areaId).ToString();
            }
        }

        public ArQrSpot CurrentSpot => _spot;

        public void Configure(ArAreaCatalog areas, string areaGroup, ShiftEventChannel events, Renderer surface)
        {
            catalog = areas;
            group = areaGroup;
            shiftEvents = events;
            codeSurface = surface;
        }

        private void OnEnable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged += OnPhaseChanged;
            ArSyncHost.Changed += OnSyncChanged;
            ArSyncHost.RewardPaid += ApplyRewardLock;
            GameLocalization.Changed += OnLanguageChanged;
        }

        /// <summary>The open full-screen code follows a language switch.</summary>
        private void OnLanguageChanged()
        {
            if (_shown == this) WriteOverlayText();
        }

        private void OnSyncChanged()
        {
            if (_spot == null) return;
            bool wasShown = _shown == this;
            RefreshTextures();
            if (wasShown) Show();
        }

        /// <summary>
        /// The code is placed once per shift, when it starts (OnPhaseChanged): before that the save and today's seed may
        /// not be loaded yet, so a placement made here would move a moment later. Until then it is hidden.
        /// </summary>
        private void Start()
        {
            var shift = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            if (shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS) Relocate();
            else ApplyRewardLock();
        }

        private void OnDisable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged -= OnPhaseChanged;
            ArSyncHost.Changed -= OnSyncChanged;
            ArSyncHost.RewardPaid -= ApplyRewardLock;
            GameLocalization.Changed -= OnLanguageChanged;
            if (_shown == this) Hide();
        }

        private void OnDestroy()
        {
            if (_decal != null) Destroy(_decal);
            if (_sharp != null) Destroy(_sharp);
        }

        private void OnPhaseChanged(ShiftPhase phase)
        {
            if (phase == ShiftPhase.IN_PROGRESS) Relocate();
        }

        public void Interact(GameObject interactor)
        {
            if (MobilePlatform.IsMobile)
            {
                if (!UsedThisShift) MobileArMinigame.TryLaunch(this);
                return;
            }
            if (_shown == this)
            {
                Hide();
                return;
            }
            _viewer = interactor != null ? interactor.transform : null;
            Show();
        }

        private void Update()
        {
            if (_shown != this) return;
            if (_viewer == null || (_viewer.position - transform.position).sqrMagnitude > closeDistance * closeDistance)
                Hide();
        }

        // ── placement ─────────────────────────────────────────────────────────

        /// <summary>
        /// Moves the code to today's ArQrSpot of its group: picked from the run's seed and the day (the same after
        /// reloading a save), never the spot of the day before.
        /// </summary>
        public bool Relocate()
        {
            var spots = FindObjectsByType<ArQrSpot>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(s => s.group == group && !string.IsNullOrEmpty(s.areaId)).OrderBy(s => s.name).ToList();
            if (spots.Count == 0)
            {
                Debug.LogWarning($"[AR QR] No ArQrSpot for group '{group}'.", this);
                return false;
            }
            var run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            int day = run != null ? Mathf.Max(1, run.currentDay) : 1;
            int seed = run?.canScheduleSeed ?? 0;
            int index = SpotIndex(seed, day, spots.Count);
            if (spots.Count > 1 && day > 1 && index == SpotIndex(seed, day - 1, spots.Count)) index = (index + 1) % spots.Count;
            if (_placed && spots[index] == _spot) return true;   // already there today
            PlaceAt(spots[index]);
            return true;
        }

        /// <summary>Today's spot of a group: the same for a run and day, different between groups.</summary>
        private int SpotIndex(int seed, int day, int count)
        {
            int groupHash = 0;
            foreach (char c in group ?? string.Empty) groupHash = unchecked(groupHash * 31 + c);
            return new System.Random(unchecked(seed * 31 + day * 7919 + groupHash)).Next(count);
        }

        public void PlaceAt(ArQrSpot spot)
        {
            if (_shown == this) Hide();
            _spot = spot;
            _placed = true;
            areaId = spot.areaId;
            var zone = catalog != null ? catalog.Find(spot.areaId) : null;
            areaName = zone != null ? zone.displayName : spot.areaId;
            // The spot's +Z points into the surface; the Quad faces -Z, i.e. out of it. Lift it 4 mm against z-fighting.
            transform.SetPositionAndRotation(spot.transform.position - spot.transform.forward * 0.004f, spot.transform.rotation);
            transform.localScale = Vector3.one * size;
            RefreshTextures();
            ApplyRewardLock();
#if UNITY_EDITOR
            Debug.Log($"[AR QR] {name}: {areaName} ({areaId}) at spot '{spot.name}' {spot.transform.position}", this);
#endif
        }

        /// <summary>
        /// After today's AR reward is paid (ArSyncHost, one per day) every code disappears until the next shift, so the
        /// minigame cannot be replayed for money: no decal and nothing to interact with. Before the shift starts the code
        /// is not placed yet and stays hidden too.
        /// </summary>
        /// <summary>The AR task is done for this shift: the PC reward was paid, or (mobile) the minigame was played.</summary>
        public static bool UsedThisShift
        {
            get
            {
                if (ArSyncHost.CodesHiddenToday) return true;
                if (!MobilePlatform.IsMobile) return false;
                var run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
                return run != null && run.arRewardDay == Mathf.Max(1, run.currentDay);
            }
        }

        /// <summary>Every code re-checks whether it is still shown this shift.</summary>
        public static void RefreshAll()
        {
            foreach (var board in FindObjectsByType<ArQrBoard>(FindObjectsInactive.Include, FindObjectsSortMode.None)) board.ApplyRewardLock();
        }

        private void ApplyRewardLock()
        {
            bool hidden = !_placed || UsedThisShift;
            if (codeSurface != null) codeSurface.enabled = !hidden;
            foreach (var trigger in GetComponents<Collider>()) trigger.enabled = !hidden;
            if (hidden && _shown == this) Hide();
        }

        private void RefreshTextures()
        {
            if (_decal != null) Destroy(_decal);
            if (_sharp != null) Destroy(_sharp);
            _decal = MakeQrTexture(Payload, 256, transparentLight: true);
            _sharp = null;   // made on demand for the full-screen view
            if (codeSurface == null) return;
            var block = new MaterialPropertyBlock();
            block.SetTexture(BaseMap, _decal);
            block.SetTexture(MainTex, _decal);
            // Translucent black: the squares only darken the surface underneath, so they take its colour and texture.
            var modules = new Color(0f, 0f, 0f, darkness);
            block.SetColor(BaseColor, modules);
            block.SetColor(ColorId, modules);
            codeSurface.SetPropertyBlock(block);
        }

        // ── full-screen view ──────────────────────────────────────────────────

        private void Show()
        {
            EnsureOverlay();
            if (_sharp == null) _sharp = MakeQrTexture(Payload, 512);
            _shown = this;
            _overlayImage.texture = _sharp;
            WriteOverlayText();
            _overlay.SetActive(true);
        }

        private void WriteOverlayText()
        {
            if (_overlayText == null) return;
            var sync = ArSyncHost.Instance;
            bool online = sync != null && sync.Online && !string.IsNullOrEmpty(sync.Server);
            string syncLine = online
                ? GameLocalization.Pair($"Đồng bộ với điện thoại: ca {sync.SessionId} ({sync.Server})",
                                        $"Synced with the phone: shift {sync.SessionId} ({sync.Server})")
                : GameLocalization.Pair("Chơi riêng trên điện thoại (máy chủ đồng bộ chưa chạy)",
                                        "Phone plays on its own (sync server not running)");
            _overlayText.text = GameLocalization.Pair(
                $"NHIỆM VỤ AR – {GameLocalization.Text(areaName)}\nMở app Night Shift AR trên điện thoại và quét mã này.\n{syncLine}\n[E] để đóng",
                $"AR TASK – {GameLocalization.Text(areaName)}\nOpen the Night Shift AR app on your phone and scan this code.\n{syncLine}\n[E] to close");
        }

        private static void Hide()
        {
            _shown = null;
            if (_overlay != null) _overlay.SetActive(false);
        }

        /// <param name="transparentLight">Light modules fully transparent, dark modules white (to be tinted): the in-world decal.</param>
        public static Texture2D MakeQrTexture(string text, int size, bool keepReadable = false, bool transparentLight = false)
        {
            var writer = new BarcodeWriterPixelData
            {
                Format = BarcodeFormat.QR_CODE,
                Options = new QrCodeEncodingOptions { Width = size, Height = size, Margin = transparentLight ? 0 : 2, ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M },
            };
            var pixels = writer.Write(text);
            var texture = new Texture2D(pixels.Width, pixels.Height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = "AR QR " + text,
            };
            // ZXing rows are top-down; Unity textures are bottom-up.
            var flipped = new byte[pixels.Pixels.Length];
            int row = pixels.Width * 4;
            for (int y = 0; y < pixels.Height; y++)
                System.Buffer.BlockCopy(pixels.Pixels, y * row, flipped, (pixels.Height - 1 - y) * row, row);
            if (transparentLight)
                for (int i = 0; i < flipped.Length; i += 4)
                {
                    bool dark = flipped[i] < 128;
                    flipped[i] = flipped[i + 1] = flipped[i + 2] = 255;
                    flipped[i + 3] = dark ? (byte)255 : (byte)0;
                }
            texture.LoadRawTextureData(flipped);
            texture.Apply(false, !keepReadable);
            return texture;
        }

        private static void EnsureOverlay()
        {
            if (_overlay != null) return;
            _overlay = new GameObject("AR QR Overlay", typeof(RectTransform));
            DontDestroyOnLoad(_overlay);
            var canvas = _overlay.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = _overlay.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;

            var dim = new GameObject("Dim", typeof(RectTransform), typeof(Image));
            dim.transform.SetParent(_overlay.transform, false);
            var dimRect = (RectTransform)dim.transform;
            dimRect.anchorMin = Vector2.zero;
            dimRect.anchorMax = Vector2.one;
            dimRect.offsetMin = dimRect.offsetMax = Vector2.zero;
            dim.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.75f);
            dim.GetComponent<Image>().raycastTarget = false;

            var image = new GameObject("Code", typeof(RectTransform), typeof(RawImage));
            image.transform.SetParent(_overlay.transform, false);
            var imageRect = (RectTransform)image.transform;
            imageRect.anchorMin = imageRect.anchorMax = new Vector2(0.5f, 0.56f);
            imageRect.sizeDelta = new Vector2(720f, 720f);
            _overlayImage = image.GetComponent<RawImage>();
            _overlayImage.raycastTarget = false;

            var label = new GameObject("Text", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(_overlay.transform, false);
            var labelRect = (RectTransform)label.transform;
            labelRect.anchorMin = new Vector2(0.1f, 0.02f);
            labelRect.anchorMax = new Vector2(0.9f, 0.2f);
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            _overlayText = label.GetComponent<Text>();
            _overlayText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _overlayText.fontSize = 36;
            _overlayText.alignment = TextAnchor.MiddleCenter;
            _overlayText.color = Color.white;
            _overlayText.raycastTarget = false;
            _overlay.SetActive(false);
        }
    }
}
