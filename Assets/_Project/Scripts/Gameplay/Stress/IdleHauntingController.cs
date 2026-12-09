using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Short, spatial hauntings when an active player stops interacting with the game.</summary>
    [DisallowMultipleComponent]
    public sealed class IdleHauntingController : MonoBehaviour
    {
        private enum Haunting { Laughter, Whispers, Knocks, Footsteps, Static, Writing }

        [Header("Gameplay references")]
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private PlayerController player;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private StressSystem stress;
        [SerializeField] private AbnormalEventDirector director;

        [Header("Idle timing (gameplay seconds)")]
        [SerializeField, Min(5f)] private float idleThreshold = 60f;
        [SerializeField] private Vector2 repeatInterval = new Vector2(20f, 35f);
        [SerializeField] private Vector2 effectDuration = new Vector2(3f, 6f);

        [Header("Presentation assets")]
        [SerializeField] private AudioClip laughter;
        [SerializeField] private AudioClip whispers;
        [SerializeField] private AudioClip knocks;
        [SerializeField] private AudioClip footsteps;
        [SerializeField] private TMP_FontAsset writingFont;
        [SerializeField, Range(0f, 1f)] private float soundVolume = 0.55f;

        private float _idleSeconds;
        private float _nextEventAt;
        private float _effectRemaining;
        private int _lastHaunting = -1;
        private AudioSource _audio;
        private GameObject _visual;
        private RawImage _noiseImage;
        private Texture2D _noiseTexture;
        private Color32[] _noisePixels;
        private float _nextNoiseUpdate;
        private Material _dripMaterial;
        private bool _reserved;
        private Vector3 _previousPosition;
        private Quaternion _previousLook;
        private bool _poseCaptured;
        private bool _wasGameplayEligible;

        public float IdleSeconds => _idleSeconds;
        public bool IsHaunting => _effectRemaining > 0f;

        private void Awake()
        {
            if (bootstrapper == null) bootstrapper = NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();
            if (player == null) player = NightShiftJanitor.Core.SceneLookup.Find<PlayerController>();
            if (shift == null) shift = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            if (stress == null) stress = NightShiftJanitor.Core.SceneLookup.Find<StressSystem>();
            if (director == null) director = NightShiftJanitor.Core.SceneLookup.Find<AbnormalEventDirector>();
            if (playerCamera == null && player != null) playerCamera = player.GetComponentInChildren<Camera>();
            _nextEventAt = idleThreshold;
        }

        private bool GameplayEligible => bootstrapper != null && bootstrapper.IsGameplayActive
            && !bootstrapper.IsGameplayPaused && Time.timeScale > 0f && !AudioListener.pause
            && player != null && playerCamera != null && playerCamera.isActiveAndEnabled
            && (shift == null || (shift.CurrentPhase == ShiftPhase.IN_PROGRESS && !shift.DevPaused))
            && (stress == null || stress.CurrentLevel != StressLevel.Fainted);

        private void Update()
        {
            bool eligible = GameplayEligible;
            if (!eligible)
            {
                if (_wasGameplayEligible || IsHaunting) ResetIdle();
                _wasGameplayEligible = false;
                _poseCaptured = false;
                return;
            }
            _wasGameplayEligible = true;
            if (HasPlayerActivity())
            {
                ResetIdle();
                return;
            }

            _idleSeconds += Time.unscaledDeltaTime;
            if (IsHaunting)
            {
                _effectRemaining -= Time.unscaledDeltaTime;
                UpdateStatic();
                if (_effectRemaining <= 0f) EndHaunting();
                return;
            }
            if (_idleSeconds < _nextEventAt) return;
            if (director != null && !director.TryReserveExternalEncounter(this))
            {
                _nextEventAt = _idleSeconds + 2f;
                return;
            }
            _reserved = director != null;
            StartHaunting();
            _nextEventAt = _idleSeconds + Random.Range(repeatInterval.x, Mathf.Max(repeatInterval.x, repeatInterval.y));
        }

        private bool HasPlayerActivity()
        {
            PlayerInputs input = PlayerInputs.Instance;
            bool active = input != null && (input.MoveInput.sqrMagnitude > 0.001f
                || input.LookInput.sqrMagnitude > 0.01f || input.IsInteractHeld || input.SprintHeld);
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            Gamepad pad = Gamepad.current;
            active |= keyboard != null && keyboard.anyKey.isPressed;
            active |= TouchControls.AnyTouchHeld;
            active |= mouse != null && (mouse.delta.ReadValue().sqrMagnitude > 0.25f
                || mouse.scroll.ReadValue().sqrMagnitude > 0f || mouse.leftButton.isPressed
                || mouse.rightButton.isPressed || mouse.middleButton.isPressed);
            active |= pad != null && (pad.leftStick.ReadValue().sqrMagnitude > 0.02f
                || pad.rightStick.ReadValue().sqrMagnitude > 0.02f || pad.buttonSouth.isPressed
                || pad.buttonEast.isPressed || pad.buttonNorth.isPressed || pad.buttonWest.isPressed
                || pad.leftTrigger.isPressed || pad.rightTrigger.isPressed || pad.dpad.ReadValue().sqrMagnitude > 0f);
            Vector3 position = player.transform.position;
            Quaternion look = playerCamera.transform.rotation;
            if (_poseCaptured) active |= (position - _previousPosition).sqrMagnitude > 0.0004f
                || Quaternion.Angle(look, _previousLook) > 0.15f;
            _previousPosition = position;
            _previousLook = look;
            _poseCaptured = true;
            return active;
        }

        private void ResetIdle()
        {
            _idleSeconds = 0f;
            _nextEventAt = Mathf.Max(5f, idleThreshold);
            EndHaunting();
        }

        private void StartHaunting()
        {
            int index = Random.Range(0, _lastHaunting < 0 ? 6 : 5);
            if (_lastHaunting >= 0 && index >= _lastHaunting) index++;
            _lastHaunting = index;
            _effectRemaining = Random.Range(effectDuration.x, Mathf.Max(effectDuration.x, effectDuration.y));
            switch ((Haunting)index)
            {
                case Haunting.Laughter: PlaySpatial(laughter, false); break;
                case Haunting.Whispers: PlaySpatial(whispers, false); break;
                case Haunting.Knocks: PlaySpatial(knocks, false); break;
                case Haunting.Footsteps: PlaySpatial(footsteps, true); break;
                case Haunting.Static: CreateStatic(); break;
                case Haunting.Writing:
                    if (!CreateWriting()) PlaySpatial(whispers, false);
                    break;
            }
        }

        private void PlaySpatial(AudioClip clip, bool loop)
        {
            if (clip == null) return;
            if (_audio == null)
            {
                GameObject sound = new GameObject("IdleHauntingSound");
                sound.transform.SetParent(transform, false);
                _audio = sound.AddComponent<AudioSource>();
                _audio.playOnAwake = false;
                _audio.spatialBlend = 1f;
                _audio.rolloffMode = AudioRolloffMode.Linear;
                _audio.minDistance = 1f;
                _audio.maxDistance = 12f;
                _audio.dopplerLevel = 0f;
                _audio.priority = 100;
            }
            Vector3 direction = Quaternion.AngleAxis(Random.Range(100f, 260f), Vector3.up)
                * Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up).normalized;
            _audio.transform.position = playerCamera.transform.position + direction * Random.Range(2f, 4f);
            _audio.clip = clip;
            _audio.loop = loop;
            _audio.pitch = Random.Range(0.88f, 1.02f);
            _audio.volume = soundVolume;
            _audio.Play();
        }

        private void CreateStatic()
        {
            _visual = new GameObject("IdleRetroStatic", typeof(Canvas), typeof(CanvasGroup));
            Canvas canvas = _visual.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 120;
            CanvasGroup group = _visual.GetComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            GameObject image = new GameObject("PixelNoise", typeof(RectTransform), typeof(RawImage));
            image.transform.SetParent(_visual.transform, false);
            _noiseImage = image.GetComponent<RawImage>();
            _noiseImage.raycastTarget = false;
            _noiseImage.rectTransform.anchorMin = Vector2.zero;
            _noiseImage.rectTransform.anchorMax = Vector2.one;
            _noiseImage.rectTransform.offsetMin = _noiseImage.rectTransform.offsetMax = Vector2.zero;
            if (_noiseTexture == null)
            {
                _noiseTexture = new Texture2D(256, 144, TextureFormat.RGBA32, false);
                _noiseTexture.filterMode = FilterMode.Point;
                _noiseTexture.wrapMode = TextureWrapMode.Repeat;
                _noisePixels = new Color32[256 * 144];
            }
            _noiseImage.texture = _noiseTexture;
            _nextNoiseUpdate = 0f;
            _effectRemaining = Mathf.Min(_effectRemaining, 1.6f);
            UpdateStatic();
        }

        private void UpdateStatic()
        {
            if (_noiseImage == null || Time.unscaledTime < _nextNoiseUpdate) return;
            _nextNoiseUpdate = Time.unscaledTime + 0.07f;
            int tear = Random.Range(0, 144);
            for (int y = 0; y < 144; y++)
                for (int x = 0; x < 256; x++)
                {
                    byte value = (byte)Random.Range(0, 256);
                    byte alpha = (byte)(Mathf.Abs(y - tear) < 2 ? 155 : (y % 3 == 0 ? 48 : 22));
                    _noisePixels[y * 256 + x] = new Color32(value, value, value, alpha);
                }
            _noiseTexture.SetPixels32(_noisePixels);
            _noiseTexture.Apply(false);
            _noiseImage.uvRect = new Rect(Random.Range(-0.1f, 0.1f), 0f, 1f, 1f);
        }

        private bool CreateWriting()
        {
            RaycastHit wall = default;
            bool found = false;
            float writingScale = 1f;
            for (int i = 0; i < 18; i++)
            {
                float yaw = i == 0 ? 0f : Random.Range(-70f, 70f);
                Vector3 direction = Quaternion.AngleAxis(yaw, Vector3.up) * playerCamera.transform.forward;
                if (!Physics.Raycast(playerCamera.transform.position, direction, out RaycastHit hit,
                    7f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(hit.normal.y) > 0.2f || hit.distance < 1f
                    || hit.collider.transform.IsChildOf(player.transform) || hit.collider.bounds.size.y < 1.4f) continue;
                if (!TryVisibleWritingPatch(hit, out writingScale)) continue;
                wall = hit;
                found = true;
                break;
            }
            if (!found || writingFont == null) return false;
            _visual = new GameObject("IdleBloodWriting");
            _visual.transform.SetPositionAndRotation(wall.point + wall.normal * 0.025f,
                Quaternion.LookRotation(-wall.normal, Vector3.up));
            _visual.transform.localScale = Vector3.one * writingScale;
            TextMeshPro text = _visual.AddComponent<TextMeshPro>();
            text.font = writingFont;
            string[] phrases = { "PLAY WITH ME :)", "I SEE YOU", "DON'T LEAVE", "BEHIND YOU" };
            text.text = phrases[Random.Range(0, phrases.Length)];
            text.color = new Color(0.48f, 0.008f, 0.012f, 1f);
            text.alignment = TextAlignmentOptions.Center;
            text.rectTransform.sizeDelta = new Vector2(2.4f, 0.7f);
            text.enableAutoSizing = true;
            text.fontSizeMin = 1f;
            text.fontSizeMax = 6f;
            text.fontSize = 6f;
            text.ForceMeshUpdate();
            if (_dripMaterial == null)
            {
                _dripMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                _dripMaterial.color = text.color;
            }
            for (int i = 0; i < 14; i++)
            {
                GameObject drip = new GameObject("BloodDrip");
                drip.transform.SetParent(_visual.transform, false);
                LineRenderer line = drip.AddComponent<LineRenderer>();
                line.sharedMaterial = _dripMaterial;
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.startWidth = Random.Range(0.008f, 0.018f);
                line.endWidth = 0.002f;
                float x = Random.Range(-1.05f, 1.05f);
                line.SetPosition(0, new Vector3(x, -0.08f, -0.003f));
                line.SetPosition(1, new Vector3(x + Random.Range(-0.02f, 0.02f), -Random.Range(0.13f, 0.43f), -0.003f));
            }
            return true;
        }

        private bool TryVisibleWritingPatch(RaycastHit wall, out float scale)
        {
            Vector3 right = Vector3.Cross(Vector3.up, wall.normal).normalized;
            for (scale = 1f; scale >= 0.49f; scale -= 0.125f)
            {
                bool fits = true;
                for (int row = -1; row <= 1 && fits; row++)
                    for (int column = -1; column <= 1; column++)
                    {
                        Vector3 point = wall.point + right * (column * 1.25f * scale) + Vector3.up * (row * 0.55f * scale);
                        if (!wall.collider.Raycast(new Ray(point + wall.normal * 0.2f, -wall.normal), out _, 0.4f))
                        { fits = false; break; }
                        Vector3 visiblePoint = point + wall.normal * 0.03f;
                        Vector3 viewport = playerCamera.WorldToViewportPoint(visiblePoint);
                        Vector3 direction = visiblePoint - playerCamera.transform.position;
                        if (viewport.z <= 0f || viewport.x < 0.03f || viewport.x > 0.97f
                            || viewport.y < 0.04f || viewport.y > 0.96f
                            || Physics.Raycast(playerCamera.transform.position, direction.normalized, direction.magnitude - 0.01f,
                                ~0, QueryTriggerInteraction.Ignore))
                        { fits = false; break; }
                    }
                if (fits) return true;
            }
            return false;
        }

        private void EndHaunting()
        {
            _effectRemaining = 0f;
            if (_audio != null) _audio.Stop();
            if (_visual != null) { _visual.SetActive(false); Destroy(_visual); }
            _visual = null;
            _noiseImage = null;
            if (_reserved && director != null) director.ReleaseExternalEncounter(this);
            _reserved = false;
        }

        private void OnDisable() { ResetIdle(); _poseCaptured = false; }
        private void OnDestroy()
        {
            EndHaunting();
            if (_noiseTexture != null) Destroy(_noiseTexture);
            if (_dripMaterial != null) Destroy(_dripMaterial);
        }
    }
}
