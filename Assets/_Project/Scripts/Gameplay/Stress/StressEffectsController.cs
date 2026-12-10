using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Video;
using NightShiftJanitor.UI;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DisallowMultipleComponent]
    public sealed class StressEffectsController : MonoBehaviour
    {
        private static readonly int BlurStrengthId = Shader.PropertyToID("_StressVisionBlurStrength");
        private static readonly int BlurRadiusId = Shader.PropertyToID("_StressVisionBlurRadiusPixels");
        private static readonly int DistortionStrengthId = Shader.PropertyToID("_StressVisionDistortionStrength");
        private static readonly int DistortionAmplitudeId = Shader.PropertyToID("_StressVisionDistortionAmplitude");
        private static readonly int DistortionTimeId = Shader.PropertyToID("_StressVisionDistortionTime");
        private static readonly int DistortionSpeedId = Shader.PropertyToID("_StressVisionDistortionSpeed");

        [Header("References")]
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private PlayerController playerController;
        [SerializeField] private PlayerInputs playerInputs;
        [SerializeField] private AudioSource breathingAudioSource = null;
        [SerializeField] private AudioSource heartbeatAudioSource = null;
        [SerializeField] private AudioClip breathingClip = null;
        [SerializeField] private AudioClip heartbeatClip = null;
        [SerializeField] private FullScreenPassRendererFeature[] stressVisionFeatures;
        [SerializeField] private CanvasGroup blinkOverlay = null;
        [SerializeField] private CanvasGroup gameOverPanel = null;

        [Header("Stress thresholds (effects start strictly above the threshold)")]
        [SerializeField, Min(0)] private int breathingThreshold = 50;
        [SerializeField, Min(0)] private int narrowedFovThreshold = 80;
        [SerializeField, Min(0)] private int stressVisionThreshold = 90;
        [SerializeField, Min(1)] private int faintedThreshold = 100;

        [Header("Effect stacking (strict > thresholds; keep tiers ascending: 50 < 80 < 90)")]
        [SerializeField, Tooltip("At stress > 80, also keep the breathing effect from the > 50 tier.")]
        private bool includeBreathingAtNarrowedFovTier = true;
        [SerializeField, Tooltip("At stress > 90, also keep the breathing effect from the > 50 tier.")]
        private bool includeBreathingAtStressVisionTier = true;
        [SerializeField, Tooltip("At stress > 90, also keep heartbeat and narrowed FOV from the > 80 tier.")]
        private bool includeHeartbeatAndFovAtStressVisionTier = true;

        [Header("Audio")]
        [SerializeField, Range(0f, 1f)] private float breathingVolume = 0.75f;
        [SerializeField, Range(0f, 1f)] private float heartbeatVolume = 1f;
        [SerializeField] private ShiftTimeManager heartbeatShift;
        [SerializeField] private SmillyChaseEncounter nightHunt;
        private bool _useMenuGameOver;
        private bool _gameplaySessionActive;
        [SerializeField, Min(0f)] private float breathingFadeSeconds = 0.6f;
        [SerializeField, Min(0f)] private float heartbeatFadeSeconds = 0.4f;

        [Header("Field of view")]
        [SerializeField, Range(1f, 179f)] private float highStressFieldOfView = 40f;
        [SerializeField, Min(0f)] private float fieldOfViewTransitionSeconds = 0.8f;

        [Header("Stress vision")]
        [SerializeField] private bool enableStressBlur = true;
        [SerializeField] private bool enableStressDistortion = true;
        [SerializeField, Range(0f, 1f)] private float stressBlurStrength = 0.4f;
        [SerializeField, Min(0f), Tooltip("Blur radius at full strength, in pixels at 1080p.")]
        private float stressBlurRadiusPixels = 18f;
        [SerializeField, Min(0f), Tooltip("Maximum smooth UV warp amount.")]
        private float distortionAmplitude = 0.012f;
        [SerializeField, Min(0f)] private float distortionSpeed = 0.7f;
        [SerializeField, Min(0f)] private float stressVisionFadeSeconds = 0.8f;

        [Header("Game over sequence")]
        [SerializeField, Min(0f)] private float fallDurationSeconds = 1.2f;
        [Tooltip("Swaying and drooping eyelids before a stress faint collapses.")]
        [SerializeField, Min(0f)] private float faintDizzySeconds = 1.4f;
        [Tooltip("Lying on the floor while the eyes close, before the black.")]
        [SerializeField, Min(0f)] private float faintLyingSeconds = 1.1f;
        [SerializeField, Min(0f)] private float finalFadeSeconds = 0.45f;

        private float _normalFieldOfView;
        private float _fieldOfViewTransitionStart;
        private float _fieldOfViewTransitionElapsed;
        private float _currentBlurStrength;
        private float _currentDistortionStrength;
        private float _targetBlurStrength;
        private float _targetDistortionStrength;
        private float _breathingCurrentVolume;
        private float _heartbeatCurrentVolume;
        private bool _breathingTargetActive;
        private bool _heartbeatTargetActive;
        private bool _fovTargetActive;
        private bool _faintSequenceStarted;
        private bool _gameplayPaused;
        private float _distortionTime;

        public void SetGameplayPaused(bool paused)
        {
            _gameplayPaused = paused;
            if (paused)
            {
                _heartbeatTargetActive = false;
                StopAudio(heartbeatAudioSource, ref _heartbeatCurrentVolume);
            }
        }
        private bool _gameOverVisible;
        private bool _capturedTimeScale;
        private bool _playerControllerWasEnabled;
        private bool _playerInputsWereEnabled;
        private float _previousTimeScale;
        private Quaternion _cameraRotationBeforeFall;
        private Vector3 _cameraPositionBeforeFall;
        private Coroutine _faintSequence;

        public bool IsBreathingActive => _breathingTargetActive;
        public bool IsHeartbeatActive => _heartbeatTargetActive;
        public bool IsFovNarrowed => _fovTargetActive;
        public bool IsStressVisionActive => _targetBlurStrength > 0f || _targetDistortionStrength > 0f;
        public bool IsFaintSequenceStarted => _faintSequenceStarted;
        public bool IsGameOverVisible => _gameOverVisible;
        /// <summary>The death hint in the current language: translated when read, so a language switch between the
        /// death and the game-over screen (or a menu rebuild that reads it again) shows the right words.</summary>
        public string GameOverHint => _gameOverHint.Resolve();
        private DeathHintText _gameOverHint;

        /// <summary>A death hint kept as its source (both wordings), translated only when it is shown.</summary>
        private readonly struct DeathHintText
        {
            private readonly string _vietnamese, _english;
            public DeathHintText(string vietnamese, string english) { _vietnamese = vietnamese; _english = english; }
            public string Resolve() => _vietnamese == null ? null : GameLocalization.Pair(_vietnamese, _english);
        }

        public void UseMenuGameOver() => _useMenuGameOver = true;

        public void SetGameplaySessionActive(bool active)
        {
            _gameplaySessionActive = active;
            if (active && stressSystem != null) EvaluateStress(stressSystem.CurrentStress);
        }
        public float CurrentBlurStrength => _currentBlurStrength;

        /// <summary>
        /// Hides the fallback "GAME OVER" text panel once the menu's own game-over screen takes over,
        /// so only one message is visible. The black fade overlay and game-over state are kept.
        /// </summary>
        public void HandOffGameOverToMenu()
        {
            SetCanvasGroup(gameOverPanel, 0f, false);
        }
        public float CurrentDistortionStrength => _currentDistortionStrength;

        private void Awake()
        {
            stressSystem ??= GetComponent<StressSystem>();
            if (heartbeatShift == null) heartbeatShift = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            playerController ??= GetComponent<PlayerController>();
            playerInputs ??= GetComponent<PlayerInputs>();

            if (playerCamera == null)
            {
                PlayerLook playerLook = GetComponent<PlayerLook>();
                if (playerLook != null && playerLook.PlayerCamera != null)
                {
                    playerCamera = playerLook.PlayerCamera.GetComponent<Camera>();
                }

                playerCamera ??= GetComponentInChildren<Camera>();
            }

            if (playerCamera != null)
            {
                _normalFieldOfView = playerCamera.fieldOfView;
                _fieldOfViewTransitionStart = _normalFieldOfView;
            }

            ConfigureAudioSource(breathingAudioSource, breathingClip);
            ConfigureAudioSource(heartbeatAudioSource, heartbeatClip);
            ResolveStressVisionFeaturesIfNeeded();
            SetStressVisionFeaturesActive(false);
            SetStressVisionGlobals(0f, 0f);
            SetCanvasGroup(blinkOverlay, 0f, false);
            SetCanvasGroup(gameOverPanel, 0f, false);
            Shader.SetGlobalFloat(BlurRadiusId, stressBlurRadiusPixels);
            Shader.SetGlobalFloat(DistortionSpeedId, distortionSpeed);
        }

        private void OnEnable()
        {
            if (stressSystem == null)
            {
                stressSystem = GetComponent<StressSystem>();
            }

            if (stressSystem != null)
            {
                stressSystem.StressChanged += HandleStressChanged;
                stressSystem.Fainted += HandleFainted;
                if (stressSystem.IsReady)
                {
                    EvaluateStress(stressSystem.CurrentStress);
                }
            }
        }

        private void Start()
        {
            EvaluateStress(stressSystem != null ? stressSystem.CurrentStress : 0);
        }

        private void Update()
        {
            if (_gameplayPaused)
                return;
            float deltaTime = Time.unscaledDeltaTime;
            _heartbeatTargetActive = !_faintSequenceStarted && (nightHunt == null || !nightHunt.HasNightHeartbeat) &&
                heartbeatShift != null &&
                heartbeatShift.CurrentPhase == ShiftPhase.IN_PROGRESS;
            UpdateAudio(breathingAudioSource, _breathingTargetActive, breathingVolume, breathingFadeSeconds, ref _breathingCurrentVolume, deltaTime);
            float normalizedStress = stressSystem != null ? stressSystem.NormalizedStress : 0f;
            float stressVolume = Mathf.Lerp(0.1f, heartbeatVolume, normalizedStress);
            float stressPitch = Mathf.Lerp(0.5f, 2f, Mathf.Clamp01(normalizedStress / 0.8f));
            bool hunterNearby = nightHunt != null && nightHunt.HasNightHunterInArea;
            if (heartbeatAudioSource != null) heartbeatAudioSource.pitch = hunterNearby ? nightHunt.HunterHeartbeatPitch : stressPitch;
            float targetHeartbeatVolume = hunterNearby ? heartbeatVolume * nightHunt.HunterHeartbeatGain * 0.5f : stressVolume;
            UpdateAudio(heartbeatAudioSource, _heartbeatTargetActive, targetHeartbeatVolume,
                heartbeatFadeSeconds, ref _heartbeatCurrentVolume, deltaTime);
            UpdateFieldOfView(deltaTime);
            UpdateStressVision(deltaTime);

            _distortionTime += deltaTime;
            Shader.SetGlobalFloat(DistortionTimeId, _distortionTime);
            Shader.SetGlobalFloat(DistortionSpeedId, distortionSpeed);
        }

        private EncounterCinematic _deathCinematic;
        private void OnDisable()
        {
            _deathCinematic?.Dispose();_deathCinematic=null;
            DeathVideoUI.Stop();
            if (_videoFall != null) { StopCoroutine(_videoFall); _videoFall = null; }
            if (stressSystem != null)
            {
                stressSystem.StressChanged -= HandleStressChanged;
                stressSystem.Fainted -= HandleFainted;
            }

            if (_faintSequence != null)
            {
                StopCoroutine(_faintSequence);
                _faintSequence = null;
            }

            StopAudio(breathingAudioSource, ref _breathingCurrentVolume);
            StopAudio(heartbeatAudioSource, ref _heartbeatCurrentVolume);
            _breathingTargetActive = false;
            _heartbeatTargetActive = false;
            _fovTargetActive = false;
            _fieldOfViewTransitionStart = _normalFieldOfView;
            _fieldOfViewTransitionElapsed = fieldOfViewTransitionSeconds;
            _targetBlurStrength = 0f;
            _targetDistortionStrength = 0f;
            _currentBlurStrength = 0f;
            _currentDistortionStrength = 0f;

            if (playerCamera != null)
            {
                playerCamera.fieldOfView = _normalFieldOfView;
                if (_faintSequenceStarted && !_gameOverVisible)
                {
                    playerCamera.transform.localRotation = _cameraRotationBeforeFall;
                    playerCamera.transform.localPosition = _cameraPositionBeforeFall;
                    RestoreOwnBody();
                    HorrorScreens.RestoreGameplayHud(this);
                }
            }

            if (_faintSequenceStarted && !_gameOverVisible)
            {
                if (playerController != null)
                {
                    playerController.enabled = _playerControllerWasEnabled;
                }

                if (playerInputs != null)
                {
                    playerInputs.enabled = _playerInputsWereEnabled;
                }

                _faintSequenceStarted = false;
            }

            RestoreTimeScale();
            SetStressVisionGlobals(0f, 0f);
            SetStressVisionFeaturesActive(false);
            SetCanvasGroup(blinkOverlay, 0f, false);
            if (!_gameOverVisible)
            {
                SetCanvasGroup(gameOverPanel, 0f, false);
            }
        }

        private void OnDestroy()
        {
            RestoreTimeScale();
        }

        private void OnValidate()
        {
            breathingThreshold = Mathf.Max(0, breathingThreshold);
            narrowedFovThreshold = Mathf.Max(0, narrowedFovThreshold);
            stressVisionThreshold = Mathf.Max(0, stressVisionThreshold);
            faintedThreshold = Mathf.Max(1, faintedThreshold);
            stressBlurRadiusPixels = Mathf.Max(0f, stressBlurRadiusPixels);
            distortionAmplitude = Mathf.Max(0f, distortionAmplitude);
            distortionSpeed = Mathf.Max(0f, distortionSpeed);
        }

        private void HandleStressChanged(StressChange change)
        {
            EvaluateStress(change.Current, change.Source);
        }

        private void HandleFainted(StressChange change) => BeginDeath(change.Source);

        /// <summary>
        /// Stress reached the end. A stress faint collapses; a kill that already played its own death (the Snatcher's
        /// bite ends on black) stays black instead of showing the player standing again and fainting.
        /// </summary>
        private void BeginDeath(Object source)
        {
            if (source is WeepingAngelEncounter || source is WeepingAngelController)
            {
                SetCanvasGroup(blinkOverlay, 1f, false);
                BeginFaintSequence(hint: DeathHint(source), capture: StayDark());
                return;
            }
            BeginFaintSequence(hint: DeathHint(source));
        }

        private IEnumerator StayDark()
        {
            SetCanvasGroup(blinkOverlay, 1f, false);
            yield return WaitUnscaled(.6f);
        }

        private void EvaluateStress(int stress, Object source = null)
        {
            if (_faintSequenceStarted)
            {
                return;
            }

            bool breathingTierActive = stress > breathingThreshold;
            bool narrowedFovTierActive = stress > narrowedFovThreshold;
            bool stressVisionTierActive = stress > stressVisionThreshold;

            _breathingTargetActive = breathingTierActive &&
                                     (stressVisionTierActive ? includeBreathingAtStressVisionTier :
                                         !narrowedFovTierActive || includeBreathingAtNarrowedFovTier);
            bool narrowedFovActive = narrowedFovTierActive &&
                                     (!stressVisionTierActive || includeHeartbeatAndFovAtStressVisionTier);
            if (_fovTargetActive != narrowedFovActive)
            {
                _fovTargetActive = narrowedFovActive;
                _fieldOfViewTransitionStart = playerCamera != null ? playerCamera.fieldOfView : _normalFieldOfView;
                _fieldOfViewTransitionElapsed = 0f;
            }

            _targetBlurStrength = stressVisionTierActive && enableStressBlur ? stressBlurStrength : 0f;
            _targetDistortionStrength = stressVisionTierActive && enableStressDistortion ? 1f : 0f;

            if (stress >= faintedThreshold)
            {
                BeginDeath(source);
            }
        }

        public bool PlayMarcileDeath(VideoClip clip, Material greenScreen)
        {
            if (_faintSequenceStarted || clip == null || greenScreen == null) return false;
            BeginFaintSequence(clip, greenScreen, MarceDeathHint());
            return true;
        }

        public bool PlayTheThingDeath(bool caughtInClassroom, IEnumerator capture, bool caughtWhilePeeking = false)
        {
            if (_faintSequenceStarted || !isActiveAndEnabled) return false;
            DeathHintText hint = caughtWhilePeeking
                ? new DeathHintText("Đừng hé cửa khi nó còn quá gần.", "Don't peek when it's too close.")
                : caughtInClassroom
                ? new DeathHintText("Đừng trốn khi nó đã ở quá gần.", "Don't hide when it's too close.")
                : new DeathHintText("Trốn trong lớp học có thể giúp bạn thoát.", "Hiding in the classes might help.");
            BeginFaintSequence(hint: hint, capture: capture);
            return true;
        }

        private static DeathHintText MarceDeathHint() =>
            new DeathHintText("Lẽ ra bạn nên chơi với cô bé.", "You should have played with her.");
        public void PlayCampusDismissal()
        {
            if(!_faintSequenceStarted)BeginFaintSequence(hint:new DeathHintText("Why???","Why???"),capture:CampusDismissalFade());
        }
        private IEnumerator CampusDismissalFade(){yield return null;}

        private static DeathHintText DeathHint(Object source) => source switch
        {
            MarceClassroomEncounter or MarceLittleGame => MarceDeathHint(),
            SmillyChaseEncounter chase when chase.UsesNightHunter =>
                new DeathHintText("Trốn trong lớp học có thể giúp bạn thoát.", "Hiding in the classes might help."),
            SmillyChaseEncounter =>
                new DeathHintText("Hãy tắt đèn trước khi chạy đến thang máy.", "Turn off the lights before heading for the elevator."),
            WeepingAngelEncounter =>
                new DeathHintText("Đừng rời mắt khỏi bức tượng.", "Keep your eyes on the statue."),
            _ => new DeathHintText("Đừng để căng thẳng lên tới 100.", "Don't let your stress reach 100.")
        };

        private void BeginFaintSequence(VideoClip deathClip = null, Material greenScreen = null, DeathHintText hint = default,
            IEnumerator capture = null)
        {
            if (_faintSequenceStarted || (_useMenuGameOver && !_gameplaySessionActive))
            {
                return;
            }

            _deathCinematic = new EncounterCinematic(this, NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager>());
            _faintSequenceStarted = true;
            _previousTimeScale = Time.timeScale;
            _capturedTimeScale = true;
            _playerControllerWasEnabled = playerController != null && playerController.enabled;
            _playerInputsWereEnabled = playerInputs != null && playerInputs.enabled;
            _cameraRotationBeforeFall = playerCamera != null ? playerCamera.transform.localRotation : Quaternion.identity;
            _cameraPositionBeforeFall = playerCamera != null ? playerCamera.transform.localPosition : Vector3.zero;

            StopAudio(breathingAudioSource, ref _breathingCurrentVolume);
            StopAudio(heartbeatAudioSource, ref _heartbeatCurrentVolume);
            _breathingTargetActive = false;
            _heartbeatTargetActive = false;
            if (_fovTargetActive)
            {
                _fovTargetActive = false;
                _fieldOfViewTransitionStart = playerCamera != null ? playerCamera.fieldOfView : _normalFieldOfView;
                _fieldOfViewTransitionElapsed = 0f;
            }

            _targetBlurStrength = 0f;
            _targetDistortionStrength = 0f;

            if (playerController != null)
            {
                playerController.enabled = false;
            }

            if (playerInputs != null)
            {
                playerInputs.enabled = false;
            }

            _faintSequence = StartCoroutine(capture != null ? CaptureDeathRoutine(capture, hint) : deathClip != null
                ? VideoDeathRoutine(deathClip, greenScreen, hint)
                : FaintSequenceRoutine(hint));
        }

        private Coroutine _videoFall;

        private IEnumerator CaptureDeathRoutine(IEnumerator capture, DeathHintText hint)
        {
            yield return capture;
            SetCanvasGroup(blinkOverlay, 1f, false);
            nightHunt?.FinishCapture();
            yield return ShowGameOver(hint);
        }

        private IEnumerator VideoDeathRoutine(VideoClip clip, Material greenScreen, DeathHintText hint)
        {
            SetCanvasGroup(blinkOverlay, 0f, false);
            yield return DeathVideoUI.Play(clip, greenScreen, () => _videoFall = StartCoroutine(FallCamera()));
            // If decoding fails before the cue, still use the existing fall before game over.
            if (_videoFall != null) yield return _videoFall;
            else yield return FallCamera();
            _videoFall = null;
            yield return ShowGameOver(hint);
        }

        /// <summary>
        /// Fainting from stress, as first-person horror games stage a collapse: the world swims and the eyelids droop
        /// (dizziness), the knees give way, the body topples sideways from the knees with gravity, hits the floor and
        /// settles, and the eyes close in a few failing blinks before the black.
        /// </summary>
        private IEnumerator FaintSequenceRoutine(DeathHintText hint)
        {
            SetCanvasGroup(blinkOverlay, 0f, false);
            HorrorScreens.HideGameplayHud(this);
            yield return Dizzy(faintDizzySeconds);
            yield return FallCamera();
            yield return EyesFailing(faintLyingSeconds);
            yield return ShowGameOver(hint);
        }

        /// <summary>Swaying, sagging view with drooping eyelids before the collapse.</summary>
        private IEnumerator Dizzy(float duration)
        {
            if (playerCamera == null || duration <= 0f) yield break;
            Transform view = playerCamera.transform;
            Vector3 start = view.position;
            Vector3 forward = FlatForward(view);
            float pitch0 = PitchOf(view, forward);
            float height = EyeHeight(view);
            for (float elapsed = 0f; elapsed < duration; elapsed += FaintDelta)
            {
                float t = elapsed / duration;
                float ramp = t * t * (3f - 2f * t);
                float roll = Mathf.Sin(elapsed * 2.3f) * 7f * ramp + Mathf.Sin(elapsed * 5.1f) * 1.2f * ramp;
                float yaw = Mathf.Sin(elapsed * 1.15f) * 4f * ramp;
                float pitch = pitch0 + 12f * ramp + Mathf.Sin(elapsed * 1.7f) * 2f * ramp;
                view.SetPositionAndRotation(start - Vector3.up * (height * .06f * ramp),
                    Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(pitch, yaw, roll));
                // Eyelids droop and fight back, heavier each time.
                float lid = Mathf.Max(Mathf.Pow(Mathf.Max(0f, Mathf.Sin(elapsed * Mathf.PI * 1.4f)), 1.5f) * Mathf.Lerp(.35f, .9f, t),
                    .25f * ramp);
                SetCanvasGroup(blinkOverlay, lid, false);
                yield return null;
            }
        }

        /// <summary>Lying on the floor: the eyes close in two slow, failing blinks.</summary>
        private IEnumerator EyesFailing(float duration)
        {
            if (duration <= 0f) yield break;
            float[] keys = { 0f, .55f, .2f, .85f, .5f, 1f };
            for (float elapsed = 0f; elapsed < duration; elapsed += FaintDelta)
            {
                float x = elapsed / duration * (keys.Length - 1);
                int i = Mathf.Min(keys.Length - 2, Mathf.FloorToInt(x));
                SetCanvasGroup(blinkOverlay, Mathf.Lerp(keys[i], keys[i + 1], Mathf.SmoothStep(0f, 1f, x - i)), false);
                yield return null;
            }
        }

        private float FaintDelta => Time.unscaledDeltaTime * (_deathCinematic?.SkipRequested == true ? 20f : 1f);

        private static Vector3 FlatForward(Transform view)
        {
            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
            if (forward.sqrMagnitude < .001f) forward = Vector3.ProjectOnPlane(view.up, Vector3.up);
            return forward.normalized;
        }

        private static float PitchOf(Transform view, Vector3 flatForward) =>
            Vector3.SignedAngle(flatForward, view.forward, Vector3.Cross(Vector3.up, flatForward));

        private float FloorBelow(Transform view)
        {
            float floorY = view.position.y - 1.6f;
            var body = playerController != null ? playerController.GetComponent<CharacterController>() : null;
            if (body != null) floorY = body.bounds.min.y;
            float closest = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(view.position, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (playerController != null && hit.transform.IsChildOf(playerController.transform)) continue;
                if (hit.normal.y < 0.5f || hit.distance >= closest) continue;
                closest = hit.distance;
                floorY = hit.point.y;
            }
            return floorY;
        }

        private float EyeHeight(Transform view) => Mathf.Max(.5f, view.position.y - FloorBelow(view));

        // The player's own body stays standing while the view collapses: hide it so the floor view shows no legs.
        private readonly List<Renderer> _hiddenBody = new List<Renderer>();

        private void HideOwnBody()
        {
            if (playerController == null || _hiddenBody.Count > 0) return;
            foreach (Renderer renderer in playerController.GetComponentsInChildren<Renderer>(false))
                if (renderer.enabled) { renderer.enabled = false; _hiddenBody.Add(renderer); }
        }

        private void RestoreOwnBody()
        {
            foreach (Renderer renderer in _hiddenBody) if (renderer != null) renderer.enabled = true;
            _hiddenBody.Clear();
        }

        private IEnumerator ShowGameOver(DeathHintText hint)
        {
            yield return FadeCanvasGroup(blinkOverlay, 1f, finalFadeSeconds);
            _gameOverHint = hint;
            if (!_useMenuGameOver)
            {
                SetCanvasGroup(gameOverPanel, 1f, true);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            _gameOverVisible = true;
            Time.timeScale = 0f;
            _faintSequence = null;
        }

        private IEnumerator FadeCanvasGroup(CanvasGroup canvasGroup, float target, float duration)
        {
            if (canvasGroup == null)
            {
                yield break;
            }

            canvasGroup.gameObject.SetActive(true);
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
            float start = canvasGroup.alpha;
            if (duration <= 0f)
            {
                canvasGroup.alpha = target;
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime * (_deathCinematic?.SkipRequested == true ? 20f : 1f);
                canvasGroup.alpha = Mathf.Lerp(start, target, Mathf.SmoothStep(0f, 1f, elapsed / duration));
                yield return null;
            }

            canvasGroup.alpha = target;
        }

        private IEnumerator WaitUnscaled(float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime * (_deathCinematic?.SkipRequested == true ? 20f : 1f);
                yield return null;
            }
        }

        /// <summary>
        /// The collapse itself: the knees buckle (the eye drops about 40% with the head bowing), then the body topples
        /// sideways from the knees on an arc, accelerating like a fall, hits the floor with a small rebound and settles
        /// lying on its side. It falls to the side with room, never into a wall.
        /// </summary>
        private IEnumerator FallCamera()
        {
            if (playerCamera == null)
            {
                yield break;
            }

            Transform view = playerCamera.transform;
            Vector3 forward = FlatForward(view);
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            float floorY = FloorBelow(view);
            float height = Mathf.Max(.5f, view.position.y - floorY);
            Vector3 eye = view.position;
            float pitchStart = PitchOf(view, forward);
            float rollStart = Vector3.SignedAngle(Vector3.ProjectOnPlane(Vector3.up, view.forward), view.up, view.forward);
            float side = Room(eye, right, height) >= Room(eye, -right, height) ? 1f : -1f;
            HideOwnBody();

            // 1. knees buckle
            Vector3 knelt = new Vector3(eye.x, floorY + height * .6f, eye.z) + forward * (height * .05f);
            const float buckle = .38f;
            for (float elapsed = 0f; elapsed < buckle; elapsed += FaintDelta)
            {
                float t = elapsed / buckle;
                float drop = t * t * (3f - 2f * t);
                view.SetPositionAndRotation(Vector3.Lerp(eye, knelt, drop),
                    Quaternion.LookRotation(forward, Vector3.up) *
                    Quaternion.Euler(Mathf.Lerp(pitchStart, 28f, drop), 0f, Mathf.Lerp(rollStart, -side * 8f, drop)));
                yield return null;
            }

            // 2. topple from the knees: the head swings down on an arc under gravity
            Vector3 pivot = new Vector3(knelt.x, floorY + height * .22f, knelt.z);
            Vector3 arm = knelt - pivot;
            float ground = height * .17f;
            float reach = Mathf.Clamp((ground - (pivot.y - floorY)) / arm.magnitude, -1f, 1f);
            float tilt = Mathf.Acos(reach) * Mathf.Rad2Deg;     // ~97°: the head ends a hand above the floor
            Quaternion kneltView = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(28f, 0f, -side * 8f);
            float topple = Mathf.Max(.2f, fallDurationSeconds * .46f);
            Vector3 landed = knelt; Quaternion landedView = kneltView;
            for (float elapsed = 0f; elapsed <= topple; elapsed += FaintDelta)
            {
                float t = Mathf.Min(1f, elapsed / topple);
                float angle = tilt * t * t;                      // accelerating, like falling
                Quaternion body = Quaternion.AngleAxis(-side * angle, forward) * Quaternion.AngleAxis(angle * .18f, right);
                landed = pivot + body * arm;
                // The head turns with the body but keeps facing along the floor, as a person lands on the cheek.
                landedView = Quaternion.AngleAxis(-side * angle * .82f, forward) * Quaternion.AngleAxis(-angle * .12f, right) * kneltView;
                view.SetPositionAndRotation(landed, landedView);
                if (t >= 1f) break;
                yield return null;
            }

            // 3. impact: a short rebound with a shake, then still
            const float impact = .24f;
            for (float elapsed = 0f; elapsed < impact; elapsed += FaintDelta)
            {
                float t = elapsed / impact;
                float rebound = Mathf.Sin(t * Mathf.PI) * (1f - t);
                Vector3 shake = Random.insideUnitSphere * (height * .012f * (1f - t));
                view.SetPositionAndRotation(landed + Vector3.up * (height * .035f * rebound) + shake,
                    Quaternion.AngleAxis(side * 5f * rebound, forward) * landedView * Quaternion.Euler(Random.Range(-1.5f, 1.5f) * (1f - t), 0f, 0f));
                yield return null;
            }
            view.SetPositionAndRotation(landed, landedView);
        }

        /// <summary>Free floor to one side, up to a fallen body's length.</summary>
        private float Room(Vector3 eye, Vector3 direction, float height)
        {
            float distance = height;
            Vector3 low = eye - Vector3.up * (height * .5f);
            foreach (var hit in Physics.SphereCastAll(low, height * .12f, direction, height, ~0, QueryTriggerInteraction.Ignore))
            {
                if (playerController != null && hit.transform.IsChildOf(playerController.transform)) continue;
                distance = Mathf.Min(distance, hit.distance);
            }
            return distance;
        }

        private void UpdateAudio(AudioSource source, bool shouldPlay, float maxVolume, float fadeSeconds, ref float currentVolume, float deltaTime)
        {
            if (source == null)
            {
                currentVolume = 0f;
                return;
            }

            if (shouldPlay && source.clip != null && !source.isPlaying)
            {
                source.Play();
            }

            float targetVolume = shouldPlay ? maxVolume : 0f;
            float maxDelta = fadeSeconds <= 0f ? Mathf.Abs(targetVolume - currentVolume) : Mathf.Max(maxVolume, currentVolume) * deltaTime / fadeSeconds;
            currentVolume = Mathf.MoveTowards(currentVolume, targetVolume, maxDelta);
            source.volume = currentVolume;

            if (!shouldPlay && currentVolume <= 0f && source.isPlaying)
            {
                source.Stop();
            }
        }

        private void UpdateFieldOfView(float deltaTime)
        {
            if (playerCamera == null)
            {
                return;
            }

            float target = _fovTargetActive ? highStressFieldOfView : _normalFieldOfView;
            if (fieldOfViewTransitionSeconds <= 0f)
            {
                playerCamera.fieldOfView = target;
                return;
            }

            _fieldOfViewTransitionElapsed = Mathf.Min(
                fieldOfViewTransitionSeconds,
                _fieldOfViewTransitionElapsed + deltaTime);
            float progress = Mathf.SmoothStep(0f, 1f, _fieldOfViewTransitionElapsed / fieldOfViewTransitionSeconds);
            playerCamera.fieldOfView = Mathf.Lerp(_fieldOfViewTransitionStart, target, progress);
        }

        private void UpdateStressVision(float deltaTime)
        {
            float fadeRate = stressVisionFadeSeconds <= 0f ? float.PositiveInfinity : deltaTime / stressVisionFadeSeconds;
            _currentBlurStrength = Mathf.MoveTowards(_currentBlurStrength, _targetBlurStrength, fadeRate);
            _currentDistortionStrength = Mathf.MoveTowards(_currentDistortionStrength, _targetDistortionStrength, fadeRate);

            bool shouldRunPass = _currentBlurStrength > 0f || _currentDistortionStrength > 0f ||
                                 _targetBlurStrength > 0f || _targetDistortionStrength > 0f;
            SetStressVisionFeaturesActive(shouldRunPass);
            SetStressVisionGlobals(_currentBlurStrength, _currentDistortionStrength);
        }

        private static void ConfigureAudioSource(AudioSource source, AudioClip clip)
        {
            if (source == null)
            {
                return;
            }

            if (clip != null)
            {
                source.clip = clip;
            }

            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = 0f;
            source.Stop();
        }

        private static void StopAudio(AudioSource source, ref float currentVolume)
        {
            currentVolume = 0f;
            if (source == null)
            {
                return;
            }

            source.Stop();
            source.volume = 0f;
        }

        private static void SetCanvasGroup(CanvasGroup canvasGroup, float alpha, bool blocksRaycasts)
        {
            if (canvasGroup == null)
            {
                return;
            }

            canvasGroup.gameObject.SetActive(true);
            canvasGroup.alpha = alpha;
            canvasGroup.blocksRaycasts = blocksRaycasts;
            canvasGroup.interactable = blocksRaycasts;
        }

        private void SetStressVisionGlobals(float blurStrength, float distortionStrength)
        {
            Shader.SetGlobalFloat(BlurStrengthId, blurStrength);
            Shader.SetGlobalFloat(BlurRadiusId, stressBlurRadiusPixels);
            Shader.SetGlobalFloat(DistortionStrengthId, distortionStrength);
            Shader.SetGlobalFloat(DistortionAmplitudeId, distortionAmplitude);
            Shader.SetGlobalFloat(DistortionSpeedId, distortionSpeed);
        }

        private void SetStressVisionFeaturesActive(bool active)
        {
            if (active && (stressVisionFeatures == null || stressVisionFeatures.Length == 0))
            {
                ResolveStressVisionFeaturesIfNeeded();
            }

            if (stressVisionFeatures == null)
            {
                return;
            }

            foreach (FullScreenPassRendererFeature feature in stressVisionFeatures)
            {
                feature?.SetActive(active);
            }
        }

        private void ResolveStressVisionFeaturesIfNeeded()
        {
            if (stressVisionFeatures != null && stressVisionFeatures.Length > 0)
            {
                return;
            }

            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline)
            {
                return;
            }

            List<FullScreenPassRendererFeature> discovered = new();
            foreach (ScriptableRendererData rendererData in pipeline.rendererDataList)
            {
                if (rendererData == null)
                {
                    continue;
                }

                foreach (ScriptableRendererFeature feature in rendererData.rendererFeatures)
                {
                    if (feature is FullScreenPassRendererFeature fullScreenFeature && fullScreenFeature.name == "StressVision")
                    {
                        discovered.Add(fullScreenFeature);
                    }
                }
            }

            stressVisionFeatures = discovered.ToArray();
        }

        private void RestoreTimeScale()
        {
            if (!_capturedTimeScale)
            {
                return;
            }

            Time.timeScale = _previousTimeScale;
            _capturedTimeScale = false;
        }
    }
}
