using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class SmillyChaseEncounter
    {
        [Header("The Thing Audio")]
        [SerializeField] private AudioClip nightRevealAmbient;
        [SerializeField, Range(0f, 1f)] private float nightAmbienceVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float screamVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float breakerVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float chaseMusicVolume = 1f;
        [SerializeField, Min(0.1f)] private float chaseMusicFadeSeconds = 2f;
        [SerializeField, Range(0f, 1f)] private float captureVolume = 1f;
        [SerializeField] private AudioClip nightRevealHeartbeat;
        [SerializeField, Range(0f, 1f)] private float nightRevealHeartbeatVolume = 0.95f;

        [Header("The Thing Introduction")]
        [SerializeField, Min(0.5f)] private float nightRevealPeekAfterPassDistance = 2f;

        private const float NightRevealDialogueDelay = BlackoutDialogueSeconds + 1.25f;
        private const float RevealRunSpeed = 7.5f;
        private AudioSource _nightRevealAudio;
        private AudioSource _nightRevealHeartbeatAudio;
        private AudioClip _nightHeartbeatLoop;
        private bool _revealPeek;
        private Coroutine _nightRevealRoutine;
        private ClassroomHidingDoor _revealEscapeDoor;
        private float _nightRevealElapsed;
        private bool _nightRevealCameraActive;
        private bool _nightRevealPlayerCameraWasEnabled;
        private bool _nightRevealSeen;

        public bool HasNightHeartbeat => HasNightHunterInArea &&
            _nightRevealHeartbeatAudio != null && _nightRevealHeartbeatAudio.isPlaying;

        private bool ShouldPlayNightReveal => NightHuntDay == 1 &&
            !_nightRevealSeen && Run?.theThingIntroductionComplete != true;

        private void StartNightAmbience()
        {
            if (nightRevealAmbient == null) return;
            if (_nightRevealAudio == null)
            {
                _nightRevealAudio = gameObject.AddComponent<AudioSource>();
                _nightRevealAudio.playOnAwake = false;
                _nightRevealAudio.spatialBlend = 0f;
                NightShiftJanitor.Audio.AudioVolumes.Route(_nightRevealAudio, NightShiftJanitor.Audio.AudioCategory.Ambience);
            }
            if (_nightRevealAudio.isPlaying) return;
            _nightRevealAudio.volume = nightAmbienceVolume;
            _nightRevealAudio.clip = nightRevealAmbient;
            _nightRevealAudio.loop = true;
            _nightRevealAudio.Play();
        }

        private bool TryStartNightReveal()
        {
            if (_doorTransit != null || _hidingDoor != null || _playerBody == null) return false;

            Vector3 feet = player.transform.position;
            feet.y = _playerBody.bounds.min.y;
            if (!TryBuildRevealEscape(feet, out var door, out var escapeRoute, out var departure, out bool cutToDoor))
                return false;

            _phase = ChasePhase.Revealing;
            agent.ResetPath();
            agent.isStopped = true;
            if (_chaserAnimator != null) _chaserAnimator.speed = 0f;
            _lightCheckDialoguePending = false;
            UpdateLightCheckObjective(true, false);
            _nightRevealRoutine = StartCoroutine(PlayNightReveal(door, escapeRoute, departure, cutToDoor));
            return true;
        }

        private void UpdateNightRevealDialogue()
        {
            if (HasCheckedBlackout && !_lightCheckDialoguePending && _nightRevealElapsed < NightRevealDialogueDelay)
            {
                float previous = _nightRevealElapsed;
                _nightRevealElapsed += Time.deltaTime;
                if (previous < BlackoutDialogueSeconds && _nightRevealElapsed >= BlackoutDialogueSeconds &&
                    source != null && scream != null) source.PlayOneShot(scream, screamVolume);
                if (previous < NightRevealDialogueDelay && _nightRevealElapsed >= NightRevealDialogueDelay)
                {
                    PlayerDialogueUI.ShowThought(
                        GameLocalization.Pair("Tiếng gì thế?", "What was that sound?"),
                        GameLocalization.Pair("Tốt nhất là nên ra khỏi đây.", "I'd better get out of here."));
                }
            }
        }

        private EncounterCinematic _revealCinematic;
        private float RevealDelta => _revealCinematic?.DeltaTime ?? Time.deltaTime;
        private IEnumerator PlayNightReveal(ClassroomHidingDoor door, Vector3[] escapeRoute, Vector3? departure, bool cutToDoor)
        {
            _revealCinematic = new EncounterCinematic(this, shift);
            SpawnWarningNote(door);
            player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            player.LockScriptedControls(this, blockInteraction: true);
            stress.LockIncreases(this);
            abnormalDirector?.TryReserveExternalEncounter(this);

            if (playerCamera != null && introductionCamera != null)
            {
                yield return ShowNightRevealCamera();
                if (!cutToDoor) RestoreNightRevealCamera();
            }

            PlayerLook look = player.GetComponent<PlayerLook>();
            look?.FocusOn(ChaserBounds().center, 0.45f);
            if (source != null && scream != null) source.PlayOneShot(scream, screamVolume);
            yield return _revealCinematic.Wait(0.45f);

            look?.CancelFocus();
            look?.RestoreCameraPitch(0f);
            var cart = PushableCart.Active;
            if (cart != null && cart.IsPushedBy(player.transform)) cart.Release();
            if (cutToDoor)
            {
                if (HunterDistanceSquared(escapeRoute[0]) < 3.5f * 3.5f)
                {
                    if (departure is Vector3 clearSide) agent.Warp(clearSide);
                    else if (NavMesh.SamplePosition(_spawnPosition, out var spawn, 5f, HuntFilter) &&
                             Vector3.Distance(spawn.position, escapeRoute[0]) >= 3.5f) agent.Warp(spawn.position);
                }
                PlaceRevealPlayer(escapeRoute[0], door.Inward);
                RestoreNightRevealCamera();
            }
            else if (SetHuntDestination(escapeRoute[0])) agent.isStopped = false;

            yield return RunBackToClassroom(door, escapeRoute, pursue: !cutToDoor);
            yield return WatchHunterLeave(door, escapeRoute[escapeRoute.Length - 1], departure);

            _revealCinematic?.Dispose();_revealCinematic=null;
            _nightRevealSeen = true;
            if (Run is RunSaveData run) run.theThingIntroductionComplete = true;
            _nightRevealRoutine = null;
            SetThreatHud(MissionHUD.ThreatStage.TheThing);
            BeginPatrol();
            _ignoreSightUntil = Time.time + 2f;
        }

        private void UpdateNightHeartbeat()
        {
            UpdateHeartbeatProximity();
            if (!IsActive || !HasNightHunterInArea)
            {
                if (_nightRevealHeartbeatAudio != null && _nightRevealHeartbeatAudio.isPlaying)
                    _nightRevealHeartbeatAudio.Stop();
                return;
            }
            if (_nightRevealHeartbeatAudio == null)
            {
                _nightRevealHeartbeatAudio = gameObject.AddComponent<AudioSource>();
                _nightRevealHeartbeatAudio.playOnAwake = false;
                _nightRevealHeartbeatAudio.spatialBlend = 0f;
                _nightRevealHeartbeatAudio.loop = true;
                _nightRevealHeartbeatAudio.priority = 16;
                _nightHeartbeatLoop = CreateNightHeartbeatLoop();
                _nightRevealHeartbeatAudio.clip = _nightHeartbeatLoop;
            }
            _nightRevealHeartbeatAudio.pitch = HunterHeartbeatPitch;
            _nightRevealHeartbeatAudio.volume = NightHeartbeatSourceVolume;
            if (!_nightRevealHeartbeatAudio.isPlaying && !AudioListener.pause)
                _nightRevealHeartbeatAudio.Play();
        }

        private AudioClip CreateNightHeartbeatLoop()
        {
            // Keep one pair of thumps from the authored track, without its long gaps.
            const float firstBeat = 0.4f;
            AudioClip sourceClip = nightRevealHeartbeat;
            int sampleRate = sourceClip != null ? sourceClip.frequency : 44100;
            var beat = new float[sampleRate];
            int start = Mathf.RoundToInt(firstBeat * sampleRate);
            int channels = sourceClip != null ? sourceClip.channels : 1;
            var recorded = new float[beat.Length * channels];
            bool loaded = sourceClip != null && sourceClip.loadState == AudioDataLoadState.Loaded &&
                sourceClip.samples >= start + beat.Length && sourceClip.GetData(recorded, start);

            float peak = 0f;
            for (int i = 0; i < beat.Length; i++)
            {
                if (loaded)
                {
                    for (int channel = 0; channel < channels; channel++)
                        beat[i] += recorded[i * channels + channel] / channels;
                }
                peak = Mathf.Max(peak, Mathf.Abs(beat[i]));
            }

            int fadeSamples = Mathf.Max(1, sampleRate / 80);
            for (int i = 0; i < beat.Length; i++)
            {
                float fade = Mathf.Clamp01(Mathf.Min(i, beat.Length - 1 - i) / (float)fadeSamples);
                if (peak >= 0.01f)
                {
                    beat[i] = beat[i] / peak * 0.95f * fade;
                }
                else
                {
                    float time = i / (float)sampleRate;
                    beat[i] = (HeartbeatPulse(time - 0.04f, 65f) + 0.65f * HeartbeatPulse(time - 0.28f, 53f)) * fade;
                }
            }

            var loop = AudioClip.Create("The Thing Heartbeat Loop", beat.Length, 1, sampleRate, false);
            loop.SetData(beat, 0);
            return loop;
        }

        private static float HeartbeatPulse(float time, float frequency) => time < 0f
            ? 0f
            : Mathf.Sin(2f * Mathf.PI * frequency * time) * Mathf.Exp(-24f * time) * Mathf.Clamp01(time * 90f);

        private IEnumerator WatchHunterLeave(ClassroomHidingDoor door, Vector3 hallPoint, Vector3? departure)
        {
            PlayerDialogueUI.ShowThought(
                GameLocalization.Pair("Cái quái gì vậy...? Không ai nói với mình chuyện này.",
                    "What the hell was that...? Nobody told me about this."),
                GameLocalization.Pair("Mình có thể nấp sau cửa lớp. Phải tìm đường ra khỏi đây.",
                    "I can hide behind classroom doors. I need to find a way out."));

            SetHuntDestination(hallPoint);
            Quaternion initialFacing = player.transform.rotation;
            Quaternion doorFacing = Quaternion.LookRotation(-door.Inward);
            for (float elapsed = 0f; elapsed < 8f; elapsed += RevealDelta)
            {
                player.transform.rotation = Quaternion.Slerp(initialFacing, doorFacing, Mathf.Clamp01(elapsed / 0.65f));
                if (_revealCinematic?.SkipRequested == true && agent.isOnNavMesh && agent.Warp(hallPoint)) break;
                if (!agent.pathPending && Vector3.Distance(agent.nextPosition, hallPoint) <= 0.75f) break;
                UpdateNightHunterMotion(true, 9.5f);
                yield return null;
            }

            player.transform.rotation = doorFacing;
            agent.isStopped = true;
            if (_chaserAnimator != null) _chaserAnimator.speed = 0f;
            yield return _revealCinematic.Wait(2f);

            if (departure is Vector3 exit && SetHuntDestination(exit))
            {
                agent.isStopped = false;
                Vector3 departureHeading = Vector3.ProjectOnPlane(exit - hallPoint, Vector3.up).normalized;
                for (float elapsed = 0f; elapsed < 12f; elapsed += RevealDelta)
                {
                    if (_revealCinematic?.SkipRequested == true && agent.isOnNavMesh && agent.Warp(exit)) break;
                    float pastDoor = Vector3.Dot(agent.nextPosition - door.Center, departureHeading);
                    if (!_revealPeek && pastDoor >= nightRevealPeekAfterPassDistance && door.IsInside(PlayerTarget))
                    {
                        HoldHidingSpot(door, scripted: true);
                        _revealPeek = true;
                        _isPeeking = true;
                    }

                    if (!agent.pathPending && Vector3.Distance(agent.nextPosition, exit) <= 0.8f) break;
                    UpdateNightHunterMotion(false, 3.2f);
                    yield return null;
                }
            }

            _isPeeking = false;
            if (_revealPeek) yield return _revealCinematic.Wait(0.35f);
            _revealPeek = false;
            ReleaseHidingSpot();
            if (door.IsInside(PlayerTarget)) HoldHidingSpot(door);
        }

        private bool TryFindRevealDeparture(ClassroomHidingDoor door, Vector3 hallPoint, out Vector3 departure)
        {
            Vector3 corridor = Vector3.Cross(Vector3.up, door.Inward);
            Vector3 preferred = hallPoint - agent.nextPosition;
            if (Mathf.Abs(Vector3.Dot(preferred, corridor)) < 0.1f) preferred = chaser.transform.forward;
            corridor *= Vector3.Dot(preferred, corridor) < 0f ? -1f : 1f;

            for (int side = 1; side >= -1; side -= 2)
            for (float distance = 16f; distance >= 8f; distance -= 2f)
            {
                Vector3 direction = corridor * side;
                if (NavMesh.SamplePosition(hallPoint + direction * distance, out var sample, 2f, HuntFilter) &&
                    Vector3.Dot(sample.position - hallPoint, direction) >= 7f &&
                    !NavMesh.Raycast(hallPoint, sample.position, out _, HuntFilter))
                {
                    departure = sample.position;
                    return true;
                }
            }

            departure = default;
            return false;
        }

        private bool TryBuildRevealEscape(Vector3 feet, out ClassroomHidingDoor door,
            out Vector3[] route, out Vector3? departure, out bool cutToDoor)
        {
            door = null;
            route = null;
            departure = default;
            cutToDoor = false;
            int bestPriority = int.MaxValue;
            float closest = float.PositiveInfinity;
            var path = new NavMeshPath();
            bool hasHall = NavMesh.SamplePosition(feet, out var start, 4f, HuntFilter);
            Vector3 hall = hasHall ? start.position : feet;
            Vector3[] hunterApproach = hasHall && agent.CalculatePath(hall, path) && path.status == NavMeshPathStatus.PathComplete
                ? path.corners : new[] { agent.nextPosition, hall };
            foreach (var candidate in _classroomDoors)
            {
                if (candidate.IsBlockedInside) continue;
                Vector3 outside = candidate.TransitPoint(false, _playerBody.radius);
                outside.y = feet.y;
                bool onNavMesh = NavMesh.SamplePosition(outside, out var approach, 1.5f, HuntFilter) &&
                    Vector3.Dot(approach.position - candidate.Center, candidate.Inward) < -0.6f;
                Vector3 endpoint = onNavMesh ? approach.position : outside;
                Vector3[] corners = hasHall && onNavMesh && NavMesh.CalculatePath(hall, endpoint, HuntFilter, path) &&
                    path.status == NavMeshPathStatus.PathComplete ? path.corners : null;
                float distance = Vector3.Distance(feet, endpoint);
                int priority = onNavMesh ? 2 : 3;
                if (corners != null && corners.Length > 0)
                {
                    priority = RevealRouteCrossesApproach(corners, hunterApproach, hall) ? 1 : 0;
                    distance = Vector3.Distance(feet, corners[0]);
                    for (int i = 1; i < corners.Length; i++)
                        distance += Vector3.Distance(corners[i - 1], corners[i]);
                }

                if (priority > bestPriority || (priority == bestPriority && distance >= closest)) continue;
                bestPriority = priority;
                closest = distance;
                door = candidate;
                cutToDoor = priority != 0;
                route = cutToDoor ? new[] { endpoint } : corners;
            }
            if (door == null) return false;
            if (bestPriority < 3 && TryFindRevealDeparture(door, route[route.Length - 1], out var exit)) departure = exit;
            return true;
        }

        private void PlaceRevealPlayer(Vector3 floor, Vector3 facing)
        {
            float feetOffset = player.transform.position.y - _playerBody.bounds.min.y;
            _playerBody.enabled = false;
            player.transform.SetPositionAndRotation(floor + Vector3.up * feetOffset, Quaternion.LookRotation(facing));
            _playerBody.enabled = true;
            Physics.SyncTransforms();
        }

        private static bool RevealRouteCrossesApproach(Vector3[] route, Vector3[] hunterApproach, Vector3 hall)
        {
            if (hunterApproach.Length < 2) return false;

            // Both actors start by moving away from or toward the player's starting point.
            // Trim the shared end so a sideways turn at the start is still a valid escape.
            float sharedEnd = Mathf.Min(3f, Vector3.Distance(hunterApproach[0], hall) * 0.45f);
            float clearance = Mathf.Min(2.25f, sharedEnd * 0.85f);
            for (int i = hunterApproach.Length - 1; i > 0; i--)
            {
                Vector3 start = hunterApproach[i - 1];
                Vector3 end = hunterApproach[i];
                float length = Vector3.Distance(start, end);
                if (length <= sharedEnd)
                {
                    sharedEnd -= length;
                    continue;
                }

                end = Vector3.MoveTowards(end, start, sharedEnd);
                sharedEnd = 0f;
                Vector3 segment = Vector3.ProjectOnPlane(end - start, Vector3.up);
                if (segment.sqrMagnitude < 0.001f) continue;
                for (int j = 1; j < route.Length; j++)
                {
                    int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(route[j - 1], route[j]) / 0.65f));
                    for (int step = 1; step <= steps; step++)
                    {
                        Vector3 point = Vector3.Lerp(route[j - 1], route[j], (float)step / steps);
                        Vector3 offset = Vector3.ProjectOnPlane(point - start, Vector3.up);
                        float t = Mathf.Clamp01(Vector3.Dot(offset, segment) / segment.sqrMagnitude);
                        if ((offset - segment * t).sqrMagnitude < clearance * clearance) return true;
                    }
                }
            }
            return false;
        }

        private IEnumerator RunBackToClassroom(ClassroomHidingDoor door, Vector3[] route, bool pursue)
        {
            _revealEscapeDoor = door;
            Transform eyes = playerCamera != null ? playerCamera.transform : null;
            Vector3 eyeHome = eyes != null ? eyes.localPosition : Vector3.zero;
            float nextRepath = 0f;
            try
            {
                foreach (Vector3 corner in route)
                    yield return RunRevealLeg(corner, pursue);

                Vector3 outside = door.TransitPoint(false, _playerBody.radius);
                yield return RunRevealLeg(outside, pursue);
                if (eyes != null) eyes.localPosition = eyeHome;
                // Look at the door, open it, go in, turn round and close it, then back away from it.
                // The Thing keeps coming (a little slower) so the gap stays the same as before.
                bool hunterIsClosingIn = pursue;
                System.Action keepComing = () => { if (hunterIsClosingIn) UpdateNightHunterMotion(true, 5f); };
                yield return TurnPlayerToward(door.Inward, 0.3f, keepComing);
                yield return Ticking(door.SwingBoth(true, 0.45f, playHideSfx: true), keepComing);
                Vector3 inside = door.TransitPoint(true, _playerBody.radius);
                yield return RunRevealLeg(inside, false);
                if (!door.IsInside(PlayerTarget))
                {
                    inside.y = _playerBody.bounds.min.y;
                    PlaceRevealPlayer(inside, door.Inward);
                }
                if (!pursue) hunterIsClosingIn = SetHuntDestination(route[route.Length - 1]);
                if (eyes != null) eyes.localPosition = eyeHome;
                yield return TurnPlayerToward(-door.Inward, 0.35f, keepComing);
                yield return Ticking(door.SwingBoth(false, 0.35f, playHideSfx: true), keepComing);
                yield return Ticking(WalkTo(StancePoint(door)), keepComing);
            }
            finally
            {
                if (eyes != null) eyes.localPosition = eyeHome;
                door.SetBothOpen(false);
                _revealEscapeDoor = null;
            }

            IEnumerator RunRevealLeg(Vector3 point, bool trackRunner)
            {
                float timeBudget = Vector3.Distance(player.transform.position, point) / RevealRunSpeed + 1f;
                for (float elapsed = 0f; elapsed < timeBudget; elapsed += RevealDelta)
                {
                    Vector3 offset = Vector3.ProjectOnPlane(point - player.transform.position, Vector3.up);
                    if (offset.sqrMagnitude < 0.045f) yield break;
                    player.transform.rotation = Quaternion.RotateTowards(player.transform.rotation,
                        Quaternion.LookRotation(offset), Time.deltaTime * 540f);
                    _playerBody.Move(Vector3.ClampMagnitude(offset, RevealRunSpeed * RevealDelta) +
                        Vector3.down * (3f * Time.deltaTime));
                    if (eyes != null)
                        eyes.localPosition = eyeHome + Vector3.up * (Mathf.Sin(Time.time * 22f) * 0.055f);

                    if (trackRunner && Time.time >= nextRepath)
                    {
                        nextRepath = Time.time + 0.3f;
                        if (NavMesh.SamplePosition(PlayerTarget, out var runner, 2.5f, HuntFilter))
                            SetHuntDestination(runner.position);
                    }
                    if (pursue) UpdateNightHunterMotion(true, 8.5f);
                    yield return null;
                }
            }
        }

        private IEnumerator ShowNightRevealCamera()
        {
            Transform view = introductionCamera.transform;
            Transform eyes = playerCamera.transform;
            view.SetPositionAndRotation(eyes.position, eyes.rotation);
            introductionCamera.fieldOfView = 63f;
            _nightRevealPlayerCameraWasEnabled = playerCamera.enabled;
            _nightRevealCameraActive = true;
            playerCamera.enabled = false;
            introductionCamera.enabled = true;

            Vector3 focus = ChaserBounds().center;
            Vector3 start = eyes.position;
            Vector3 orbit = Vector3.ClampMagnitude(start - focus, 9f);
            if (orbit.sqrMagnitude < 0.01f) orbit = chaser.transform.forward * 7f;
            Vector3 approach = SafeRevealCamera(focus, orbit);

            for (float elapsed = 0f; elapsed < 1.55f; elapsed += RevealDelta)
            {
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / 1.55f);
                view.position = SafeRevealCamera(focus, Vector3.Lerp(start, approach, progress) - focus);
                Vector3 direction = focus - view.position;
                if (direction.sqrMagnitude > 0.01f)
                    view.rotation = Quaternion.Slerp(view.rotation, Quaternion.LookRotation(direction), Time.deltaTime * 7f);
                yield return null;
            }

            orbit = approach - focus;
            Vector3 left = Quaternion.AngleAxis(-80f, Vector3.up) * orbit;
            Vector3 right = Quaternion.AngleAxis(80f, Vector3.up) * orbit;
            float angle = (SafeRevealCamera(focus, left) - focus).sqrMagnitude >
                (SafeRevealCamera(focus, right) - focus).sqrMagnitude ? -80f : 80f;

            for (float elapsed = 0f; elapsed < 1.65f; elapsed += RevealDelta)
            {
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / 1.65f);
                Vector3 target = Quaternion.AngleAxis(angle * progress, Vector3.up) * orbit;
                view.position = SafeRevealCamera(focus, Vector3.Lerp(view.position - focus, target, Time.deltaTime * 10f));
                if ((focus - view.position).sqrMagnitude > 0.01f) view.LookAt(focus);
                yield return null;
            }
        }

        private Vector3 SafeRevealCamera(Vector3 focus, Vector3 offset)
        {
            float length = offset.magnitude;
            if (length < 0.01f) return focus;
            Vector3 direction = offset / length;
            foreach (var hit in Physics.SphereCastAll(focus, 0.2f, direction, length,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(chaser.transform) || hit.transform.IsChildOf(player.transform)) continue;
                length = Mathf.Min(length, Mathf.Max(0.3f, hit.distance - 0.15f));
            }
            return focus + direction * length;
        }

        private void RestoreNightRevealCamera()
        {
            if (!_nightRevealCameraActive) return;
            _nightRevealCameraActive = false;
            if (introductionCamera != null) introductionCamera.enabled = false;
            if (playerCamera != null) playerCamera.enabled = _nightRevealPlayerCameraWasEnabled;
        }

        private void CancelNightReveal()
        {
            _revealCinematic?.Dispose();_revealCinematic=null;
            _lightCheckDialoguePending = false;
            if (_nightRevealAudio != null) _nightRevealAudio.Stop();
            if (_nightRevealHeartbeatAudio != null) _nightRevealHeartbeatAudio.Stop();
            if (_revealPeek)
            {
                _revealPeek = false;
                ReleaseHidingSpot();
            }
            if (_revealEscapeDoor != null) _revealEscapeDoor.SetBothOpen(false);
            if (_nightRevealRoutine != null)
            {
                StopCoroutine(_nightRevealRoutine);
                _nightRevealRoutine = null;
                player?.GetComponent<PlayerLook>()?.CancelFocus();
                player?.UnlockScriptedControls(this);
            }
            RestoreNightRevealCamera();
        }
    }
}
