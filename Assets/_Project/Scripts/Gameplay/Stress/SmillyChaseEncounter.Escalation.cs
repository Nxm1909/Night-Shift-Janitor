using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Night-hunt escalation and hiding behaviour:
    /// - 01:00 the Snatcher joins from a far corner (The Thing speeds up a little),
    /// - 02:30 both go berserk (x2.5 speed, sharper hearing, The Thing opens classroom doors to check),
    /// - hiding just in time makes The Thing wait in front of the door before it leaves,
    /// - the heartbeat follows the nearest monster and fades back slowly,
    /// - the player can walk around inside the classroom and hide by any of its doors.
    /// </summary>
    public sealed partial class SmillyChaseEncounter
    {
        [Header("The Thing Escalation")]
        [Tooltip("Optional. The Snatcher that joins the hunt. Without it the hunt still goes berserk at the rage hour.")]
        [SerializeField] private WeepingAngelEncounter snatcherEncounter;
        [Tooltip("Game hour the Snatcher appears. Hours after midnight continue past 24 (25 = 01:00).")]
        [SerializeField, Range(0f, 30f)] private float snatcherSpawnHour = 25f;
        [Tooltip("Game hour both monsters go berserk (26.5 = 02:30).")]
        [SerializeField, Range(0f, 30f)] private float rageHour = 26.5f;
        [SerializeField, Min(1f)] private float snatcherSpeedBoost = 1.15f;
        [Tooltip("Berserk speed of The Thing, on top of the Snatcher-stage boost. Acceleration and turning scale with it.")]
        [SerializeField, Min(1f)] private float thingRageSpeedMultiplier = 2.5f;
        [Tooltip("Berserk speed of the Snatcher (multiplies its hunt speed and acceleration).")]
        [SerializeField, Min(1f)] private float snatcherRageSpeedMultiplier = 2.5f;
        [Tooltip("While berserk, The Thing hears ordinary footsteps within this radius.")]
        [SerializeField, Min(1f)] private float rageHearingRadius = 16f;
        [Tooltip("Seconds between the classroom doors The Thing opens while berserk.")]
        [SerializeField] private Vector2 rageDoorCheckInterval = new(9f, 16f);
        [SerializeField, Range(0f, 1f)] private float rageRoarVolume = 1f;

        [Header("Warning Note")]
        [Tooltip("Optional. An empty object placed on the desk where the note must lie (its position is dropped onto " +
                 "the surface below it, its Y rotation turns the note). Empty = the first desk in the middle of the " +
                 "classroom the player hides in during the reveal.")]
        [SerializeField] private Transform warningNoteAnchor;

        [Header("The Thing At The Door")]
        [Tooltip("Hiding while it is chasing (or just saw you) within this distance makes it stop at the door first.")]
        [SerializeField, Min(0f)] private float lingerTriggerDistance = 14f;
        [SerializeField] private Vector2 lingerSeconds = new(3.5f, 6.5f);
        [Tooltip("It watched the player go in and is closer than this to the door when it shuts: too late, it opens " +
                 "the door and takes them. Grows with its speed (berserk reaches farther).")]
        [SerializeField, Min(0f)] private float lateHideDistance = 5f;

        private enum HuntEscalation { Calm, Snatcher, Rage }
        private enum HideOutcome { Safe, Linger, Caught }

        // How far back from the doorway the player stands while hiding (shortened by desks right behind the door).
        private const float StanceDepth = 2.1f;
        /// <summary>The hiding view sits this much farther back than the head, so the whole doorway fits in view.</summary>
        private const float HidingViewPullBack = 0.35f;
        private const float PeekDoorOpening = 0.58f;
        private const float DoorVisitDistance = 1.45f;

        private HuntEscalation _escalation;
        private float _nextSnatcherAttempt;
        private bool _snatcherWarningLogged;
        private bool _frozenForSnatcherKill;
        private AudioSource _rageAudio;
        private float _heartbeatProximity;
        private float _nextRageDoorCheck;
        private ClassroomHidingDoor _visitDoor;
        private bool _visitOpens;
        private bool _visitDoorOpen;
        private float _visitStarted;
        private Coroutine _visitRoutine;
        private bool _roamingClassroom;
        private Bounds _roamRoom;
        private Vector3 _lastRoomPosition;
        private float _peekBlend;
        private float _peekKeySide;
        private float _stanceYaw;
        private float _stancePitch;
        private HuntWarningNote _warningNote;
        private bool _transitSighted;
        private bool _visitCertain;
        private ClassroomHidingDoor _roomHuntDoor;
        private readonly List<NavMeshLinkInstance> _doorLinks = new();
        private const int ClassroomAreaMask = 1 << SmillyChaseNavigation.ClassroomArea;
        private float _baseHuntAcceleration;

        private bool IsRaging => _escalation == HuntEscalation.Rage;
        /// <summary>0 = The Thing alone, 1 = the Snatcher has joined, 2 = both berserk. Read by the music.</summary>
        public int EscalationStage => (int)_escalation;
        private float HuntSpeedScale => _escalation switch
        {
            HuntEscalation.Snatcher => snatcherSpeedBoost,
            HuntEscalation.Rage => snatcherSpeedBoost * thingRageSpeedMultiplier,
            _ => 1f
        };
        /// <summary>Faster stages also corner faster, or the speed is lost at every turn.</summary>
        private float HuntTurnScale => Mathf.Sqrt(HuntSpeedScale);
        private float ChaseSpeedNow => chaseSpeed * HuntSpeedScale;
        private float PatrolSpeedNow => patrolSpeed * HuntSpeedScale;
        private bool IsSnatcherHunting => snatcherEncounter != null && snatcherEncounter.IsHuntActive;
        private bool IsSnatcherKilling => IsSnatcherHunting && snatcherEncounter.IsKilling;

        // ── Escalation ─────────────────────────────────────────────────────────

        /// <summary>Returns true when the rest of this frame's hunt logic must not run.</summary>
        private bool UpdateEscalation()
        {
            // The Snatcher cannot bite during a door animation either.
            if (IsSnatcherHunting) snatcherEncounter.SetCatchHeld(_doorTransit != null);
            if (IsSnatcherKilling)
            {
                FreezeForSnatcherKill();
                return true;
            }
            _frozenForSnatcherKill = false;
            if (ShouldPlayNightReveal || _phase == ChasePhase.Revealing || _phase == ChasePhase.Capturing)
                return false;

            float hour = shift.CurrentGameHour;
            // Settings > Controls can turn the Snatcher off, also mid-shift from the pause menu.
            bool snatcherAllowed = GameplayOptions.SnatcherEnabled;
            if (!snatcherAllowed && IsSnatcherHunting)
            {
                snatcherEncounter.StopHunt();
                SetThreatHud(MissionHUD.ThreatStage.TheThing);
            }
            if (snatcherAllowed && _escalation == HuntEscalation.Calm && hour >= snatcherSpawnHour && Time.time >= _nextSnatcherAttempt)
                TrySpawnSnatcher();
            if (_escalation != HuntEscalation.Rage && hour >= rageHour) BeginRage();
            return false;
        }

        private void FreezeForSnatcherKill()
        {
            if (_frozenForSnatcherKill) return;
            _frozenForSnatcherKill = true;
            CancelDoorTransit();
            ReleaseHidingSpot();
            CancelDoorVisit(closeDoor: true);
            if (agent != null && agent.enabled && agent.isOnNavMesh) agent.isStopped = true;
            if (_chaserAnimator != null) _chaserAnimator.speed = 0.25f;
        }

        private bool TrySpawnSnatcher()
        {
            _nextSnatcherAttempt = Time.time + 2f;
            if (snatcherEncounter == null)
            {
                if (!_snatcherWarningLogged)
                    Debug.LogWarning("[The Thing] No Snatcher assigned; the hunt continues without it.", this);
                _snatcherWarningLogged = true;
                return false;
            }
            if (snatcherEncounter.IsActive) return false;
            if (!TryFindSnatcherSpawn(out Vector3 spawn)) return false;

            snatcherEncounter.SetFallbackAudio(scream, captureSfx);
            if (!snatcherEncounter.TrySpawnForHunt(spawn, chaser.transform, out string reason))
            {
                if (!_snatcherWarningLogged) Debug.LogWarning("[The Thing] Snatcher could not join: " + reason, this);
                _snatcherWarningLogged = true;
                return false;
            }

            _escalation = HuntEscalation.Snatcher;
            SetThreatHud(MissionHUD.ThreatStage.Snatcher);
            PlayerDialogueUI.ShowThought(GameLocalization.Pair(
                "Tiếng hét gì vậy...? Còn thứ gì khác ở đây!", "What was that scream...? Something else is here!"));
            return true;
        }

        /// <summary>A far corner of the floor, preferably on the opposite side of the player from The Thing.</summary>
        private bool TryFindSnatcherSpawn(out Vector3 spawn)
        {
            spawn = default;
            var filter = new NavMeshQueryFilter { agentTypeID = snatcherEncounter.AgentTypeId, areaMask = NavMesh.AllAreas };
            Vector3 target = PlayerTarget;
            float floor = player.transform.position.y;
            if (!NavMesh.SamplePosition(player.transform.position, out var playerFloor, 3f, filter)) return false;

            var candidates = new List<Vector3>();
            const float inset = 3f;
            float[] xs = { huntArea.min.x + inset, huntArea.max.x - inset };
            float[] zs = { huntArea.min.z + inset, huntArea.max.z - inset };
            foreach (float x in xs)
                foreach (float z in zs)
                    candidates.Add(new Vector3(x, floor, z));
            for (int i = 0; i < 24; i++)
                candidates.Add(new Vector3(Random.Range(huntArea.min.x, huntArea.max.x), floor,
                    Random.Range(huntArea.min.z, huntArea.max.z)));

            var path = new NavMeshPath();
            Vector3 towardThing = Vector3.ProjectOnPlane(chaser.transform.position - target, Vector3.up);
            Vector3 camForward = Vector3.ProjectOnPlane(
                playerCamera != null ? playerCamera.transform.forward : player.transform.forward, Vector3.up);
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                bool corner = i < 4;
                if (!NavMesh.SamplePosition(candidates[i], out var hit, corner ? 14f : 4f, filter)) continue;
                Vector3 point = hit.position;
                if (!huntArea.Contains(point) || IsSheltered(point) ||
                    Vector3.ProjectOnPlane(point - target, Vector3.up).sqrMagnitude < 15f * 15f ||
                    Vector3.ProjectOnPlane(point - chaser.transform.position, Vector3.up).sqrMagnitude < 12f * 12f ||
                    snatcherEncounter.IsPointInPlayerView(point) ||
                    !NavMesh.CalculatePath(point, playerFloor.position, filter, path) ||
                    path.status != NavMeshPathStatus.PathComplete)
                    continue;

                Vector3 towardSpawn = Vector3.ProjectOnPlane(point - target, Vector3.up);
                float behindBonus = camForward.sqrMagnitude > 0.01f && towardSpawn.sqrMagnitude > 0.01f
                    ? Vector3.Angle(camForward, towardSpawn) * 0.75f : 0f;
                float score = (towardThing.sqrMagnitude > 0.01f ? Vector3.Angle(towardSpawn, towardThing) : 90f) +
                    behindBonus + (corner ? 60f : 0f) + Random.Range(0f, 45f);
                if (score <= bestScore) continue;
                bestScore = score;
                spawn = point;
            }
            return bestScore > float.NegativeInfinity;
        }

        private void BeginRage()
        {
            if (_escalation == HuntEscalation.Calm) TrySpawnSnatcher();
            _escalation = HuntEscalation.Rage;
            if (IsSnatcherHunting) snatcherEncounter.SetSpeedMultiplier(snatcherRageSpeedMultiplier);
            SetThreatHud(MissionHUD.ThreatStage.Snatcher);
            _nextRageDoorCheck = Time.time + Random.Range(2.5f, 5f);
            if (scream != null)
            {
                if (_rageAudio == null)
                {
                    _rageAudio = gameObject.AddComponent<AudioSource>();
                    _rageAudio.playOnAwake = false;
                    _rageAudio.spatialBlend = 0f;
                    _rageAudio.pitch = 0.72f;
                }
                _rageAudio.PlayOneShot(scream, rageRoarVolume);
            }
            PlayerDialogueUI.ShowThought(GameLocalization.Pair(
                "Chúng nó... đang phát điên rồi!", "They're... going berserk!"));
        }

        private void ResetEscalation()
        {
            _escalation = HuntEscalation.Calm;
            _nextSnatcherAttempt = 0f;
            _frozenForSnatcherKill = false;
            _heartbeatProximity = 0f;
            _roamingClassroom = false;
            CancelDoorVisit(closeDoor: true);
            EndRoomHunt();
            StopSnatcherHunt();
        }

        private void StopSnatcherHunt()
        {
            if (snatcherEncounter != null) snatcherEncounter.StopHunt();
        }

        private void SetThreatHud(MissionHUD.ThreatStage stage)
        {
            if (_missionHud == null) return;
            if (stage == MissionHUD.ThreatStage.None || stage == MissionHUD.ThreatStage.Escaped ||
                stage > _missionHud.CurrentThreatStage || _missionHud.CurrentThreatStage == MissionHUD.ThreatStage.Escaped)
                _missionHud.SetThreatStage(stage);
        }

        /// <summary>
        /// The note goes into the classroom the player runs into when The Thing first appears
        /// so it is found while hiding. Use a desk elsewhere on the floor as a fallback.
        /// </summary>
        private void SpawnWarningNote(ClassroomHidingDoor revealDoor = null)
        {
            if (_warningNote != null || huntMap == null) return;
            if (warningNoteAnchor != null)
            {
                _warningNote = HuntWarningNote.SpawnAt(this, player, warningNoteAnchor.position, warningNoteAnchor.eulerAngles.y);
                if (_warningNote != null) return;
                Debug.LogWarning("[The Thing] No surface under the warning note anchor; placing the note automatically.", this);
            }
            Bounds? revealRoom = null;
            if (revealDoor != null)
            {
                Vector3 inside = revealDoor.Center + revealDoor.Inward * 1.5f;
                foreach (Bounds room in _classroomShelters)
                {
                    inside.y = room.center.y;
                    if (room.Contains(inside)) { revealRoom = room; break; }
                }
            }
            Vector3 focus = revealDoor != null ? revealDoor.Center : classroomZone != null
                ? classroomZone.bounds.center : _huntCabinCenter;
            // The first desk in the middle, seen from the doorway the player runs through.
            if (revealDoor != null && revealRoom is Bounds noteRoom)
                _warningNote = HuntWarningNote.SpawnOnFirstDesk(this, player, noteRoom, revealDoor.Center, revealDoor.Inward);
            if (_warningNote == null)
                _warningNote = HuntWarningNote.SpawnOnDesk(this, player, huntMap, _classroomShelters, revealRoom, focus);
            if (_warningNote == null)
                Debug.LogWarning("[The Thing] No classroom desk found for the warning note.", this);
        }

        /// <summary>It reaches its (higher) berserk speed as quickly as it used to reach the normal one.</summary>
        private void ApplyHuntAcceleration()
        {
            if (_baseHuntAcceleration <= 0f) _baseHuntAcceleration = agent.acceleration;
            agent.acceleration = _baseHuntAcceleration * HuntSpeedScale;
        }

        /// <summary>
        /// Decided the moment the player has shut the classroom door behind them, never during the animation:
        /// - it watched them go in and is about to reach the door: too late, it opens the door and takes them,
        /// - it was after them (or saw them) but is still some way off: it waits at the door (berserk: looks in),
        /// - otherwise they made it.
        /// </summary>
        private HideOutcome JudgeHide(ClassroomHidingDoor door)
        {
            bool sighted = _transitSighted;
            _transitSighted = false;
            if (!UsesNightHunter || chaser == null || !chaser.activeInHierarchy || agent == null || !agent.enabled ||
                ShouldPlayNightReveal || _phase == ChasePhase.Revealing || _phase == ChasePhase.Capturing)
                return HideOutcome.Safe;

            bool aware = sighted || _phase == ChasePhase.Chasing || _phase == ChasePhase.Alerted ||
                Time.time - _lastSighting < 4f;
            if (!aware) return HideOutcome.Safe;
            Vector3 outside = door.Center - door.Inward * DoorVisitDistance;
            float distance = Vector3.ProjectOnPlane(outside - chaser.transform.position, Vector3.up).magnitude;
            if (sighted && distance <= lateHideDistance * HuntTurnScale) return HideOutcome.Caught;
            return distance <= lingerTriggerDistance ? HideOutcome.Linger : HideOutcome.Safe;
        }

        // ── Heartbeat ──────────────────────────────────────────────────────────

        private void UpdateHeartbeatProximity()
        {
            float target = TargetHeartbeatProximity();
            float rate = target > _heartbeatProximity ? 1.8f : 0.3f;
            _heartbeatProximity = Mathf.MoveTowards(_heartbeatProximity, target, rate * Time.deltaTime);
        }

        /// <summary>0 = calm, 1 = a monster is right there. Hidden players hear it only once it is fairly close.</summary>
        private float TargetHeartbeatProximity()
        {
            if (!HasNightHunterInArea) return 0f;
            Vector3 target = PlayerTarget;
            float distance = Mathf.Sqrt(HunterDistanceSquared(target));
            if (IsSnatcherHunting && snatcherEncounter.Body != null)
                distance = Mathf.Min(distance,
                    Vector3.ProjectOnPlane(snatcherEncounter.Body.position - target, Vector3.up).magnitude);

            bool sheltered = IsHidingInClassroom || IsClassroomShelter(target);
            float closeness = 1f - Mathf.InverseLerp(FastestHeartbeatDistance, sheltered ? 16f : 24f, distance);
            closeness = closeness * closeness * (3f - 2f * closeness);
            if (_phase == ChasePhase.Chasing || _phase == ChasePhase.Alerted) closeness = Mathf.Max(closeness, 0.4f);
            if (sheltered && (_phase == ChasePhase.Lingering || _phase == ChasePhase.CheckingDoor))
                closeness = Mathf.Max(closeness, 0.85f);
            if (IsRaging) closeness = Mathf.Max(closeness, 0.55f);
            return Mathf.Clamp01(closeness);
        }

        // ── The Thing at a classroom door ──────────────────────────────────────

        /// <summary>
        /// Walks to the corridor side of <paramref name="door"/>. It then waits there (open = false) or
        /// opens the door and looks into the room (open = true, berserk).
        /// </summary>
        private bool BeginDoorVisit(ClassroomHidingDoor door, bool open, bool certain = false)
        {
            if (door == null || agent == null || !agent.enabled || !agent.isOnNavMesh) return false;
            Vector3 outside = door.Center - door.Inward * DoorVisitDistance;
            outside.y = agent.nextPosition.y;
            if (!NavMesh.SamplePosition(outside, out var spot, 1.6f, HuntFilter) || door.IsInside(spot.position) ||
                !SetHuntDestination(spot.position))
                return false;

            CancelDoorVisit(closeDoor: true);
            StopPursuit();
            _phase = open ? ChasePhase.CheckingDoor : ChasePhase.Lingering;
            _visitDoor = door;
            _visitOpens = open;
            _visitCertain = certain;
            _visitStarted = Time.time;
            agent.isStopped = false;
            return true;
        }

        private void UpdateDoorVisit(Vector3 target, bool protectedPlayer)
        {
            if (_visitRoutine != null) return;
            if (_visitDoor == null)
            {
                BeginPatrol();
                return;
            }
            if (!protectedPlayer && Time.time >= _ignoreSightUntil && CanSeePlayer(target))
            {
                CancelDoorVisit(closeDoor: true);
                BeginSightAlert(target);
                return;
            }

            // It knows the player just went in: it comes at full speed.
            UpdateNightHunterMotion(_visitCertain, _visitCertain ? ChaseSpeedNow : PatrolSpeedNow * (_visitOpens ? 1.35f : 1.1f));
            bool arrived = !agent.pathPending && (!agent.hasPath || agent.remainingDistance <= agent.stoppingDistance + 0.25f);
            if (!arrived && Time.time - _visitStarted < 12f) return;

            agent.ResetPath();
            agent.isStopped = true;
            _visitRoutine = StartCoroutine(DoorVisitRoutine(_visitDoor, _visitOpens || IsRaging));
        }

        private IEnumerator DoorVisitRoutine(ClassroomHidingDoor door, bool open)
        {
            Vector3 facing = Vector3.ProjectOnPlane(door.Center - chaser.transform.position, Vector3.up);
            if (facing.sqrMagnitude < 0.01f) facing = door.Inward;
            Quaternion faceDoor = Quaternion.LookRotation(facing);
            for (float time = 0f; time < 0.6f; time += Time.deltaTime)
            {
                chaser.transform.rotation = Quaternion.RotateTowards(chaser.transform.rotation, faceDoor, 280f * Time.deltaTime);
                if (VisitInterrupted()) yield break;
                yield return null;
            }
            if (_chaserAnimator != null) _chaserAnimator.speed = 0.22f;

            if (open)
            {
                _visitDoorOpen = true;
                if (_visitCertain || _hidingDoor == door || _transitDoor == door) PlayDoorBreakSfx(door);
                yield return door.Swing(true, 0.5f);
                for (float time = 0f; time < 1.2f; time += Time.deltaTime)
                {
                    if (PlayerExposedThroughDoor(door))
                    {
                        _visitRoutine = null;
                        _visitDoor = null;
                        _visitDoorOpen = false;
                        _visitCertain = false;
                        // Still right behind this door: taken on the spot. Farther in the room: it comes in after them.
                        if (_hidingDoor == door || _transitDoor == door || !BeginRoomHunt(door))
                            BeginCapture(door, approachDoor: false, doorAlreadyOpened: true);
                        yield break;
                    }
                    if (VisitInterrupted()) yield break;
                    yield return null;
                }
                yield return door.Swing(false, 0.45f);
                _visitDoorOpen = false;
            }
            else
            {
                // It stands in front of the door, listening. Peeking now is fatal (see CanBeCaughtWhilePeeking).
                float wait = Random.Range(Mathf.Min(lingerSeconds.x, lingerSeconds.y), Mathf.Max(lingerSeconds.x, lingerSeconds.y));
                for (float time = 0f; time < wait; time += Time.deltaTime)
                {
                    if (VisitInterrupted()) yield break;
                    yield return null;
                }
            }

            _visitRoutine = null;
            _visitDoor = null;
            if (_chaserAnimator != null) _chaserAnimator.speed = 1f;
            _nextRageDoorCheck = Time.time + Random.Range(Mathf.Min(rageDoorCheckInterval.x, rageDoorCheckInterval.y),
                Mathf.Max(rageDoorCheckInterval.x, rageDoorCheckInterval.y));
            LeaveShelter(PlayerTarget, door);
        }

        private bool VisitInterrupted()
        {
            if (_phase != ChasePhase.Lingering && _phase != ChasePhase.CheckingDoor)
            {
                _visitRoutine = null;
                return true;
            }
            Vector3 target = PlayerTarget;
            bool protectedPlayer = IsSheltered(target) || !huntArea.Contains(target);
            if (protectedPlayer || !CanSeePlayer(target)) return false;
            _visitRoutine = null;
            CancelDoorVisit(closeDoor: true);
            BeginSightAlert(target);
            return true;
        }

        private bool PlayerExposedThroughDoor(ClassroomHidingDoor door)
        {
            Vector3 target = PlayerTarget;
            if (!IsClassroomShelter(target) || !door.BelongsToRoomAt(target)) return false;
            if (_hidingDoor == door || _transitDoor == door || _visitCertain) return true;

            Vector3 eye = door.Center + door.Inward * 0.3f;
            Vector3 offset = target - eye;
            if (Vector3.ProjectOnPlane(offset, Vector3.up).sqrMagnitude <= 3.2f * 3.2f) return true;
            foreach (RaycastHit hit in Physics.RaycastAll(eye, offset.normalized, offset.magnitude,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(player.transform) || hit.transform.IsChildOf(chaser.transform) ||
                    hit.transform.IsChildOf(transform)) continue;
                return false;
            }
            return true;
        }

        private void CancelDoorVisit(bool closeDoor)
        {
            if (_visitRoutine != null) StopCoroutine(_visitRoutine);
            _visitRoutine = null;
            if (closeDoor && _visitDoorOpen && _visitDoor != null) _visitDoor.CloseImmediately();
            _visitDoorOpen = false;
            _visitDoor = null;
            _visitCertain = false;
        }

        private bool TryBeginRageDoorCheck()
        {
            _nextRageDoorCheck = Time.time + Random.Range(Mathf.Min(rageDoorCheckInterval.x, rageDoorCheckInterval.y),
                Mathf.Max(rageDoorCheckInterval.x, rageDoorCheckInterval.y));
            if (_classroomDoors.Length == 0) return false;

            Vector3 target = PlayerTarget;
            ClassroomHidingDoor choice = null;
            // It does not know where the player is, but it gets it right too often to feel safe.
            if (IsClassroomShelter(target) && Random.value < 0.4f)
            {
                float best = float.PositiveInfinity;
                foreach (var door in _classroomDoors)
                {
                    if (!door.BelongsToRoomAt(target)) continue;
                    float distance = HunterDistanceSquared(door.Center);
                    if (distance >= best) continue;
                    best = distance;
                    choice = door;
                }
            }
            for (int attempt = 0; choice == null && attempt < 10; attempt++)
            {
                var door = _classroomDoors[Random.Range(0, _classroomDoors.Length)];
                if (HunterDistanceSquared(door.Center) <= 35f * 35f) choice = door;
            }
            return choice != null && BeginDoorVisit(choice, true);
        }

        // ── The Thing inside a classroom ───────────────────────────────────────

        /// <summary>
        /// Links the doorway it has just opened (corridor side to room side), so it can walk in. Only this one door:
        /// with every doorway linked it could cut through other classrooms, past their closed doors.
        /// </summary>
        private bool AddDoorLink(ClassroomHidingDoor door)
        {
            RemoveClassroomDoorLinks();
            var corridor = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask & ~ClassroomAreaMask };
            var room = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = ClassroomAreaMask };
            // Clear of whatever stands right behind the door.
            float depth = Mathf.Clamp(door.InsideClearance - 0.2f, 0.9f, 1.4f);
            if (!NavMesh.SamplePosition(door.Center - door.Inward * DoorVisitDistance, out var outside, 2.5f, corridor) ||
                door.IsInside(outside.position) ||
                !NavMesh.SamplePosition(door.Center + door.Inward * depth, out var inside, 2.5f, room) ||
                !door.IsInside(inside.position))
                return false;
            var link = NavMesh.AddLink(new NavMeshLinkData
            {
                startPosition = outside.position,
                endPosition = inside.position,
                width = door.LeafWidth,
                costModifier = -1f,
                bidirectional = true,
                area = SmillyChaseNavigation.ClassroomArea,
                agentTypeID = agent.agentTypeID
            });
            if (!NavMesh.IsLinkValid(link)) return false;
            _doorLinks.Add(link);
            return true;
        }

        private void RemoveClassroomDoorLinks()
        {
            foreach (var link in _doorLinks)
                if (NavMesh.IsLinkValid(link)) NavMesh.RemoveLink(link);
            _doorLinks.Clear();
        }

        private bool IsInHuntedRoom(Vector3 point) => _roomHuntDoor != null && IsClassroomShelter(point) &&
            _roomHuntDoor.BelongsToRoomAt(point);

        /// <summary>The door is open and the player is not right behind it: it walks in and hunts them between the desks.</summary>
        private bool BeginRoomHunt(ClassroomHidingDoor door)
        {
            if (agent == null || !agent.enabled || !agent.isOnNavMesh || !AddDoorLink(door)) return false;
            int corridorMask = agent.areaMask;
            agent.areaMask = corridorMask | ClassroomAreaMask;
            Vector3 target = PlayerTarget;
            if (!NavMesh.SamplePosition(target, out var hit, 2.5f, HuntFilter) || !SetHuntDestination(hit.position))
            {
                agent.areaMask = corridorMask;
                RemoveClassroomDoorLinks();
                return false;
            }
            _roomHuntDoor = door;
            _ignoreSightUntil = 0f;
            _lastSighting = Time.time;
            if (_chaserAnimator != null) _chaserAnimator.speed = 1f;
            // Not "Alerted": BeginPursuit then roars as it comes in.
            _phase = ChasePhase.Patrolling;
            BeginPursuit();
            agent.isStopped = false;
            PlayerDialogueUI.ShowThought(GameLocalization.Pair("Nó vào rồi! CHẠY ĐI!", "It's coming in! RUN!"));
            return true;
        }

        /// <summary>Keeps the room open to it while it chases there, and shuts it out again once it is back in the corridor.</summary>
        private void UpdateRoomHunt(Vector3 target)
        {
            if (_roomHuntDoor == null) return;
            bool stillHunting = (_phase == ChasePhase.Chasing || _phase == ChasePhase.Alerted) && IsInHuntedRoom(target);
            if (stillHunting || IsClassroomShelter(agent.nextPosition) || agent.isOnOffMeshLink) return;
            EndRoomHunt();
        }

        private void EndRoomHunt()
        {
            if (_roomHuntDoor == null) return;
            ClassroomHidingDoor door = _roomHuntDoor;
            _roomHuntDoor = null;
            RemoveClassroomDoorLinks();
            if (agent != null)
            {
                agent.areaMask &= ~ClassroomAreaMask;
                // Re-plan the current route (a door it is heading to, a patrol point) without the classrooms.
                if (agent.enabled && agent.isOnNavMesh && agent.hasPath && !SetHuntDestination(agent.destination))
                    agent.ResetPath();
            }
            if (door == null) return;
            if (isActiveAndEnabled) StartCoroutine(door.Swing(false, 0.45f));
            else door.CloseImmediately();
        }

        // ── Hiding inside a classroom ──────────────────────────────────────────

        private Vector3 StancePoint(ClassroomHidingDoor door)
        {
            // Stay short of any desk measured behind this door.
            float depth = Mathf.Clamp(door.InsideClearance - 0.1f, 1f, StanceDepth);
            Vector3 point = door.TransitCenter + door.Inward * depth;
            point.y = player.transform.position.y;
            return point;
        }

        /// <summary>
        /// Sweeps a player-sized capsule straight in from every doorway, above the floor, and records how far it
        /// gets before a desk or chair. Doors with furniture right behind them are jammed for hiding.
        /// </summary>
        private void MeasureDoorClearances()
        {
            float radius = _playerBody != null ? _playerBody.radius : 0.35f;
            foreach (var door in _classroomDoors)
            {
                Vector3 start = door.TransitCenter + door.Inward * 0.1f;
                float floor = Physics.Raycast(start + door.Inward * 0.5f + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground,
                    6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    ? ground.point.y : door.Center.y - 1.2f;
                Vector3 bottom = new Vector3(start.x, floor + radius + 0.3f, start.z);
                Vector3 top = new Vector3(start.x, Mathf.Max(bottom.y, floor + 1.6f), start.z);
                float reach = StanceDepth + 0.6f;
                float free = reach;
                foreach (RaycastHit hit in Physics.CapsuleCastAll(bottom, top, radius, door.Inward, reach,
                             Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    // Distance 0: already touching at the start (door posts, the wall), not furniture inside.
                    if (hit.distance <= 0f || hit.transform.IsChildOf(transform) ||
                        hit.transform.IsChildOf(player.transform) || hit.transform.IsChildOf(chaser.transform)) continue;
                    free = Mathf.Min(free, hit.distance);
                }
                door.InsideClearance = free;
            }
        }

        private float _nextJamFeedback;
        private ClassroomHidingDoor _randomJammedDoor;
        private float _randomJamUntil;
        private int _successfulHidesSinceJam;

        private int SuccessfulHidesSinceJam
        {
            get => Run?.theThingSuccessfulHidesSinceJam ?? _successfulHidesSinceJam;
            set
            {
                _successfulHidesSinceJam = value;
                if (Run is RunSaveData run) run.theThingSuccessfulHidesSinceJam = value;
            }
        }

        private static bool ShouldJamHuntEntrance(int successfulHides, float roll) => successfulHides >= 3 || roll < 0.1f;

        private bool TryJamHuntEntrance(ClassroomHidingDoor door)
        {
            if (door.IsOpen || door.IsOpening) return false;
            if (_randomJammedDoor != door || Time.time >= _randomJamUntil)
            {
                if (!ShouldJamHuntEntrance(SuccessfulHidesSinceJam, Random.value)) return false;
                _randomJammedDoor = door;
                _randomJamUntil = Time.time + 5f;
            }
            SuccessfulHidesSinceJam = 0;
            ShowDoorJammed(door, unexpected: true);
            return true;
        }

        private void ShowDoorJammed(ClassroomHidingDoor door, bool unexpected = false)
        {
            if (Time.time < _nextJamFeedback) return;
            _nextJamFeedback = Time.time + 1.2f;
            if (lockedDoorSfx != null) AudioSource.PlayClipAtPoint(lockedDoorSfx, door.Center, lockedDoorVolume);
            StartCoroutine(door.Rattle());
            PlayerDialogueUI.ShowThought(unexpected
                ? GameLocalization.Pair("Hình như cửa bị kẹt rồi.", "The door seems to be stuck.")
                : GameLocalization.Pair("Kẹt rồi... có thứ gì chặn ở bên trong!", "It's stuck... something is blocking it inside!"));
        }

        /// <summary>
        /// To look one way down the corridor, the leaf on the other side swings open: its free edge, where the
        /// gap appears, must point toward the side being looked at, or the opened leaf would block the view.
        /// </summary>
        private ClassroomHidingDoor PeekLeafFor(float side, Vector3 right)
        {
            ClassroomHidingDoor first = _hidingDoor.GetPeekLeaf(false);
            ClassroomHidingDoor second = _hidingDoor.GetPeekLeaf(true);
            if (Vector3.Dot(first.TowardFreeEdge, right) * side > 0f) return first;
            if (Vector3.Dot(second.TowardFreeEdge, right) * side > 0f) return second;
            return first;
        }

        private IEnumerator EnterDoorStance(ClassroomHidingDoor door)
        {
            yield return WalkTo(StancePoint(door));
            yield return TurnPlayerToward(-door.Inward, 0.3f);
            _doorTransit = null;
            _transitDoor = null;
            HoldHidingSpot(door);
        }

        private void StepBackFromDoor()
        {
            ReleaseHidingSpot();
            player.GetComponent<PlayerLook>()?.RestoreCameraPitch(0f);
            BeginClassroomRoam();
        }

        private void BeginClassroomRoam()
        {
            Vector3 target = PlayerTarget;
            foreach (Bounds room in _classroomShelters)
            {
                if (!room.Contains(target)) continue;
                _roamRoom = room;
                _roamingClassroom = true;
                _lastRoomPosition = player.transform.position;
                return;
            }
            _roamingClassroom = false;
        }

        private Bounds ClassroomRoamBounds
        {
            get
            {
                Bounds room = _roamRoom;
                room.Expand(new Vector3(0.6f, 0f, 0.6f));
                return room;
            }
        }

        /// <summary>Closed classroom doors may have no collider: never let the player walk out through one.</summary>
        private void KeepPlayerInsideClassroom()
        {
            if (!_roamingClassroom || _hidingDoor != null || _doorTransit != null || _playerBody == null) return;
            if (ClassroomRoamBounds.Contains(PlayerTarget))
            {
                _lastRoomPosition = player.transform.position;
                return;
            }
            // The door The Thing came in through stands open: running out through it is allowed.
            if (_roomHuntDoor != null &&
                Vector3.ProjectOnPlane(PlayerTarget - _roomHuntDoor.Center, Vector3.up).sqrMagnitude <= 2.6f * 2.6f)
            {
                _roamingClassroom = false;
                return;
            }
            bool wasEnabled = _playerBody.enabled;
            _playerBody.enabled = false;
            player.transform.position = _lastRoomPosition;
            _playerBody.enabled = wasEnabled;
            player.GetComponent<PlayerMovement>()?.RestoreVelocity(Vector3.zero);
        }

        private IEnumerator TurnPlayerToward(Vector3 direction, float seconds, System.Action tick = null)
        {
            Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
            if (flat.sqrMagnitude < 0.0001f) yield break;
            Quaternion start = player.transform.rotation;
            Quaternion end = Quaternion.LookRotation(flat);
            PlayerLook look = player.GetComponent<PlayerLook>();
            float startPitch = look != null ? look.CameraPitch : 0f;
            for (float time = 0f; time < seconds; time += Time.deltaTime)
            {
                float t = Mathf.SmoothStep(0f, 1f, time / seconds);
                player.transform.rotation = Quaternion.Slerp(start, end, t);
                look?.RestoreCameraPitch(Mathf.Lerp(startPitch, 0f, t));
                tick?.Invoke();
                yield return null;
            }
            player.transform.rotation = end;
            look?.RestoreCameraPitch(0f);
        }

        /// <summary>Runs <paramref name="inner"/> and calls <paramref name="tick"/> every frame it is running.</summary>
        private static IEnumerator Ticking(IEnumerator inner, System.Action tick)
        {
            while (inner.MoveNext())
            {
                tick?.Invoke();
                yield return inner.Current;
            }
        }
    }
}
