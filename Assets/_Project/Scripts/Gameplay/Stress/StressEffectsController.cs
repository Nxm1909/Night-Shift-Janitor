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
        [SerializeField, Min(0f)] private float blinkCloseSeconds = 0.18f;
        [SerializeField, Min(0f)] private float blinkHoldSeconds = 0.12f;
        [SerializeField, Min(0f)] private float blinkOpenSeconds = 0.3f;
        [SerializeField, Min(0f)] private float fallDurationSeconds = 1.2f;
        [SerializeField, Range(-180f, 180f)] private float faceDownPitch = 85f;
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
        public string GameOverHint { get; private set; }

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
            if (heartbeatShift == null) heartbeatShift = FindAnyObjectByType<ShiftTimeManager>();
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

        private void HandleFainted(StressChange change)
        {
            BeginFaintSequence(hint: DeathHint(change.Source));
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
                BeginFaintSequence(hint: DeathHint(source));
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
            string hint = caughtWhilePeeking
                ? GameLocalization.Pair("Đừng hé cửa khi nó còn quá gần.", "Don't peek when it too near")
                : caughtInClassroom
                ? GameLocalization.Pair("Đừng trốn khi nó đã ở quá gần.", "Don't hide when it's too close.")
                : GameLocalization.Pair("Trốn trong lớp học có thể giúp bạn thoát.", "Hiding in the classes might help.");
            BeginFaintSequence(hint: hint, capture: capture);
            return true;
        }

        private static string MarceDeathHint() =>
            GameLocalization.Pair("Lẽ ra bạn nên chơi với cô bé.", "You should have played with her.");
        public void PlayCampusDismissal()
        {
            if(!_faintSequenceStarted)BeginFaintSequence(hint:"Why???",capture:CampusDismissalFade());
        }
        private IEnumerator CampusDismissalFade(){yield return null;}

        private static string DeathHint(Object source) => source switch
        {
            MarceClassroomEncounter or MarceLittleGame => MarceDeathHint(),
            SmillyChaseEncounter chase when chase.UsesNightHunter =>
                GameLocalization.Pair("Trốn trong lớp học có thể giúp bạn thoát.", "Hiding in the classes might help."),
            SmillyChaseEncounter =>
                GameLocalization.Pair("Hãy tắt đèn trước khi chạy đến thang máy.", "Turn off the lights before heading for the elevator."),
            WeepingAngelEncounter =>
                GameLocalization.Pair("Đừng rời mắt khỏi bức tượng.", "Keep your eyes on the statue."),
            _ => GameLocalization.Pair("Đừng để căng thẳng lên tới 100.", "Don't let your stress reach 100.")
        };

        private void BeginFaintSequence(VideoClip deathClip = null, Material greenScreen = null, string hint = null,
            IEnumerator capture = null)
        {
            if (_faintSequenceStarted || (_useMenuGameOver && !_gameplaySessionActive))
            {
                return;
            }

            _deathCinematic = new EncounterCinematic(this, FindFirstObjectByType<NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager>());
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

        private IEnumerator CaptureDeathRoutine(IEnumerator capture, string hint)
        {
            yield return capture;
            SetCanvasGroup(blinkOverlay, 1f, false);
            nightHunt?.FinishCapture();
            yield return ShowGameOver(hint);
        }

        private IEnumerator VideoDeathRoutine(VideoClip clip, Material greenScreen, string hint)
        {
            SetCanvasGroup(blinkOverlay, 0f, false);
            yield return DeathVideoUI.Play(clip, greenScreen, () => _videoFall = StartCoroutine(FallCamera()));
            // If decoding fails before the cue, still use the existing fall before game over.
            if (_videoFall != null) yield return _videoFall;
            else yield return FallCamera();
            _videoFall = null;
            yield return ShowGameOver(hint);
        }

        private IEnumerator FaintSequenceRoutine(string hint)
        {
            SetCanvasGroup(blinkOverlay, 0f, false);
            yield return FadeCanvasGroup(blinkOverlay, 1f, blinkCloseSeconds);
            yield return WaitUnscaled(blinkHoldSeconds);
            yield return FadeCanvasGroup(blinkOverlay, 0f, blinkOpenSeconds);
            yield return FallCamera();
            yield return ShowGameOver(hint);
        }

        private IEnumerator ShowGameOver(string hint)
        {
            yield return FadeCanvasGroup(blinkOverlay, 1f, finalFadeSeconds);
            GameOverHint = hint;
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

        private IEnumerator FallCamera()
        {
            if (playerCamera == null)
            {
                yield break;
            }

            Transform cameraTransform = playerCamera.transform;
            Quaternion start = cameraTransform.localRotation;
            Vector3 startPosition = cameraTransform.localPosition;
            Vector3 startEuler = start.eulerAngles;
            // A first-person collapse lowers the viewpoint to the floor and rolls it onto its side.
            float floorY = playerController != null ? playerController.transform.position.y : cameraTransform.position.y - 1.6f;
            var body = playerController != null ? playerController.GetComponent<CharacterController>() : null;
            if (body != null) floorY = body.bounds.min.y;
            float closest = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(cameraTransform.position, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (playerController != null && hit.transform.IsChildOf(playerController.transform)) continue;
                if (hit.normal.y < 0.5f || hit.distance >= closest) continue;
                closest = hit.distance;
                floorY = hit.point.y;
            }
            Vector3 landing = cameraTransform.position;
            landing.y = Mathf.Min(landing.y, floorY + 0.4f);
            Vector3 targetPosition = cameraTransform.parent != null ? cameraTransform.parent.InverseTransformPoint(landing) : landing;
            Quaternion target = Quaternion.Euler(Mathf.Min(faceDownPitch, 20f), startEuler.y, 78f);
            if (fallDurationSeconds <= 0f)
            {
                cameraTransform.localRotation = target;
                cameraTransform.localPosition = targetPosition;
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < fallDurationSeconds)
            {
                elapsed += Time.unscaledDeltaTime * (_deathCinematic?.SkipRequested == true ? 20f : 1f);
                float progress = Mathf.Clamp01(elapsed / fallDurationSeconds);
                float drop = progress * progress;
                cameraTransform.localPosition = Vector3.Lerp(startPosition, targetPosition, drop);
                cameraTransform.localRotation = Quaternion.Slerp(start, target, Mathf.SmoothStep(0f, 1f, progress));
                yield return null;
            }

            cameraTransform.localRotation = target;
            cameraTransform.localPosition = targetPosition;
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
