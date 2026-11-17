using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DefaultExecutionOrder(-100)]
    public sealed partial class SmillyChaseEncounter : MonoBehaviour, IThreatSlowPauseParticipant
    {
        public enum ChasePhase { Idle, Introduction, BlackFlash, Chasing, Escaped, Caught, Patrolling, Capturing, AwaitingReveal, Revealing, InvestigatingNoise, Alerted }
        [SerializeField] private GameObject chaser;
        [SerializeField] private NavMeshAgent agent;
        [SerializeField] private PlayerController player;
        [SerializeField] private Camera playerCamera;
        [SerializeField] private Camera introductionCamera;
        [SerializeField] private BoxCollider classroomZone;
        [SerializeField] private MissionSystem mission;
        [SerializeField] private LightSwitchInteract[] requiredLights;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private StressSystem stress;
        [SerializeField] private AbnormalEventDirector abnormalDirector;
        [SerializeField] private AudioSource source;
        [SerializeField] private AudioClip scream;
        [SerializeField] private AudioSource chaseMusicSource;
        [SerializeField] private AudioClip chaseMusic;
        [SerializeField] private NavMeshData navigationData;
        [SerializeField, Min(0.1f)] private float chaseSpeed = 4.2f;
        [SerializeField, Min(0.1f)] private float catchDistance = 1.05f;
        [SerializeField, Min(0.01f)] private float flashSeconds = 0.18f;
        [Header("The Thing")]
        [SerializeField] private GameObject nightHunterPrefab;
        [SerializeField] private Transform huntMap;
        [SerializeField] private Shader blackoutDoorOutlineShader;
        [SerializeField] private Bounds huntArea;
        [SerializeField] private ElevatorTeleporter huntElevator;
        [SerializeField, Range(0f, 24f)] private float huntStartHour = 23f;
        [SerializeField, Min(0.1f)] private float patrolSpeed = 2.6f;
        [SerializeField, Min(1f)] private float sightDistance = 40f;
        [SerializeField, Min(0f)] private float closeAwarenessRadius = 5f;
        [Header("The Thing Hearing")]
        [SerializeField, Min(0f)] private float noiseSearchSeconds = 1.4f;
        [SerializeField, Min(0f)] private float sightScreamSeconds = 0.85f;
        [Tooltip("Optional one-shot sound when the X10 floor loses power.")]
        [SerializeField] private AudioClip breakerSfx;
        [Tooltip("Optional one-shot played when The Thing strikes the player.")]
        [SerializeField] private AudioClip captureSfx;
        private ChasePhase _phase;
        private float _timer;
        private float _warningRemaining;
        private float _pathTimer;
        private bool _wasInside;
        private bool _cloudSuppressed;
        private bool _playerWasEnabled;
        private bool _cameraWasEnabled;
        private Vector3 _spawnPosition;
        private Quaternion _spawnRotation;
        private NavMeshData _navigation;
        private NavMeshDataInstance _navigationInstance;
        private bool _ownsNavigation;
        private InteractableDoor[] _doors;
        private Renderer[] _chaserRenderers;
        private float _introductionFov;
        private Animator _chaserAnimator;
        private AnimatorUpdateMode _animatorUpdateModeBeforePause;
        private float _animatorSpeedBeforePause;
        private float _slowPauseMotionScale = 0.12f;
        private bool _slowPauseActive;
        private bool _animatorStateCached;
        private readonly List<Bounds> _classroomShelters = new();
        private ClassroomHidingDoor[] _classroomDoors = System.Array.Empty<ClassroomHidingDoor>();
        private Material _blackoutDoorOutline;
        private bool _showBlackoutDoorOutlines;
        private NavMeshData _huntNavigation;
        private NavMeshDataInstance _huntNavigationInstance;
        private NavMeshPath _huntPath;
        private CharacterController _playerBody;
        private Transform _hunterVisual;
        private float _lostSightSeconds;
        private PlayerMovement _movement;
        private float _chaseMusicGain;
        private Vector3 _noiseDestination;
        private float _noiseSearchElapsed;
        private Vector3 _visualAlertTarget;
        private int _powerCutDay;
        private int _lightCheckedDay;
        private float _blackoutDialogueEndsAt;
        private bool _lightCheckDialoguePending;
        private MissionHUD _missionHud;
        private float _patrolPauseUntil;
        private Vector3? _lastPatrolOrigin;
        private bool _patrolHasDestination;
        private float _patrolTravelSpeed;
        private AudioSource _breakerAudio;
        private StressEffectsController _stressEffects;
        private ClassroomHidingDoor _transitDoor;
        private ClassroomHidingDoor _hidingDoor;
        private Transform _hidingCamera;
        private Vector3 _hidingCameraHome;
        private Quaternion _hidingCameraRotation;
        private float _hidingCameraNearClip;
        private bool _isPeeking;
        private ClassroomHidingDoor _peekDoor;
        private float _peekOpening;
        private float _peekYaw;
        private Coroutine _doorTransit;
        private bool _enteringClassroom;
        private float _ignoreSightUntil;
        private const float SpawnAvoidanceRadius = 16f;
        private Vector3 _huntCabinCenter;
        private float _lastSighting = float.NegativeInfinity;

        public ChasePhase Phase => _phase;
        public bool IsActive => _phase == ChasePhase.Introduction || _phase == ChasePhase.BlackFlash ||
            _phase == ChasePhase.Chasing || _phase == ChasePhase.Patrolling || _phase == ChasePhase.AwaitingReveal ||
            _phase == ChasePhase.Revealing || _phase == ChasePhase.Capturing ||
            _phase == ChasePhase.InvestigatingNoise || _phase == ChasePhase.Alerted;
        public bool BlocksSave => UsesNightHunter
            ? IsThreatActive || _doorTransit != null || _nightRevealRoutine != null || _phase == ChasePhase.Revealing ||
                _phase == ChasePhase.Capturing || _phase == ChasePhase.InvestigatingNoise || _phase == ChasePhase.Alerted
            : IsActive;
        public bool UsesNightHunter => nightHunterPrefab != null;
        public bool IsHidingInClassroom => _hidingDoor != null;
        public bool IsThreatActive => _phase == ChasePhase.Chasing && isActiveAndEnabled && chaser != null && chaser.activeInHierarchy;
        public bool ShowBlackFlash => _phase == ChasePhase.BlackFlash;
        public bool ShowChaseBanner => _phase == ChasePhase.Chasing && GameplayRunning;
        public bool ShowElevatorWarning => _warningRemaining > 0f && GameplayRunning;
        private const float FastestHeartbeatDistance = 5f;
        private const float PeekCaptureDistance = 2f;

        private bool IsPlayerInHuntArea => player != null && huntArea.Contains(PlayerTarget);

        public bool HasNightHunterInArea => UsesNightHunter && chaser != null && chaser.activeInHierarchy &&
            IsPlayerInHuntArea;

        public float HunterProximity => HasNightHunterInArea
            ? 1f - Mathf.InverseLerp(FastestHeartbeatDistance, Mathf.Max(sightDistance, FastestHeartbeatDistance + 1f),
                Mathf.Sqrt(HunterDistanceSquared(PlayerTarget)))
            : 0f;

        // The Inspector volume is the 2x ceiling. A gain of 1x is half that setting.
        public float HunterHeartbeatGain => Mathf.Lerp(0.3f, 2f, HunterProximity);
        public float HunterHeartbeatPitch => Mathf.Lerp(0.85f, 1.65f, HunterProximity);
        private float NightHeartbeatSourceVolume => HasNightHunterInArea
            ? nightRevealHeartbeatVolume * HunterHeartbeatGain * 0.5f : 0f;

        private int NightHuntDay => Run?.currentDay ?? bootstrapper?.CurrentDay ?? 1;
        public bool HasBlackoutThisShift => _powerCutDay == NightHuntDay || Run?.theThingBlackoutDay == NightHuntDay;
        private bool HasCheckedBlackout => (Run?.theThingLightCheckedDay ?? _lightCheckedDay) == NightHuntDay;
        private const float BlackoutDialogueSeconds = 8f;

        private float HunterDistanceSquared(Vector3 target) =>
            Vector3.ProjectOnPlane(chaser.transform.position - target, Vector3.up).sqrMagnitude;
        private bool GameplayRunning => Time.timeScale > 0f && shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS &&
            (bootstrapper == null || bootstrapper.IsGameplayActive);
        private RunSaveData Run => Application.isPlaying ? PlayerDataManager.Instance?.Data?.run : null;

        private void Awake()
        {
            if (chaser != null) { _spawnPosition = chaser.transform.position; _spawnRotation = chaser.transform.rotation; }
            ResetEncounter();
        }

        private void Start()
        {
            if (chaser == null || agent == null || player == null || stress == null ||
                (!UsesNightHunter && (playerCamera == null || introductionCamera == null || classroomZone == null ||
                    mission == null || source == null || scream == null || requiredLights == null || requiredLights.Length == 0)))
            {
                Debug.LogError("[Smilly Chase] Missing required scene references.", this);
                enabled = false;
                return;
            }
            _navigation = navigationData != null ? navigationData : SmillyChaseNavigation.Build(chaser);
            _chaserAnimator = chaser.GetComponentInChildren<Animator>(true);
            _ownsNavigation = navigationData == null;
            EnsureNavigationRegistered();
            if (!UsesNightHunter && (_navigation == null || !NavMesh.SamplePosition(_spawnPosition, out _, 3f, NavMesh.AllAreas)))
            {
                // A baked asset can become stale after the level geometry or Smilly spawn moves.
                // Rebuild from the current scene colliders and retry before disabling the encounter.
                RemoveNavigation();
                if (_navigation != null && !_ownsNavigation) _navigation = null;
                _navigation = SmillyChaseNavigation.Build(chaser);
                _ownsNavigation = _navigation != null;
                EnsureNavigationRegistered();
                if (_navigation == null || !NavMesh.SamplePosition(_spawnPosition, out _, 3f, NavMesh.AllAreas))
                {
                    Debug.LogError("[Smilly Chase] Could not find walkable floor near the authored spawn. Reposition Smilly Chase Body onto the classroom floor and rebake navigation.", this);
                    enabled = false;
                }
                else
                    Debug.LogWarning("[Smilly Chase] The baked navigation missed the authored spawn; using navigation rebuilt from the current scene.", this);
            }
            _wasInside = InsideClassroom();
            _doors = FindObjectsByType<InteractableDoor>(FindObjectsSortMode.None);
            if (UsesNightHunter)
            {
                _missionHud = FindAnyObjectByType<MissionHUD>(FindObjectsInactive.Include);
                PrepareNightHunt();
            }
        }

        private bool InsideClassroom()
        {
            if (classroomZone == null || player == null) return false;
            var body = player.GetComponent<CharacterController>();
            return classroomZone.bounds.Contains(body != null ? body.bounds.center : player.transform.position);
        }

        public static bool OnlyLightsRemain(IReadOnlyList<MissionObjectiveState> objectives)
        {
            bool hasTask = false;
            bool lightsRemain = false;
            foreach (var objective in objectives)
            {
                if (objective == null || !objective.IsActive) continue;
                if (objective.Defintion.ObjectiveId == ObjectiveId.TurnOffLights)
                    lightsRemain |= !objective.IsCompleted;
                else
                {
                    hasTask = true;
                    if (!objective.IsCompleted) return false;
                }
            }
            return hasTask && lightsRemain;
        }

        public bool TryBegin()
        {
            return TryBeginInternal(false);
        }

        public bool TryBeginFromCloud() => TryBeginInternal(true);

        public bool SetCloudChaseActive(bool active)
        {
            if (_phase == ChasePhase.Capturing) return active;
            if (!active)
            {
                ResetEncounter();
                _cloudSuppressed = true;
                return true;
            }
            if (IsActive) return true;
            if (!TryBeginFromCloud()) return false;
            _cloudSuppressed = false;
            return true;
        }

        private bool TryBeginInternal(bool cloudTriggered)
        {
            if (!cloudTriggered && _cloudSuppressed) return false;
            if (UsesNightHunter) return TryStartNightHunt();
            if (_phase != ChasePhase.Idle || !GameplayRunning || Run?.smillyChaseCompleted == true ||
                stress == null || stress.CurrentLevel == StressLevel.Fainted || HasAngryMarce()) return false;
            if (!cloudTriggered && (mission == null || !mission.IsAccepted || stress.NormalizedStress <= 0.8f ||
                !OnlyLightsRemain(mission.ObjectiveStates))) return false;
            if (!NavMesh.SamplePosition(_spawnPosition, out var spawn, 3f, NavMesh.AllAreas)) return false;
            if (abnormalDirector != null && !abnormalDirector.TryReserveExternalEncounter(this)) return false;
            chaser.transform.SetPositionAndRotation(spawn.position, _spawnRotation);
            chaser.SetActive(true);
            _chaserRenderers = chaser.GetComponentsInChildren<Renderer>();
            stress.LockIncreases(this);
            _phase = ChasePhase.Introduction;
            _timer = scream.length;
            _playerWasEnabled = player.enabled;
            _cameraWasEnabled = playerCamera.enabled;
            player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            player.GetComponent<PlayerMovement>()?.RestoreVelocity(Vector3.zero);
            player.enabled = false;
            playerCamera.enabled = false;
            introductionCamera.enabled = true;
            introductionCamera.targetTexture = null;
            introductionCamera.depth = playerCamera.depth + 1f;
            PositionIntroductionCamera(spawn.position);
            introductionCamera.fieldOfView = 60f;
            source.PlayOneShot(scream, screamVolume);
            return true;
        }

        private void PositionIntroductionCamera(Vector3 spawn)
        {
            var path = new NavMeshPath();
            Vector3 direction = player.transform.position - spawn;
            if (NavMesh.CalculatePath(spawn, player.transform.position, NavMesh.AllAreas, path) && path.corners.Length > 1)
                direction = path.corners[1] - spawn;
            direction.y = 0;
            if (direction.sqrMagnitude < 0.01f) direction = Vector3.forward;
            Bounds bounds = ChaserBounds();
            // Imported meshes and their animated skeletons need not be centered on the agent pivot.
            Vector3 viewpoint = bounds.center + direction.normalized * Mathf.Max(3f, bounds.extents.magnitude * 3f);
            viewpoint.y = spawn.y;
            if (NavMesh.SamplePosition(viewpoint, out var hit, 2f, NavMesh.AllAreas)) viewpoint = hit.position;
            viewpoint.y = Mathf.Max(spawn.y + 1.3f, bounds.center.y);
            introductionCamera.transform.position = viewpoint;
            AimIntroductionCamera();
        }

        private Bounds ChaserBounds()
        {
            Bounds bounds = new Bounds(chaser.transform.position + Vector3.up * 0.8f, Vector3.zero);
            bool found = false;
            foreach (var renderer in _chaserRenderers)
            {
                if (renderer == null || !renderer.enabled) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        private void AimIntroductionCamera()
        {
            Bounds bounds = ChaserBounds();
            Transform view = introductionCamera.transform;
            view.LookAt(bounds.center, Vector3.up);
            float distance = Vector3.Distance(view.position, bounds.center);
            float radius = bounds.extents.magnitude;
            float fit = 2f * Mathf.Atan2(radius * 1.15f, Mathf.Max(0.1f, distance - radius)) * Mathf.Rad2Deg;
            float aspect = Mathf.Max(0.1f, introductionCamera.aspect);
            if (aspect < 1f) fit = 2f * Mathf.Atan(Mathf.Tan(fit * Mathf.Deg2Rad * 0.5f) / aspect) * Mathf.Rad2Deg;
            _introductionFov = Mathf.Clamp(fit, 32f, 85f);
        }

        private void LateUpdate()
        {
            if (_hidingDoor != null && _doorTransit == null && GameplayRunning)
                UpdateHidingView();
            if (_phase != ChasePhase.Introduction) return;
            // Track the rendered pose after Animator updates, throughout the scream.
            playerCamera.enabled = false;
            introductionCamera.enabled = true;
            AimIntroductionCamera();
            introductionCamera.fieldOfView = Mathf.MoveTowards(introductionCamera.fieldOfView, _introductionFov, 45f * Time.deltaTime);
        }

        private void Update()
        {
            if (_phase == ChasePhase.Capturing) return;
            if (_slowPauseActive)
            {
                if (IsThreatActive && bootstrapper != null && bootstrapper.IsGameplayPaused)
                    UpdateThreatSlowPause();
                else
                    SetThreatSlowPaused(false, 1f);
                return;
            }

            if (!GameplayRunning)
            {
                if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
                if (shift != null && shift.CurrentPhase == ShiftPhase.ENDED)
                {
                    _missionHud?.SetLightCheckObjective(false);
                    if (IsActive) Finish(ChasePhase.Escaped);
                }
                return;
            }
            _warningRemaining = Mathf.Max(0, _warningRemaining - Time.deltaTime);
            if (UsesNightHunter)
            {
                UpdateNightHunt();
                return;
            }
            if (_phase == ChasePhase.Idle)
            {
                bool inside = InsideClassroom();
                if (_wasInside && !inside) TryBegin();
                _wasInside = inside;
                return;
            }
            if (_phase == ChasePhase.Introduction)
            {
                player.enabled = false;
                _timer -= Time.deltaTime;
                if (_timer <= 0)
                {
                    _phase = ChasePhase.BlackFlash;
                    _timer = flashSeconds;
                    introductionCamera.enabled = false;
                    playerCamera.enabled = _cameraWasEnabled;
                }
                return;
            }
            if (_phase == ChasePhase.BlackFlash)
            {
                player.enabled = false;
                _timer -= Time.deltaTime;
                if (_timer <= 0)
                {
                    RestoreControls();
                    _phase = ChasePhase.Chasing;
                    agent.enabled = true;
                    agent.speed = chaseSpeed;
                    agent.isStopped = false;
                    _pathTimer = 0f;
                    if (chaseMusicSource != null && chaseMusic != null)
                    {
                        chaseMusicSource.clip = chaseMusic;
            chaseMusicSource.volume = chaseMusicVolume;
                        chaseMusicSource.loop = true;
                        chaseMusicSource.Play();
                    }
                }
                return;
            }
            if (_phase != ChasePhase.Chasing) return;
            if (stress.CurrentLevel == StressLevel.Fainted) { Finish(ChasePhase.Caught); return; }
            if (!agent.isOnNavMesh) return;
            agent.isStopped = false;
            foreach (var door in _doors)
            {
                if (door == null) continue;
                Vector3 offset = door.transform.position - chaser.transform.position;
                offset.y = 0;
                if (Mathf.Abs(door.transform.position.y - chaser.transform.position.y) > 3f) continue;
                if (offset.sqrMagnitude < 4.5f * 4.5f) door.Open();
                if (offset.sqrMagnitude < 2.2f * 2.2f && door.IsOpening)
                { agent.isStopped = true; return; }
            }
            _pathTimer -= Time.deltaTime;
            if (_pathTimer <= 0)
            {
                _pathTimer = 0.15f;
                if (NavMesh.SamplePosition(player.transform.position, out var target, 2f, NavMesh.AllAreas))
                    agent.SetDestination(target.position);
            }
            Vector3 difference = player.transform.position - chaser.transform.position;
            difference.y = 0;
            if (difference.sqrMagnitude <= catchDistance * catchDistance &&
                Mathf.Abs(player.transform.position.y - chaser.transform.position.y) < 2f &&
                HasClearCatchLine())
            {
                Finish(ChasePhase.Caught);
                stress.SetStress(stress.MaximumStress, this);
            }
        }

        public void SetThreatSlowPaused(bool paused, float motionScale)
        {
            if (paused)
            {
                if (!IsThreatActive || _slowPauseActive) return;
                _slowPauseMotionScale = Mathf.Clamp(motionScale, 0.01f, 0.5f);
                _slowPauseActive = true;
                if (_chaserAnimator != null)
                {
                    _animatorUpdateModeBeforePause = _chaserAnimator.updateMode;
                    _animatorSpeedBeforePause = _chaserAnimator.speed;
                    _animatorStateCached = true;
                    _chaserAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
                    _chaserAnimator.speed = _animatorSpeedBeforePause * _slowPauseMotionScale;
                }
                return;
            }

            _slowPauseActive = false;
            if (_animatorStateCached && _chaserAnimator != null)
            {
                _chaserAnimator.updateMode = _animatorUpdateModeBeforePause;
                _chaserAnimator.speed = _animatorSpeedBeforePause;
            }
            _animatorStateCached = false;
            if (_phase == ChasePhase.Chasing && agent != null && agent.enabled && agent.isOnNavMesh)
                agent.isStopped = false;
        }

        private void UpdateThreatSlowPause()
        {
            if (stress != null && stress.CurrentLevel == StressLevel.Fainted)
            {
                Finish(ChasePhase.Caught);
                return;
            }
            if (agent == null || !agent.enabled || !agent.isOnNavMesh) return;
            if (UsesNightHunter && IsSheltered(PlayerTarget))
            {
                if (_transitDoor == null) LeaveShelter(PlayerTarget);
                return;
            }

            agent.isStopped = false;
            Vector3 direction = agent.steeringTarget - chaser.transform.position;
            direction.y = 0f;
            float unscaledStep = Time.unscaledDeltaTime * _slowPauseMotionScale;
            if (direction.sqrMagnitude > 0.0001f && unscaledStep > 0f)
            {
                direction.Normalize();
                Quaternion targetRotation = Quaternion.LookRotation(direction, Vector3.up);
                chaser.transform.rotation = Quaternion.RotateTowards(chaser.transform.rotation, targetRotation,
                    (UsesNightHunter ? 300f : agent.angularSpeed) * unscaledStep);
                if (!UsesNightHunter || Quaternion.Angle(chaser.transform.rotation, targetRotation) <= 75f)
                    agent.Move(direction * (chaseSpeed * unscaledStep));
            }

            Vector3 difference = player.transform.position - chaser.transform.position;
            difference.y = 0f;
            if (!_enteringClassroom && difference.sqrMagnitude <= catchDistance * catchDistance &&
                Mathf.Abs(player.transform.position.y - chaser.transform.position.y) < 2f && HasClearCatchLine())
            {
                if (UsesNightHunter) BeginCapture();
                else
                {
                    Finish(ChasePhase.Caught);
                    stress.SetStress(stress.MaximumStress, this);
                }
            }
        }

        private static bool HasAngryMarce()
        {
            foreach (var marce in FindObjectsByType<MarceLittleGame>(FindObjectsSortMode.None))
                if (marce.isActiveAndEnabled && marce.IsAngry) return true;
            return false;
        }

        private bool HasClearCatchLine()
        {
            Vector3 origin = chaser.transform.position + Vector3.up;
            Vector3 direction = player.transform.position + Vector3.up - origin;
            foreach (var hit in Physics.RaycastAll(origin, direction.normalized, direction.magnitude,
                1 << 0, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(player.transform) && !hit.transform.IsChildOf(chaser.transform)) return false;
            return true;
        }

        public bool AllRequiredLightsOff
        {
            get
            {
                if (requiredLights == null || requiredLights.Length == 0) return false;
                foreach (var light in requiredLights) if (light == null || light.LightsOn) return false;
                return true;
            }
        }

        public bool TryAllowElevatorTravel()
        {
            if (!IsActive || AllRequiredLightsOff) return true;
            _warningRemaining = 2f;
            return false;
        }

        public void NotifyEscaped()
        {
            if (IsActive && AllRequiredLightsOff)
            {
                if (Run is RunSaveData run)
                {
                    if (UsesNightHunter) run.theThingEscapedDay = run.currentDay;
                    else run.smillyChaseCompleted = true;
                }
                Finish(ChasePhase.Escaped);
            }
        }

        private void RestoreControls()
        {
            if (introductionCamera != null) introductionCamera.enabled = false;
            if (playerCamera != null) playerCamera.enabled = _cameraWasEnabled;
            if (player != null) player.enabled = _playerWasEnabled && (bootstrapper == null || bootstrapper.IsGameplayActive);
        }

        private void Finish(ChasePhase phase)
        {
            SetThreatSlowPaused(false, 1f);
            if (UsesNightHunter) CancelNightReveal();
            else if (_phase == ChasePhase.Introduction || _phase == ChasePhase.BlackFlash) RestoreControls();
            _phase = phase;
            stress?.UnlockIncreases(this);
            if (source != null) source.Stop();
            if (chaseMusicSource != null) chaseMusicSource.Stop();
            if (agent != null && agent.enabled)
            {
                if (agent.isOnNavMesh) agent.isStopped = true;
                agent.enabled = false;
            }
            if (chaser != null) chaser.SetActive(false);
            abnormalDirector?.ReleaseExternalEncounter(this);
        }

        public void ResetEncounter()
        {
            CancelDoorTransit();
            ReleaseHidingSpot();
            Finish(ChasePhase.Idle);
            _cloudSuppressed = false;
            _warningRemaining = 0;
            _powerCutDay = 0;
            _blackoutDialogueEndsAt = 0f;
            _lightCheckDialoguePending = false;
            _lastPatrolOrigin = null;
            _ignoreSightUntil = 0f;
            _lastSighting = float.NegativeInfinity;
            _wasInside = InsideClassroom();
        }

        private void EnsureNavigationRegistered()
        {
            if (_navigationInstance.valid) return;
            if (_navigation == null) _navigation = navigationData;
            if (_navigation != null) _navigationInstance = NavMesh.AddNavMeshData(_navigation);
        }

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (UsesNightHunter && requiredLights != null)
            {
                foreach (var light in requiredLights)
                    if (light != null) light.PowerChecked += CheckBlackoutSwitch;
            }
            EnsureNavigationRegistered();
            if (_huntNavigation != null && !_huntNavigationInstance.valid)
                _huntNavigationInstance = NavMesh.AddNavMeshData(_huntNavigation);
        }

        private void RemoveNavigation()
        {
            if (_navigationInstance.valid) _navigationInstance.Remove();
            _navigationInstance = default;
            if (_huntNavigationInstance.valid) _huntNavigationInstance.Remove();
            _huntNavigationInstance = default;
        }

        private void OnDisable()
        {
            if (UsesNightHunter && requiredLights != null)
            {
                foreach (var light in requiredLights)
                    if (light != null) light.PowerChecked -= CheckBlackoutSwitch;
            }
            _missionHud?.SetLightCheckObjective(false);
            ResetEncounter();
            RemoveNavigation();
        }
        private void OnDestroy()
        {
            RemoveNavigation();
            if (_navigation != null && _ownsNavigation) Destroy(_navigation);
            if (_huntNavigation != null) Destroy(_huntNavigation);
            if (_blackoutDoorOutline != null) Destroy(_blackoutDoorOutline);
            if (_nightHeartbeatLoop != null) Destroy(_nightHeartbeatLoop);
        }

        private Vector3 PlayerTarget => _playerBody != null ? _playerBody.bounds.center : player.transform.position;
        private NavMeshQueryFilter HuntFilter => new() { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };

        private void PrepareNightHunt()
        {
            // MainScene originally shared one source for the scream and the chase loop.
            if (source != null && source == chaseMusicSource)
            {
                chaseMusicSource = source.gameObject.AddComponent<AudioSource>();
                chaseMusicSource.playOnAwake = false;
                chaseMusicSource.outputAudioMixerGroup = source.outputAudioMixerGroup;
                chaseMusicSource.spatialBlend = source.spatialBlend;
                chaseMusicSource.rolloffMode = source.rolloffMode;
                chaseMusicSource.minDistance = source.minDistance;
                chaseMusicSource.maxDistance = source.maxDistance;
            }

            if (huntMap == null || huntElevator == null || !huntElevator.TryGetCabinBounds(out var cabin))
            {
                Debug.LogError("[The Thing] Assign the X10 map and its elevator cabin.", this);
                return;
            }

            _playerBody = player.GetComponent<CharacterController>();
            _movement = player.GetComponent<PlayerMovement>();
            _stressEffects = player.GetComponent<StressEffectsController>();
            _huntPath = new NavMeshPath();
            var roofs = new List<MeshRenderer>();
            var authoredDoors = huntMap.GetComponentsInChildren<ClassroomHidingDoor>();
            foreach (var door in authoredDoors)
            {
                Bounds room = door.Shelter;
                Vector3 min = room.min;
                min.y = huntArea.min.y;
                room.SetMinMax(min, room.max);
                if (!_classroomShelters.Contains(room)) _classroomShelters.Add(room);
            }
            foreach (var renderer in authoredDoors.Length == 0 ? huntMap.GetComponentsInChildren<MeshRenderer>() : System.Array.Empty<MeshRenderer>())
            {
                if (renderer.sharedMaterial == null || renderer.sharedMaterial.name != "roof_class") continue;
                roofs.Add(renderer);
                Bounds room = renderer.bounds;
                Vector3 min = room.min;
                min.y = huntArea.min.y;
                room.SetMinMax(min, room.max);
                _classroomShelters.Add(room);
            }
            if (_classroomShelters.Count == 0)
            {
                Debug.LogError("[The Thing] No classroom roofs found in X10.", this);
                return;
            }
            float verticalScale = Mathf.Abs(huntMap.lossyScale.y);
            if (blackoutDoorOutlineShader != null)
            {
                _blackoutDoorOutline = new Material(blackoutDoorOutlineShader);
                _blackoutDoorOutline.SetFloat("_Width", 0.012f);
                _blackoutDoorOutline.SetColor("_Color", new Color(0.25f, 0.9f, 0.7f, 0.65f));
            }
            foreach (var roof in roofs) ClassroomHidingDoor.Install(this, roof, verticalScale, _blackoutDoorOutline);
            foreach (var door in authoredDoors) door.BindAuthoredDoor(this, _blackoutDoorOutline);
            _classroomDoors = System.Array.FindAll(huntMap.GetComponentsInChildren<ClassroomHidingDoor>(),
                door => door.IsPrimaryLeaf);
            Physics.SyncTransforms();
            _huntCabinCenter = cabin.center;
            Vector3 cabinMin = cabin.min;
            cabinMin.y = huntArea.min.y;
            cabin.SetMinMax(cabinMin, cabin.max);
            var exclusions = new List<Bounds>(_classroomShelters) { cabin };
            _huntNavigation = SmillyChaseNavigation.BuildForHunt(chaser, huntArea, exclusions, agent.agentTypeID);
            if (_huntNavigation != null) _huntNavigationInstance = NavMesh.AddNavMeshData(_huntNavigation);
            if (!_huntNavigationInstance.valid || !NavMesh.SamplePosition(_spawnPosition, out _, 5f, HuntFilter))
            {
                Debug.LogError("[The Thing] No walkable X10 corridor near the spawn.", this);
                return;
            }

            foreach (Transform oldVisual in chaser.transform) oldVisual.gameObject.SetActive(false);
            var visual = Instantiate(nightHunterPrefab, chaser.transform.position, chaser.transform.rotation);
            _hunterVisual = visual.transform;
            _hunterVisual.SetParent(chaser.transform, true);
            _chaserRenderers = visual.GetComponentsInChildren<Renderer>(true);
            _chaserAnimator = visual.GetComponentInChildren<Animator>(true);
            if (_chaserAnimator != null) _chaserAnimator.applyRootMotion = false;
            var glow = new GameObject("The Thing Red Glow").AddComponent<Light>();
            glow.transform.SetParent(_hunterVisual, false);
            glow.transform.localPosition = new Vector3(0f, 1.65f, 0.28f);
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.035f, 0.015f);
            glow.intensity = 38f;
            glow.range = 22f;
            glow.shadows = LightShadows.Soft;

        }

        private bool TryStartNightHunt()
        {
            var run = Run;
            if (_phase != ChasePhase.Idle || !GameplayRunning || !IsPlayerInHuntArea ||
                shift.CurrentGameHour < huntStartHour ||
                stress.CurrentLevel == StressLevel.Fainted || (run != null && run.theThingEscapedDay == run.currentDay) ||
                _hunterVisual == null || !NavMesh.SamplePosition(_spawnPosition, out var spawn, 5f, HuntFilter))
                return false;

            chaser.transform.SetPositionAndRotation(spawn.position, _spawnRotation);
            chaser.SetActive(true);
            agent.enabled = true;
            if (!agent.isOnNavMesh)
            {
                agent.enabled = false;
                chaser.SetActive(false);
                return false;
            }
            agent.updateRotation = false;
            StartNightAmbience();
            if (ShouldPlayNightReveal) BeginNightReveal();
            else LeaveShelter(_spawnPosition);
            UpdateNightHeartbeat();
            return true;
        }

        private void UpdateNightHunt()
        {
            UpdateNightHeartbeat();
            if (_nightRevealAudio != null)
                _nightRevealAudio.volume = nightAmbienceVolume *
                    (HasNightHeartbeat ? Mathf.Lerp(1f, 0.3f, HunterProximity) : 1f);
            UpdateNightChaseMusic();
            bool playerInHuntArea = IsPlayerInHuntArea;
            if (playerInHuntArea && shift.CurrentGameHour >= huntStartHour)
                AnnounceBlackout(NightHuntDay);
            bool powerCut = HasBlackoutThisShift;
            UpdateLightCheckObjective(powerCut, playerInHuntArea && powerCut && !HasCheckedBlackout &&
                _phase != ChasePhase.Revealing && (!_nightRevealSeen || NightHuntDay != 1));
            if (playerInHuntArea && _lightCheckDialoguePending && _phase != ChasePhase.Revealing &&
                Time.time >= _blackoutDialogueEndsAt)
                ShowLightCheckDialogue();
            UpdateLightsMission();
            bool showDoorOutlines = powerCut && _phase != ChasePhase.Escaped;
            if (_showBlackoutDoorOutlines != showDoorOutlines)
            {
                _showBlackoutDoorOutlines = showDoorOutlines;
                foreach (var door in _classroomDoors)
                {
                    if (showDoorOutlines && (door.IsOpen || door.IsOpening)) door.SetBothOpen(false);
                    door.SetBlackoutOutline(showDoorOutlines);
                }
            }
            if (_phase == ChasePhase.Idle)
            {
                if (!_cloudSuppressed) TryStartNightHunt();
                return;
            }
            if (!IsActive || !agent.isOnNavMesh) return;
            if (stress.CurrentLevel == StressLevel.Fainted)
            {
                Finish(ChasePhase.Caught);
                return;
            }

            if (_phase == ChasePhase.AwaitingReveal)
            {
                UpdateNightReveal();
                return;
            }
            if (_phase == ChasePhase.Revealing) return;

            Vector3 target = PlayerTarget;
            bool protectedPlayer = IsSheltered(target) || !huntArea.Contains(target);
            if (_phase == ChasePhase.Alerted)
            {
                UpdateSightAlert(target, protectedPlayer);
                return;
            }
            if (_phase == ChasePhase.Chasing && protectedPlayer && _transitDoor == null) LeaveShelter(target);
            UpdateNightHunterMotion(_phase == ChasePhase.Chasing,
                _phase == ChasePhase.InvestigatingNoise ? patrolSpeed : (float?)null);

            _pathTimer -= Time.deltaTime;
            if (_pathTimer > 0f) return;
            _pathTimer = 0.18f;

            if (!protectedPlayer && Time.time >= _ignoreSightUntil && CanSeePlayer(target))
            {
                if (_phase != ChasePhase.Chasing)
                {
                    BeginSightAlert(target);
                    return;
                }
                _lostSightSeconds = 0f;
                _lastSighting = Time.time;
                if (NavMesh.SamplePosition(target, out var hit, 2.5f, HuntFilter)) SetHuntDestination(hit.position);
                Vector3 offset = target - chaser.transform.position;
                if (!_enteringClassroom && Mathf.Abs(offset.y) < 2.5f &&
                    Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude <= catchDistance * catchDistance)
                {
                    BeginCapture();
                    return;
                }
            }
            else if (_phase == ChasePhase.Chasing)
            {
                _lostSightSeconds += 0.18f;
                if (_lostSightSeconds >= 5f) BeginPatrol();
            }

            if ((_phase == ChasePhase.Patrolling || _phase == ChasePhase.InvestigatingNoise) &&
                TryInvestigateNoise(target))
                return;

            if (_phase == ChasePhase.InvestigatingNoise)
            {
                if (!agent.pathPending && (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance))
                {
                    _noiseSearchElapsed += 0.18f;
                    if (_noiseSearchElapsed >= noiseSearchSeconds) BeginPatrol();
                }
                return;
            }

            if (_phase == ChasePhase.Patrolling && !agent.pathPending &&
                (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance))
            {
                if (_patrolHasDestination)
                {
                    _patrolHasDestination = false;
                    agent.ResetPath();
                    _patrolPauseUntil = Time.time + Random.Range(0.3f, 1.5f);
                }
                if (Time.time >= _patrolPauseUntil) PickPatrolDestination();
            }
        }

        private bool TryInvestigateNoise(Vector3 target)
        {
            var cart = PushableCart.Active;
            bool hearingCart = cart != null && cart.IsPushedBy(player.transform) && cart.IsRolling;
            bool hearingSprint = _movement != null && _movement.IsSprinting && _movement.IsGrounded &&
                Vector3.ProjectOnPlane(_movement.CurrentVelocity, Vector3.up).sqrMagnitude > 0.15f * 0.15f;
            if (!hearingCart && !hearingSprint) return false;

            Vector3 sound = hearingCart ? cart.BodyCenter : target;
            if (!huntArea.Contains(sound) || !TryFindNoiseDestination(sound, out Vector3 destination))
                return false;

            if (_phase == ChasePhase.InvestigatingNoise && (destination - _noiseDestination).sqrMagnitude < 1f)
                return false;

            if (!agent.CalculatePath(destination, _huntPath) ||
                _huntPath.status != NavMeshPathStatus.PathComplete || !agent.SetPath(_huntPath))
                return false;

            _noiseDestination = destination;
            _noiseSearchElapsed = 0f;
            _phase = ChasePhase.InvestigatingNoise;
            agent.isStopped = false;
            return true;
        }

        private bool TryFindNoiseDestination(Vector3 sound, out Vector3 destination)
        {
            destination = default;
            if (IsClassroomShelter(sound))
            {
                float bestDistance = float.PositiveInfinity;
                foreach (var door in _classroomDoors)
                {
                    if (!door.BelongsToRoomAt(sound)) continue;
                    Vector3 outside = door.Center - door.Inward * Mathf.Max(2f, door.LeafWidth);
                    outside.y = sound.y;
                    float distance = (sound - outside).sqrMagnitude;
                    if (distance >= bestDistance ||
                        !NavMesh.SamplePosition(outside, out var entrance, 2.5f, HuntFilter) ||
                        Vector3.Dot(entrance.position - door.Center, door.Inward) >= 0f ||
                        IsSheltered(entrance.position))
                        continue;

                    bestDistance = distance;
                    destination = entrance.position;
                }
                if (bestDistance < float.PositiveInfinity) return true;
            }

            if (!NavMesh.SamplePosition(sound, out var hit, 4f, HuntFilter) || IsSheltered(hit.position))
                return false;

            destination = hit.position;
            return true;
        }

        private void BeginSightAlert(Vector3 target)
        {
            _phase = ChasePhase.Alerted;
            _visualAlertTarget = target;
            _lastSighting = Time.time;
            _timer = sightScreamSeconds;
            agent.ResetPath();
            agent.isStopped = true;
            if (_chaserAnimator != null) _chaserAnimator.speed = 0f;
            if (source != null && scream != null) source.PlayOneShot(scream, screamVolume);
        }

        private void UpdateSightAlert(Vector3 target, bool protectedPlayer)
        {
            if (!protectedPlayer && CanSeePlayer(target))
            {
                _visualAlertTarget = target;
                _lastSighting = Time.time;
            }

            Vector3 direction = Vector3.ProjectOnPlane(_visualAlertTarget - agent.nextPosition, Vector3.up);
            if (direction.sqrMagnitude > 0.01f)
                chaser.transform.rotation = Quaternion.RotateTowards(chaser.transform.rotation,
                    Quaternion.LookRotation(direction), 300f * Time.deltaTime);

            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            if (protectedPlayer && _transitDoor == null)
            {
                BeginPatrol();
                return;
            }

            BeginPursuit();
            if (NavMesh.SamplePosition(_visualAlertTarget, out var hit, 2.5f, HuntFilter))
                SetHuntDestination(hit.position);
        }

        private void UpdateLightsMission()
        {
            if (mission == null || !mission.IsAccepted || mission.AreAllObjectivesCompleted || requiredLights == null)
                return;

            int off = 0;
            foreach (var light in requiredLights)
                if (light != null && !light.SwitchOn) off += light.ControlledGroupCount;

            mission.SyncLightsOffProgress(off);
        }

        private void UpdateLightCheckObjective(bool powerCut, bool needsCheck)
        {
            if (huntMap != null)
            {
                foreach (var light in huntMap.GetComponentsInChildren<LightSwitchInteract>())
                    light.SetPowerCut(powerCut);
            }
            if (requiredLights != null)
            {
                foreach (var light in requiredLights)
                {
                    if (light == null) continue;
                    light.SetPowerCut(powerCut);
                    light.SetPowerCheckAvailable(needsCheck);
                }
            }
            _missionHud?.SetLightCheckObjective(needsCheck);
        }

        private void CheckBlackoutSwitch(GameObject interactor)
        {
            if (!GameplayRunning || !IsPlayerInHuntArea || !HasBlackoutThisShift ||
                interactor != player.gameObject) return;
            var run = Run;
            int day = NightHuntDay;
            _lightCheckedDay = day;
            if (run != null) run.theThingLightCheckedDay = day;
            UpdateLightCheckObjective(true, false);
            _lightCheckDialoguePending = true;
        }

        private void ShowLightCheckDialogue()
        {
            _lightCheckDialoguePending = false;
            PlayerDialogueUI.ShowForSeconds(BlackoutDialogueSeconds, GameLocalization.Pair(
                "Mất điện rồi. Công tắc không bật được đèn.",
                "The power's out. The switch won't turn the lights back on."));
        }

        private void AnnounceBlackout(int day)
        {
            var run = Run;
            if (_powerCutDay == day || run?.theThingBlackoutDay == day) return;

            _powerCutDay = day;
            if (run != null) run.theThingBlackoutDay = day;
            _blackoutDialogueEndsAt = Time.time + BlackoutDialogueSeconds;
            PlayerDialogueUI.ShowForSeconds(BlackoutDialogueSeconds, GameLocalization.Pair(
                "Ơ, sao đèn tự nhiên tắt vậy?", "Huh? Why did the lights suddenly go out?"));
            if (breakerSfx == null) return;
            if (_breakerAudio == null)
            {
                _breakerAudio = gameObject.AddComponent<AudioSource>();
                _breakerAudio.playOnAwake = false;
                _breakerAudio.spatialBlend = 0f;
            }
            _breakerAudio.PlayOneShot(breakerSfx, breakerVolume);
        }

        private bool IsSheltered(Vector3 target)
        {
            if (huntElevator != null && huntElevator.IsInsideCabin(target)) return true;
            return IsClassroomShelter(target);
        }

        private bool IsClassroomShelter(Vector3 target)
        {
            foreach (Bounds room in _classroomShelters)
                if (room.Contains(target)) return true;
            return false;
        }

        private bool CanSeePlayer(Vector3 target)
        {
            Vector3 offset = target - chaser.transform.position;
            Vector3 horizontal = Vector3.ProjectOnPlane(offset, Vector3.up);
            bool nearby = horizontal.sqrMagnitude <= closeAwarenessRadius * closeAwarenessRadius;
            Vector3 eye = chaser.transform.position + Vector3.up * 3.5f;
            Vector3 direction = target - eye;
            float distance = direction.magnitude;
            if (horizontal.sqrMagnitude > sightDistance * sightDistance ||
                (!nearby && Vector3.Dot(chaser.transform.forward, horizontal.normalized) < 0.15f))
                return false;
            foreach (var hit in Physics.RaycastAll(eye, direction.normalized, distance,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(player.transform) && !hit.transform.IsChildOf(chaser.transform))
                    return false;
            return true;
        }

        private void UpdateNightHunterMotion(bool pursuing, float? speed = null)
        {
            TurnAlongPath(Time.deltaTime, pursuing, speed);
            if (_chaserAnimator != null)
                _chaserAnimator.speed = agent.isStopped && agent.hasPath
                    ? 0.38f : Mathf.Clamp(agent.velocity.magnitude / chaseSpeed, 0f, 1.25f);
        }

        private void TurnAlongPath(float deltaTime, bool pursuing, float? speed = null)
        {
            agent.speed = speed ?? (pursuing ? chaseSpeed : _patrolTravelSpeed);
            if (!agent.hasPath)
            {
                agent.isStopped = false;
                return;
            }
            Vector3 direction = Vector3.ProjectOnPlane(agent.steeringTarget - chaser.transform.position, Vector3.up);
            if (direction.sqrMagnitude < 0.01f)
            {
                agent.isStopped = false;
                return;
            }
            Quaternion heading = Quaternion.LookRotation(direction);
            chaser.transform.rotation = Quaternion.RotateTowards(chaser.transform.rotation, heading,
                (pursuing ? 300f : 165f) * deltaTime);
            agent.isStopped = Quaternion.Angle(chaser.transform.rotation, heading) > 75f;
        }

        private void PickPatrolDestination(Vector3? awayFrom = null, Vector3 heading = default)
        {
            Vector3 origin = agent.nextPosition;
            bool startWithNearbySearch = Random.value < 0.45f;
            for (int i = 0; i < 72; i++)
            {
                Vector3 point;
                if (heading.sqrMagnitude > 0.01f && i < 20)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, heading);
                    point = origin + heading * (12f + i % 4 * 5f) + side * ((i / 4 - 2) * 2f);
                }
                else if ((i % 2 == 0) == startWithNearbySearch)
                {
                    Vector2 offset = Random.insideUnitCircle * 40f;
                    point = origin + new Vector3(offset.x, 0f, offset.y);
                }
                else
                    point = new Vector3(Random.Range(huntArea.min.x, huntArea.max.x), origin.y,
                        Random.Range(huntArea.min.z, huntArea.max.z));

                if (!huntArea.Contains(point) || !NavMesh.SamplePosition(point, out var hit, 3f, HuntFilter) ||
                    (hit.position - origin).sqrMagnitude < 100f ||
                    (hit.position - _spawnPosition).sqrMagnitude < SpawnAvoidanceRadius * SpawnAvoidanceRadius ||
                    (hit.position - _huntCabinCenter).sqrMagnitude < 144f ||
                    (i < 48 && _lastPatrolOrigin is Vector3 previous && (hit.position - previous).sqrMagnitude < 144f) ||
                    (i < 48 && awayFrom is Vector3 shelter &&
                        (hit.position - shelter).sqrMagnitude < (origin - shelter).sqrMagnitude + 36f) ||
                    !agent.CalculatePath(hit.position, _huntPath) || _huntPath.status != NavMeshPathStatus.PathComplete)
                    continue;

                Vector3[] corners = _huntPath.corners;
                if (i < 28 && heading.sqrMagnitude > 0.01f && corners.Length > 1 &&
                    Vector3.Dot(corners[1] - origin, heading) < 0f)
                    continue;
                if (i < 56 && (origin - _spawnPosition).sqrMagnitude > SpawnAvoidanceRadius * SpawnAvoidanceRadius &&
                    PathPassesSpawn(corners)) continue;
                if (!agent.SetPath(_huntPath)) continue;

                _lastPatrolOrigin = origin;
                _patrolHasDestination = true;
                _patrolTravelSpeed = patrolSpeed * Random.Range(0.85f, 1.15f);
                agent.speed = _patrolTravelSpeed;
                return;
            }

            _patrolPauseUntil = Time.time + 0.3f;
        }

        private bool PathPassesSpawn(Vector3[] corners)
        {
            for (int i = 1; i < corners.Length; i++)
            {
                Vector3 segment = corners[i] - corners[i - 1];
                if (segment.sqrMagnitude < 0.01f) continue;
                float t = Mathf.Clamp01(Vector3.Dot(_spawnPosition - corners[i - 1], segment) / segment.sqrMagnitude);
                if ((_spawnPosition - (corners[i - 1] + segment * t)).sqrMagnitude < 100f) return true;
            }
            return false;
        }

        private bool SetHuntDestination(Vector3 point) => agent.CalculatePath(point, _huntPath) &&
            _huntPath.status == NavMeshPathStatus.PathComplete && agent.SetPath(_huntPath);

        private void BeginPatrol()
        {
            StopPursuit();
            _phase = ChasePhase.Patrolling;
            _pathTimer = 0f;
            _patrolPauseUntil = 0f;
            _patrolHasDestination = false;
            agent.isStopped = false;
            agent.ResetPath();
            _patrolTravelSpeed = patrolSpeed;
            agent.speed = _patrolTravelSpeed;
        }

        private void BeginPursuit()
        {
            bool alreadyScreamed = _phase == ChasePhase.Alerted;
            _phase = ChasePhase.Chasing;
            _lostSightSeconds = 0f;
            agent.speed = chaseSpeed;
            agent.isStopped = false;
            abnormalDirector?.TryReserveExternalEncounter(this);
            stress.LockIncreases(this);
            if (!alreadyScreamed && source != null && scream != null) source.PlayOneShot(scream, screamVolume);
            if (chaseMusicSource == null || chaseMusic == null) return;
            _chaseMusicGain = 1f;
            chaseMusicSource.volume = chaseMusicVolume;
            if (!chaseMusicSource.isPlaying || chaseMusicSource.clip != chaseMusic)
            {
                chaseMusicSource.clip = chaseMusic;
                chaseMusicSource.loop = true;
                chaseMusicSource.Play();
            }
        }

        private void UpdateNightChaseMusic()
        {
            if (chaseMusicSource == null || !chaseMusicSource.isPlaying) return;
            float targetGain = _phase == ChasePhase.Chasing ? 1f : 0f;
            _chaseMusicGain = Mathf.MoveTowards(_chaseMusicGain, targetGain, Time.deltaTime / chaseMusicFadeSeconds);
            chaseMusicSource.volume = chaseMusicVolume * _chaseMusicGain;
            if (_chaseMusicGain <= 0f) chaseMusicSource.Stop();
        }

        private void LeaveShelter(Vector3 target, ClassroomHidingDoor door = null)
        {
            Vector3 origin = agent.nextPosition;
            Vector3 awayFromSpawn = Vector3.ProjectOnPlane(origin - _spawnPosition, Vector3.up);
            Vector3 heading = Vector3.ProjectOnPlane(agent.desiredVelocity, Vector3.up).normalized;
            if (heading.sqrMagnitude < 0.01f) heading = chaser.transform.forward;
            if (door != null)
            {
                Vector3 corridor = Vector3.Cross(Vector3.up, door.Inward);
                float away = Vector3.Dot(corridor, awayFromSpawn);
                float direction = Mathf.Abs(away) > 1f ? away : Vector3.Dot(corridor, heading);
                heading = direction < 0f ? -corridor : corridor;
            }
            else if (huntElevator.IsInsideCabin(target))
                heading = Vector3.ProjectOnPlane(origin - _huntCabinCenter, Vector3.up).normalized;
            else if (awayFromSpawn.sqrMagnitude > 1f && Vector3.Dot(heading, awayFromSpawn) < 0f)
                heading = awayFromSpawn.normalized;

            SetThreatSlowPaused(false, 1f);
            BeginPatrol();
            _ignoreSightUntil = Time.time + 2f;
            PickPatrolDestination(target, heading);
        }

        internal ClassroomHidingDoor FindGuidanceDoor(Transform lightSwitch, Vector3 entrancePoint)
        {
            ClassroomHidingDoor closest = null;
            float distance = float.PositiveInfinity;
            Vector3 classroomPoint = classroomZone != null ? classroomZone.bounds.center : lightSwitch.position;
            foreach (var candidate in _classroomDoors)
            {
                if (!candidate.BelongsToRoomAt(classroomPoint)) continue;
                float score = Vector3.ProjectOnPlane(candidate.Center - entrancePoint, Vector3.up).sqrMagnitude;
                if (score >= distance) continue;
                closest = candidate;
                distance = score;
            }
            return closest;
        }

        public string ClassroomDoorPrompt(ClassroomHidingDoor door)
        {
            if (!GameplayRunning || _doorTransit != null || _phase == ChasePhase.Capturing ||
                _phase == ChasePhase.Revealing || _playerBody == null)
                return string.Empty;
            if (_hidingDoor != null && _hidingDoor != door) return string.Empty;
            if (_hidingDoor == door)
                return GameLocalization.Pair("[E] Ra ngoài\n[A/D] Hé cửa trái/phải",
                    "[E] Leave classroom\n[A/D] Peek left/right");
            if (!HasBlackoutThisShift)
                return door.IsOpen || door.IsOpening ? string.Empty : GameLocalization.Pair("[E] Kéo mở cửa lớp", "[E] Pull classroom door open");
            if (door.IsInside(PlayerTarget))
                return GameLocalization.Pair("[E] Ra hành lang", "[E] Leave classroom");
            return IsActive && shift.CurrentGameHour >= huntStartHour
                ? GameLocalization.Pair("[E] Trốn vào lớp học", "[E] Hide in classroom") : string.Empty;
        }

        public void TryUseClassroomDoor(ClassroomHidingDoor door, GameObject interactor)
        {
            if (interactor != player.gameObject || string.IsNullOrEmpty(ClassroomDoorPrompt(door))) return;
            if (!HasBlackoutThisShift)
            {
                StartCoroutine(door.OpenBoth());
                return;
            }
            Vector3 target = PlayerTarget;
            bool entering = _hidingDoor != door && !door.IsInside(target);
            bool seen = entering && _phase != ChasePhase.AwaitingReveal && _phase != ChasePhase.Alerted &&
                Time.time >= _ignoreSightUntil &&
                HunterDistanceSquared(target) <= FastestHeartbeatDistance * FastestHeartbeatDistance &&
                (CanSeePlayer(target) || (_phase == ChasePhase.Chasing && Time.time - _lastSighting < 0.4f));
            if (_hidingDoor == door)
            {
                RestoreHidingView(closeDoor: false);
                player.transform.rotation = Quaternion.LookRotation(-door.Inward);
                player.GetComponent<PlayerLook>()?.RestoreCameraPitch(0f);
            }
            _transitDoor = door;
            _enteringClassroom = entering;
            player.LockScriptedControls(this, blockInteraction: true);
            _doorTransit = StartCoroutine(CrossClassroomDoor(door, entering, seen));
        }

        private IEnumerator CrossClassroomDoor(ClassroomHidingDoor door, bool entering, bool seen)
        {
            float clearance = Mathf.Max(0.8f, _playerBody.radius + 0.4f);
            Vector3 start = door.TransitPoint(!entering, _playerBody.radius);
            Vector3 end = door.TransitPoint(entering, _playerBody.radius);
            start.y = end.y = player.transform.position.y;
            yield return WalkTo(start);
            yield return door.SwingBoth(true, 0.35f);
            yield return WalkTo(end);
            if (Mathf.Abs(Vector3.Dot(PlayerTarget - door.Center, door.Inward)) >= clearance * 0.8f)
                yield return door.SwingBoth(false, 0.3f);

            bool reachedShelter = entering && door.IsInside(PlayerTarget);
            _doorTransit = null;
            _transitDoor = null;
            _enteringClassroom = false;
            if (!reachedShelter)
            {
                if (!entering && door.IsInside(PlayerTarget) && _hidingDoor == door)
                    HoldHidingSpot(door);
                else
                    ReleaseHidingSpot();
                yield break;
            }

            if (seen && TrySetDoorCaptureApproach(door))
            {
                BeginCapture(door);
                yield break;
            }

            if (_phase == ChasePhase.Chasing) LeaveShelter(PlayerTarget, door);
            HoldHidingSpot(door);
        }

        private void HoldHidingSpot(ClassroomHidingDoor door, bool scripted = false)
        {
            _hidingDoor = door;
            player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            player.LockScriptedControls(this, blockInteraction: scripted, scriptedInteraction: scripted ? null : door);
            var look = player.GetComponent<PlayerLook>();
            if (look == null || look.PlayerCamera == null) return;
            look.SetScriptedView(true);
            _hidingCamera = look.PlayerCamera;
            _hidingCameraHome = _hidingCamera.localPosition;
            _hidingCameraRotation = _hidingCamera.localRotation;
            if (_hidingCamera.TryGetComponent(out Camera view))
            {
                _hidingCameraNearClip = view.nearClipPlane;
                view.nearClipPlane = Mathf.Min(view.nearClipPlane, 0.08f);
            }
            _isPeeking = false;
            _peekDoor = door;
            _peekOpening = 0f;
            _peekYaw = 0f;
        }

        private void ReleaseHidingSpot()
        {
            RestoreHidingView();
            _hidingDoor = null;
            if (player != null) player.UnlockScriptedControls(this);
        }

        private void UpdateHidingView()
        {
            if (_hidingCamera == null) return;
            if (!_revealPeek)
            {
                Keyboard keyboard = Keyboard.current;
                bool leftHeld = keyboard?.aKey.isPressed == true;
                bool rightHeld = keyboard?.dKey.isPressed == true;
                ClassroomHidingDoor requestedLeaf = leftHeld != rightHeld ? _hidingDoor.GetPeekLeaf(leftHeld) : null;
                if (requestedLeaf != null && _peekOpening == 0f) _peekDoor = requestedLeaf;

                _isPeeking = requestedLeaf == _peekDoor;
                if (_isPeeking && PlayerLook.Instance != null && PlayerInputs.Instance != null)
                    _peekYaw = Mathf.Clamp(_peekYaw +
                        PlayerLook.Instance.GetLookYawDelta(PlayerInputs.Instance.LookInput.x), -30f, 30f);
                else if (_peekOpening == 0f)
                    _peekYaw = 0f;
            }

            if (_isPeeking && CanBeCaughtWhilePeeking(_peekDoor))
            {
                BeginCapture(_peekDoor, caughtWhilePeeking: true,
                    approachDoor: TrySetDoorCaptureApproach(_peekDoor));
                return;
            }

            float blend = 1f - Mathf.Exp(-15f * Time.deltaTime);
            float opening = _isPeeking ? 0.75f : 0f;
            if (!Mathf.Approximately(_peekOpening, opening))
            {
                _peekOpening = Mathf.Lerp(_peekOpening, opening, blend);
                if (Mathf.Abs(_peekOpening - opening) < 0.001f) _peekOpening = opening;
                _peekDoor.SetPeekOpening(_peekOpening);
                Physics.SyncTransforms();
            }
            Vector3 outward = -_hidingDoor.Inward;
            Vector3 right = Vector3.Cross(Vector3.up, outward);
            Vector3 home = _hidingCamera.parent.TransformPoint(_hidingCameraHome);
            float lean = Mathf.InverseLerp(0.15f, 0.65f, _peekOpening);
            Vector3 towardOpening = Vector3.ProjectOnPlane(_peekDoor.PeekPosition - home, Vector3.up);
            Vector3 sideways = Vector3.Project(towardOpening, right);
            float align = Mathf.InverseLerp(0f, 0.45f, lean);
            float stepOut = Mathf.InverseLerp(0.45f, 1f, lean);
            Vector3 viewPosition = ClampPeekTravel(home, sideways * align);
            viewPosition = ClampPeekTravel(viewPosition, (towardOpening - sideways - Vector3.up * 0.08f) * stepOut);
            float peekSide = Mathf.Sign(Vector3.Dot(_peekDoor.TowardFreeEdge, right));
            Vector3 peekDirection = Quaternion.AngleAxis(55f * peekSide + _peekYaw, Vector3.up) * outward - Vector3.up * 0.08f;
            if (_revealPeek && chaser != null)
            {
                Vector3 towardHunter = (ChaserBounds().center - viewPosition).normalized;
                peekDirection = towardHunter + outward * Mathf.Max(0f, 0.12f - Vector3.Dot(towardHunter, outward));
            }
            Vector3 lookDirection = Vector3.Slerp(outward, peekDirection, lean);
            Quaternion viewRotation = Quaternion.LookRotation(lookDirection) *
                Quaternion.AngleAxis(-13f * peekSide * lean, Vector3.forward);
            _hidingCamera.position = Vector3.Lerp(_hidingCamera.position, viewPosition, blend);
            _hidingCamera.rotation = Quaternion.Slerp(_hidingCamera.rotation, viewRotation, blend);
        }

        private Vector3 ClampPeekTravel(Vector3 origin, Vector3 offset)
        {
            float distance = offset.magnitude;
            if (distance <= 0.001f) return origin;

            Vector3 direction = offset / distance;
            foreach (RaycastHit hit in Physics.SphereCastAll(origin, 0.08f, direction, distance,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!hit.transform.IsChildOf(player.transform))
                    distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance - 0.02f));
            return origin + direction * distance;
        }

        private bool CanBeCaughtWhilePeeking(ClassroomHidingDoor door)
        {
            if (_revealPeek || _nightRevealRoutine != null || !HasNightHunterInArea ||
                (_phase != ChasePhase.Patrolling && _phase != ChasePhase.InvestigatingNoise &&
                 _phase != ChasePhase.Alerted && _phase != ChasePhase.Chasing) ||
                door.IsInside(chaser.transform.position))
                return false;

            return HunterDistanceSquared(door.PeekPosition) <= PeekCaptureDistance * PeekCaptureDistance ||
                HunterDistanceSquared(PlayerTarget) <= PeekCaptureDistance * PeekCaptureDistance;
        }

        private void RestoreHidingView(bool closeDoor = true)
        {
            if (_hidingCamera == null) return;
            _hidingCamera.SetLocalPositionAndRotation(_hidingCameraHome, _hidingCameraRotation);
            if (_hidingCamera.TryGetComponent(out Camera view)) view.nearClipPlane = _hidingCameraNearClip;
            _hidingCamera = null;
            if (player != null) player.GetComponent<PlayerLook>()?.SetScriptedView(false);
            if (_peekDoor != null && (closeDoor || _peekDoor != _hidingDoor)) _peekDoor.CloseImmediately();
            _peekDoor = null;
        }

        public void RestoreHidingSpot()
        {
            if (_playerBody == null || huntMap == null) return;
            ClassroomHidingDoor closest = null;
            float closestDistance = 2.25f;
            Vector3 position = PlayerTarget;
            foreach (var door in _classroomDoors)
            {
                float distance = Vector3.ProjectOnPlane(door.Center - position, Vector3.up).sqrMagnitude;
                if (!door.IsInside(position) || distance >= closestDistance) continue;
                closest = door;
                closestDistance = distance;
            }
            if (closest != null) HoldHidingSpot(closest);
        }

        private IEnumerator WalkTo(Vector3 destination)
        {
            for (float elapsed = 0f; elapsed < 1.25f; elapsed += Time.deltaTime)
            {
                Vector3 offset = Vector3.ProjectOnPlane(destination - player.transform.position, Vector3.up);
                if (offset.sqrMagnitude <= 0.025f) yield break;
                Vector3 step = Vector3.ClampMagnitude(offset, 4f * Time.deltaTime);
                _playerBody.Move(step + Vector3.down * (2f * Time.deltaTime));
                yield return null;
            }
        }

        private void CancelDoorTransit()
        {
            if (_doorTransit == null) return;
            StopCoroutine(_doorTransit);
            _doorTransit = null;
            _transitDoor.SetBothOpen(false);
            _transitDoor = null;
            _enteringClassroom = false;
            player.UnlockScriptedControls(this);
        }

        private bool TrySetDoorCaptureApproach(ClassroomHidingDoor door)
        {
            if (agent == null || !agent.isOnNavMesh) return false;
            Vector3 outside = door.Center - door.Inward * 1.25f;
            outside.y = agent.nextPosition.y;
            return NavMesh.SamplePosition(outside, out var approach, 1.3f, HuntFilter) &&
                !door.IsInside(approach.position) && SetHuntDestination(approach.position);
        }

        private void BeginCapture(ClassroomHidingDoor door = null, bool caughtWhilePeeking = false, bool approachDoor = true)
        {
            if (_phase == ChasePhase.Capturing) return;
            CancelDoorTransit();
            ReleaseHidingSpot();
            SetThreatSlowPaused(false, 1f);
            _phase = ChasePhase.Capturing;
            player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            if (chaseMusicSource != null) chaseMusicSource.Stop();
            if (_nightRevealHeartbeatAudio != null) _nightRevealHeartbeatAudio.Stop();
            stress.LockIncreases(this);
            if (_stressEffects != null &&
                _stressEffects.PlayTheThingDeath(door != null, CapturePlayer(door, approachDoor), caughtWhilePeeking)) return;
            Finish(ChasePhase.Caught);
            stress.SetStress(stress.MaximumStress, this);
        }

        private IEnumerator CapturePlayer(ClassroomHidingDoor door, bool approachDoor)
        {
            if (agent.enabled && agent.isOnNavMesh)
            {
                if (door != null && approachDoor)
                {
                    agent.speed = chaseSpeed;
                    agent.isStopped = false;
                    if (_chaserAnimator != null) _chaserAnimator.speed = 1f;
                    for (float elapsed = 0f; elapsed < 4f &&
                         (agent.pathPending || agent.remainingDistance > 0.55f); elapsed += Time.unscaledDeltaTime)
                    {
                        TurnAlongPath(Time.deltaTime, pursuing: true);
                        yield return null;
                    }
                }
                agent.isStopped = true;
            }
            if (door != null) yield return door.Swing(true, 0.26f);
            agent.enabled = false;
            yield return TheThingCaptureAnimation.Play(chaser.transform, _chaserAnimator, _playerBody,
                playerCamera != null ? playerCamera.transform : player.GetComponent<PlayerLook>()?.PlayerCamera,
                door, captureSfx, captureVolume);
            // The blackout routine covers the last pose before the monster is hidden.
            stress.UnlockIncreases(this);
            stress.SetStress(stress.MaximumStress, this);
        }

        internal void FinishCapture()
        {
            if (_phase == ChasePhase.Capturing) Finish(ChasePhase.Caught);
        }

        private void StopPursuit()
        {
            stress.UnlockIncreases(this);
            if (source != null) source.Stop();
            abnormalDirector?.ReleaseExternalEncounter(this);
        }

    }
}
