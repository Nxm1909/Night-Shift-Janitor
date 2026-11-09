using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using UnityEngine.AI;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DefaultExecutionOrder(-100)]
    public sealed class SmillyChaseEncounter : MonoBehaviour, IThreatSlowPauseParticipant
    {
        public enum ChasePhase { Idle, Introduction, BlackFlash, Chasing, Escaped, Caught }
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

        public ChasePhase Phase => _phase;
        public bool IsActive => _phase == ChasePhase.Introduction || _phase == ChasePhase.BlackFlash || _phase == ChasePhase.Chasing;
        public bool IsThreatActive => _phase == ChasePhase.Chasing && isActiveAndEnabled && chaser != null && chaser.activeInHierarchy;
        public bool ShowBlackFlash => _phase == ChasePhase.BlackFlash;
        public bool ShowChaseBanner => _phase == ChasePhase.Chasing && GameplayRunning;
        public bool ShowElevatorWarning => _warningRemaining > 0f && GameplayRunning;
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
            if (chaser == null || agent == null || player == null || playerCamera == null || introductionCamera == null ||
                classroomZone == null || mission == null || stress == null || source == null || scream == null ||
                requiredLights == null || requiredLights.Length == 0)
            {
                Debug.LogError("[Smilly Chase] Missing required scene references.", this);
                enabled = false;
                return;
            }
            _navigation = navigationData != null ? navigationData : SmillyChaseNavigation.Build(chaser);
            _chaserAnimator = chaser.GetComponentInChildren<Animator>(true);
            _ownsNavigation = navigationData == null;
            EnsureNavigationRegistered();
            if (_navigation == null || !NavMesh.SamplePosition(_spawnPosition, out _, 3f, NavMesh.AllAreas))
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
            if (_phase != ChasePhase.Idle || !GameplayRunning || Run?.smillyChaseCompleted == true ||
                stress == null || stress.CurrentLevel == StressLevel.Fainted || HasAngryMarce()) return false;
            if (!cloudTriggered && (mission == null || !mission.IsAccepted || stress.NormalizedStress <= 0.8f ||
                !OnlyLightsRemain(mission.ObjectiveStates))) return false;
            if (!NavMesh.SamplePosition(_spawnPosition, out var spawn, 3f, NavMesh.AllAreas)) return false;
            if (cloudTriggered && abnormalDirector != null && !abnormalDirector.TryReserveExternalEncounter(this)) return false;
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
            source.PlayOneShot(scream);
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
            if (_phase != ChasePhase.Introduction) return;
            // Track the rendered pose after Animator updates, throughout the scream.
            playerCamera.enabled = false;
            introductionCamera.enabled = true;
            AimIntroductionCamera();
            introductionCamera.fieldOfView = Mathf.MoveTowards(introductionCamera.fieldOfView, _introductionFov, 45f * Time.deltaTime);
        }

        private void Update()
        {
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
                if (IsActive && shift != null && shift.CurrentPhase == ShiftPhase.ENDED) Finish(ChasePhase.Escaped);
                return;
            }
            _warningRemaining = Mathf.Max(0, _warningRemaining - Time.deltaTime);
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

            agent.isStopped = false;
            Vector3 direction = agent.steeringTarget - chaser.transform.position;
            direction.y = 0f;
            float unscaledStep = Time.unscaledDeltaTime * _slowPauseMotionScale;
            if (direction.sqrMagnitude > 0.0001f && unscaledStep > 0f)
            {
                direction.Normalize();
                agent.Move(direction * (chaseSpeed * unscaledStep));
                Quaternion targetRotation = Quaternion.LookRotation(direction, Vector3.up);
                chaser.transform.rotation = Quaternion.RotateTowards(chaser.transform.rotation, targetRotation,
                    agent.angularSpeed * unscaledStep);
            }

            Vector3 difference = player.transform.position - chaser.transform.position;
            difference.y = 0f;
            if (difference.sqrMagnitude <= catchDistance * catchDistance &&
                Mathf.Abs(player.transform.position.y - chaser.transform.position.y) < 2f && HasClearCatchLine())
            {
                Finish(ChasePhase.Caught);
                stress.SetStress(stress.MaximumStress, this);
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
                if (Run != null) Run.smillyChaseCompleted = true;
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
            if (_phase == ChasePhase.Introduction || _phase == ChasePhase.BlackFlash) RestoreControls();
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
            Finish(ChasePhase.Idle);
            _cloudSuppressed = false;
            _warningRemaining = 0;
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
            if (Application.isPlaying) EnsureNavigationRegistered();
        }

        private void RemoveNavigation()
        {
            if (_navigationInstance.valid) _navigationInstance.Remove();
            _navigationInstance = default;
        }

        private void OnDisable() { ResetEncounter(); RemoveNavigation(); }
        private void OnDestroy()
        {
            RemoveNavigation();
            if (_navigation != null && _ownsNavigation) Destroy(_navigation);
        }
    }
}
