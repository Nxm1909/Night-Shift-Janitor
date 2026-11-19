using System.Collections;
using System.Collections.Generic;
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
        [SerializeField, Min(0.5f)] private float revealObstacleClearance = 1.4f;
        [SerializeField] private Vector3 nightRevealTriggerFloor = new(-586.6f, 2.82f, -79f);
        [SerializeField] private Vector3 nightRevealTriggerDirection = Vector3.forward;
        [SerializeField, Min(1f)] private float nightRevealTriggerHalfWidth = 7.4f;
        [SerializeField, Min(0.5f)] private float nightRevealTriggerDepth = 3f;
        [SerializeField] private Vector3 nightRevealDepartureDirection = Vector3.right;
        [SerializeField, Min(0.5f)] private float nightRevealPeekAfterPassDistance = 2f;

        private const float NightRevealDialogueSeconds = 8f;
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

        private void BeginNightReveal()
        {
            _phase = ChasePhase.AwaitingReveal;
            agent.isStopped = true;
            if (_chaserAnimator != null) _chaserAnimator.speed = 0f;
            _nightRevealElapsed = 0f;
        }

        private void StartNightAmbience()
        {
            if (nightRevealAmbient == null) return;
            if (_nightRevealAudio == null)
            {
                _nightRevealAudio = gameObject.AddComponent<AudioSource>();
                _nightRevealAudio.playOnAwake = false;
                _nightRevealAudio.spatialBlend = 0f;
            }
            if (_nightRevealAudio.isPlaying) return;
            _nightRevealAudio.volume = nightAmbienceVolume;
            _nightRevealAudio.clip = nightRevealAmbient;
            _nightRevealAudio.loop = true;
            _nightRevealAudio.Play();
        }

        private void UpdateNightReveal()
        {
            Vector3 target = PlayerTarget;
            var cart = PushableCart.Active;
            Transform pushedCart = cart != null && cart.IsPushedBy(player.transform) ? cart.transform : null;
            if (_doorTransit == null && _hidingDoor == null && huntArea.Contains(target) && !IsSheltered(target) &&
                IsInNightRevealTrigger(target) &&
                IsClearOfNightRevealDoorways(target) && HasRoomForNightReveal(target, pushedCart) &&
                (IsHeadingToHuntElevator(target) || CanSeeNightRevealHunter(pushedCart)) &&
                NavMesh.SamplePosition(player.transform.position, out var hall, 4f, HuntFilter) &&
                agent.CalculatePath(hall.position, _huntPath) && _huntPath.status == NavMeshPathStatus.PathComplete)
            {
                Vector3[] hallRoute = _huntPath.corners;
                if (TryBuildRevealEscape(hall.position, pushedCart, out var door, out var escapeRoute, out var departure))
                {
                    _phase = ChasePhase.Revealing;
                    _lightCheckDialoguePending = false;
                    UpdateLightCheckObjective(true, false);
                    _nightRevealRoutine = StartCoroutine(PlayNightReveal(hall.position, hallRoute, door, escapeRoute, departure));
                    return;
                }
            }

            if (HasCheckedBlackout && !_lightCheckDialoguePending && _nightRevealElapsed < NightRevealDialogueDelay)
            {
                float previous = _nightRevealElapsed;
                _nightRevealElapsed += Time.deltaTime;
                if (previous < BlackoutDialogueSeconds && _nightRevealElapsed >= BlackoutDialogueSeconds &&
                    source != null && scream != null) source.PlayOneShot(scream, screamVolume);
                if (previous < NightRevealDialogueDelay && _nightRevealElapsed >= NightRevealDialogueDelay)
                {
                    PlayerDialogueUI.ShowForSeconds(NightRevealDialogueSeconds,
                        GameLocalization.Pair("Tiếng gì thế?", "What was that sound?"),
                        GameLocalization.Pair("Tốt nhất là nên ra khỏi đây.", "I'd better get out of here."));
                }
            }
        }

        private bool IsInNightRevealTrigger(Vector3 target)
        {
            Vector3 forward = Vector3.ProjectOnPlane(nightRevealTriggerDirection, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.01f) return false;

            Vector3 offset = target - nightRevealTriggerFloor;
            float depth = Vector3.Dot(offset, forward);
            float width = Vector3.Dot(offset, Vector3.Cross(Vector3.up, forward));
            return depth >= 0f && depth <= nightRevealTriggerDepth && Mathf.Abs(width) <= nightRevealTriggerHalfWidth;
        }

        private bool IsHeadingToHuntElevator(Vector3 target)
        {
            if (_movement == null) return false;
            Vector3 velocity = Vector3.ProjectOnPlane(_movement.CurrentVelocity, Vector3.up);
            Vector3 towardCabin = Vector3.ProjectOnPlane(_huntCabinCenter - target, Vector3.up);
            return Vector3.Dot(velocity, towardCabin.normalized) > 0.35f;
        }

        private bool IsClearOfNightRevealDoorways(Vector3 target)
        {
            foreach (var door in _classroomDoors)
            {
                Vector3 offset = Vector3.ProjectOnPlane(target - door.Center, Vector3.up);
                if (offset.sqrMagnitude < 2.25f * 2.25f) return false;
            }
            return true;
        }

        private bool HasRoomForNightReveal(Vector3 target, Transform pushedCart)
        {
            if (playerCamera == null || _playerBody == null) return false;

            // Leave clearance from columns at the player's height without including the floor.
            target.y = Mathf.Max(playerCamera.transform.position.y, _playerBody.bounds.min.y + revealObstacleClearance + 0.1f);
            foreach (Collider nearby in Physics.OverlapSphere(target, revealObstacleClearance,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (IsNightRevealObstruction(nearby.transform, pushedCart)) return false;
            return true;
        }

        private bool HasClearNightRevealTurn(Vector3[] route, Transform pushedCart)
        {
            foreach (Vector3 corner in route)
            {
                Vector3 direction = Vector3.ProjectOnPlane(corner - player.transform.position, Vector3.up);
                float distance = direction.magnitude;
                if (distance < 0.4f) continue;

                foreach (var hit in Physics.SphereCastAll(playerCamera.transform.position, 0.3f, direction / distance,
                             Mathf.Min(distance, 2f), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (IsNightRevealObstruction(hit.transform, pushedCart)) return false;
                break;
            }
            return true;
        }

        private bool IsNightRevealObstruction(Transform obstacle, Transform pushedCart) =>
            !obstacle.IsChildOf(player.transform) && !obstacle.IsChildOf(chaser.transform) &&
            (pushedCart == null || !obstacle.IsChildOf(pushedCart));

        private bool CanSeeNightRevealHunter(Transform pushedCart)
        {
            if (playerCamera == null) return false;
            Bounds bounds = ChaserBounds();
            Vector3 origin = playerCamera.transform.position;
            return HasNightRevealView(origin, bounds.center, pushedCart) ||
                HasNightRevealView(origin, bounds.center - Vector3.up * bounds.extents.y * 0.45f, pushedCart);
        }

        private bool HasNightRevealView(Vector3 origin, Vector3 target, Transform pushedCart)
        {
            Vector3 viewport = playerCamera.WorldToViewportPoint(target);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                return false;

            Vector3 offset = target - origin;
            foreach (var hit in Physics.RaycastAll(origin, offset.normalized, offset.magnitude,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (IsNightRevealObstruction(hit.transform, pushedCart)) return false;
            }
            return true;
        }

        private IEnumerator PlayNightReveal(Vector3 hall, Vector3[] hallRoute, ClassroomHidingDoor door,
            Vector3[] escapeRoute, Vector3 departure)
        {
            SpawnWarningNote(door);
            player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            player.LockScriptedControls(this, blockInteraction: true);
            stress.LockIncreases(this);
            abnormalDirector?.TryReserveExternalEncounter(this);
            SetThreatHud(MissionHUD.ThreatStage.TheThing);

            if (playerCamera != null && introductionCamera != null)
            {
                yield return ShowNightRevealCamera(hallRoute);
                RestoreNightRevealCamera();
            }

            PlayerLook look = player.GetComponent<PlayerLook>();
            look?.FocusOn(ChaserBounds().center, 0.45f);
            if (source != null && scream != null) source.PlayOneShot(scream, screamVolume);
            yield return new WaitForSeconds(0.45f);

            agent.isStopped = false;
            SetHuntDestination(hall);

            look?.CancelFocus();
            look?.RestoreCameraPitch(0f);
            var cart = PushableCart.Active;
            if (cart != null && cart.IsPushedBy(player.transform)) cart.Release();
            yield return RunBackToClassroom(door, escapeRoute);
            yield return WatchHunterLeave(door, escapeRoute[escapeRoute.Length - 1], departure);

            _nightRevealSeen = true;
            if (Run is RunSaveData run) run.theThingIntroductionComplete = true;
            _nightRevealRoutine = null;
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

        private IEnumerator WatchHunterLeave(ClassroomHidingDoor door, Vector3 hallPoint, Vector3 departure)
        {
            PlayerDialogueUI.ShowForSeconds(NightRevealDialogueSeconds,
                GameLocalization.Pair("CÁI QUÁI GÌ THẾ HẢ? CÁI NÀY ĐÂU CÓ TRONG HỒ SƠ CÔNG VIỆC!",
                    "WHAT THE HELL WAS THAT? THIS WASN'T IN THE JOB DESCRIPTION!"),
                GameLocalization.Pair("Tôi cần phải ra khỏi đây.", "I need to get out of here."));

            SetHuntDestination(hallPoint);
            Quaternion initialFacing = player.transform.rotation;
            Quaternion doorFacing = Quaternion.LookRotation(-door.Inward);
            for (float elapsed = 0f; elapsed < 8f; elapsed += Time.deltaTime)
            {
                player.transform.rotation = Quaternion.Slerp(initialFacing, doorFacing, Mathf.Clamp01(elapsed / 0.65f));
                if (!agent.pathPending && Vector3.Distance(agent.nextPosition, hallPoint) <= 0.75f) break;
                UpdateNightHunterMotion(true, 9.5f);
                yield return null;
            }

            player.transform.rotation = doorFacing;
            agent.isStopped = true;
            if (_chaserAnimator != null) _chaserAnimator.speed = 0f;
            yield return new WaitForSeconds(2f);

            if (SetHuntDestination(departure))
            {
                agent.isStopped = false;
                Vector3 departureHeading = Vector3.ProjectOnPlane(departure - hallPoint, Vector3.up).normalized;
                for (float elapsed = 0f; elapsed < 12f; elapsed += Time.deltaTime)
                {
                    float pastDoor = Vector3.Dot(agent.nextPosition - door.Center, departureHeading);
                    if (!_revealPeek && pastDoor >= nightRevealPeekAfterPassDistance && door.IsInside(PlayerTarget))
                    {
                        HoldHidingSpot(door, scripted: true);
                        _revealPeek = true;
                        _isPeeking = true;
                    }

                    if (!agent.pathPending && Vector3.Distance(agent.nextPosition, departure) <= 0.8f) break;
                    UpdateNightHunterMotion(false, 3.2f);
                    yield return null;
                }
            }

            _isPeeking = false;
            bool keepHiding = _revealPeek;
            if (keepHiding) yield return new WaitForSeconds(0.35f);
            _revealPeek = false;
            ReleaseHidingSpot();
            if (keepHiding) HoldHidingSpot(door);
            BeginPatrol();
            _ignoreSightUntil = Time.time + 2f;
        }

        private bool TryFindRevealDeparture(ClassroomHidingDoor door, Vector3 hallPoint, out Vector3 departure)
        {
            Vector3 corridor = Vector3.Cross(Vector3.up, door.Inward);
            Vector3 preferred = Vector3.ProjectOnPlane(nightRevealDepartureDirection, Vector3.up);
            if (Mathf.Abs(Vector3.Dot(preferred, corridor)) < 0.1f) preferred = door.Center - _spawnPosition;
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

        private bool TryBuildRevealEscape(Vector3 hall, Transform pushedCart, out ClassroomHidingDoor door,
            out Vector3[] route, out Vector3 departure)
        {
            door = null;
            route = null;
            departure = default;
            float closest = float.PositiveInfinity;
            var path = new NavMeshPath();
            foreach (var candidate in _classroomDoors)
            {
                if (candidate.IsBlockedInside) continue;
                Vector3 outside = candidate.TransitPoint(false, _playerBody.radius);
                outside.y = hall.y;
                if (!NavMesh.SamplePosition(outside, out var approach, 1.5f, HuntFilter) ||
                    Vector3.Dot(approach.position - candidate.Center, candidate.Inward) >= -0.6f ||
                    !NavMesh.CalculatePath(hall, approach.position, HuntFilter, path) ||
                    path.status != NavMeshPathStatus.PathComplete)
                    continue;
                var corners = path.corners;
                if (corners.Length == 0) continue;
                float distance = 0f;
                for (int i = 1; i < corners.Length; i++)
                    distance += Vector3.Distance(corners[i - 1], corners[i]);
                if (distance >= closest || !HasClearNightRevealTurn(corners, pushedCart) ||
                    !TryFindRevealDeparture(candidate, approach.position, out var exit))
                    continue;
                closest = distance;
                door = candidate;
                route = corners;
                departure = exit;
            }
            return door != null;
        }

        private IEnumerator RunBackToClassroom(ClassroomHidingDoor door, Vector3[] route)
        {
            _revealEscapeDoor = door;
            Transform eyes = playerCamera != null ? playerCamera.transform : null;
            Vector3 eyeHome = eyes != null ? eyes.localPosition : Vector3.zero;
            float nextRepath = 0f;
            try
            {
                foreach (Vector3 corner in route)
                    yield return RunRevealLeg(corner, true);

                Vector3 outside = door.TransitPoint(false, _playerBody.radius);
                yield return RunRevealLeg(outside, true);
                if (eyes != null) eyes.localPosition = eyeHome;
                // Look at the door, open it, go in, turn round and close it, then back away from it.
                // The Thing keeps coming (a little slower) so the gap stays the same as before.
                System.Action keepComing = () => UpdateNightHunterMotion(true, 5f);
                yield return TurnPlayerToward(door.Inward, 0.3f, keepComing);
                yield return Ticking(door.SwingBoth(true, 0.45f), keepComing);
                Vector3 inside = door.TransitPoint(true, _playerBody.radius);
                yield return RunRevealLeg(inside, false);
                if (eyes != null) eyes.localPosition = eyeHome;
                yield return TurnPlayerToward(-door.Inward, 0.35f, keepComing);
                yield return Ticking(door.SwingBoth(false, 0.35f), keepComing);
                yield return Ticking(WalkTo(StancePoint(door)), keepComing);
            }
            finally
            {
                if (eyes != null) eyes.localPosition = eyeHome;
                door.SetBothOpen(false);
                _revealEscapeDoor = null;
            }

            IEnumerator RunRevealLeg(Vector3 point, bool pursue)
            {
                float timeBudget = Vector3.Distance(player.transform.position, point) / RevealRunSpeed + 1f;
                for (float elapsed = 0f; elapsed < timeBudget; elapsed += Time.deltaTime)
                {
                    Vector3 offset = Vector3.ProjectOnPlane(point - player.transform.position, Vector3.up);
                    if (offset.sqrMagnitude < 0.045f) yield break;
                    player.transform.rotation = Quaternion.RotateTowards(player.transform.rotation,
                        Quaternion.LookRotation(offset), Time.deltaTime * 540f);
                    _playerBody.Move(Vector3.ClampMagnitude(offset, RevealRunSpeed * Time.deltaTime) +
                        Vector3.down * (3f * Time.deltaTime));
                    if (eyes != null)
                        eyes.localPosition = eyeHome + Vector3.up * (Mathf.Sin(Time.time * 22f) * 0.055f);

                    if (pursue && Time.time >= nextRepath)
                    {
                        nextRepath = Time.time + 0.3f;
                        if (NavMesh.SamplePosition(PlayerTarget, out var runner, 2.5f, HuntFilter))
                            SetHuntDestination(runner.position);
                    }
                    UpdateNightHunterMotion(true, 8.5f);
                    yield return null;
                }
            }
        }

        private IEnumerator ShowNightRevealCamera(Vector3[] hallRoute)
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
            float cameraHeight = Mathf.Clamp(focus.y - agent.nextPosition.y, 1.6f, 3.4f);
            var approach = new List<Vector3> { eyes.position };
            float distanceFromHunter = Mathf.Max(7f, ChaserBounds().extents.y * 2.5f);
            int nearCorner = 0;
            Vector3 approachEnd = eyes.position;
            for (int i = 1; i < hallRoute.Length; i++)
            {
                float length = Vector3.Distance(hallRoute[i - 1], hallRoute[i]);
                if (length < distanceFromHunter)
                {
                    distanceFromHunter -= length;
                    continue;
                }
                nearCorner = i;
                approachEnd = Vector3.MoveTowards(hallRoute[i - 1], hallRoute[i], distanceFromHunter) + Vector3.up * cameraHeight;
                break;
            }

            if (nearCorner > 0)
            {
                for (int i = hallRoute.Length - 1; i >= nearCorner; i--)
                    approach.Add(hallRoute[i] + Vector3.up * cameraHeight);
                approach.Add(approachEnd);
            }

            float total = 0f;
            for (int i = 1; i < approach.Count; i++) total += Vector3.Distance(approach[i - 1], approach[i]);
            for (float elapsed = 0f; elapsed < 1.55f; elapsed += Time.deltaTime)
            {
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / 1.55f);
                float remaining = total * progress;
                for (int i = 1; i < approach.Count; i++)
                {
                    float length = Vector3.Distance(approach[i - 1], approach[i]);
                    if (remaining <= length || i == approach.Count - 1)
                    {
                        view.position = Vector3.MoveTowards(approach[i - 1], approach[i], remaining);
                        break;
                    }
                    remaining -= length;
                }
                Vector3 direction = focus - view.position;
                if (direction.sqrMagnitude > 0.01f)
                    view.rotation = Quaternion.Slerp(view.rotation, Quaternion.LookRotation(direction), Time.deltaTime * 7f);
                yield return null;
            }

            Vector3 orbit = approachEnd - focus;
            if (orbit.sqrMagnitude < 0.01f) orbit = chaser.transform.forward * 7f;
            orbit = Vector3.ClampMagnitude(orbit, 9f);
            Vector3 left = Quaternion.AngleAxis(-80f, Vector3.up) * orbit;
            Vector3 right = Quaternion.AngleAxis(80f, Vector3.up) * orbit;
            float angle = (SafeRevealCamera(focus, left) - focus).sqrMagnitude >
                (SafeRevealCamera(focus, right) - focus).sqrMagnitude ? -80f : 80f;

            for (float elapsed = 0f; elapsed < 1.65f; elapsed += Time.deltaTime)
            {
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / 1.65f);
                Vector3 target = SafeRevealCamera(focus, Quaternion.AngleAxis(angle * progress, Vector3.up) * orbit);
                view.position = Vector3.Lerp(view.position, target, Time.deltaTime * 10f);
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
