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
        [SerializeField, Range(0f, 1f)] private float nightRevealHeartbeatVolume = 0.7f;

        [Header("The Thing Introduction")]
        [SerializeField] private AbnormalArea nightRevealHallway;
        [SerializeField, Min(1f)] private float revealFleeDistance = 30f;
        [SerializeField] private Vector3 nightRevealFallbackFloor = new(-561.9f, 2.82f, -92.28f);

        private const float NightRevealDialogueSeconds = 8f;
        private const float NightRevealDialogueDelay = BlackoutDialogueSeconds + 1.25f;
        private const float RevealRunSpeed = 7.5f;
        private AudioSource _nightRevealAudio;
        private AudioSource _nightRevealHeartbeatAudio;
        private bool _revealPeek;
        private Coroutine _nightRevealRoutine;
        private ClassroomHidingDoor _revealEscapeDoor;
        private Vector3? _revealRoomPosition;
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
            if (_doorTransit == null && _hidingDoor == null && huntArea.Contains(target) && !IsSheltered(target) &&
                IsClearOfNightRevealDoorways(target) && CanSeeNightRevealHunter() &&
                NavMesh.SamplePosition(player.transform.position, out var hall, 4f, HuntFilter) &&
                agent.CalculatePath(hall.position, _huntPath) && _huntPath.status == NavMeshPathStatus.PathComplete)
            {
                Vector3[] hallRoute = _huntPath.corners;
                if (TryBuildRevealEscape(hall.position, out var door, out var escapeRoute))
                {
                    _phase = ChasePhase.Revealing;
                    _nightRevealRoutine = StartCoroutine(PlayNightReveal(hall.position, hallRoute, door, escapeRoute));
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

        private bool IsClearOfNightRevealDoorways(Vector3 target)
        {
            if (nightRevealHallway == null) return false;
            Vector3 side = nightRevealHallway.transform.forward * 0.85f;
            if (!nightRevealHallway.Contains(target - side) || !nightRevealHallway.Contains(target + side))
                return false;

            foreach (var door in _classroomDoors)
            {
                Vector3 offset = Vector3.ProjectOnPlane(target - door.Center, Vector3.up);
                if (offset.sqrMagnitude < 2.25f * 2.25f) return false;
            }
            return true;
        }

        private bool CanSeeNightRevealHunter()
        {
            if (playerCamera == null) return false;
            Bounds bounds = ChaserBounds();
            Vector3 origin = playerCamera.transform.position;
            var cart = PushableCart.Active;
            Transform pushedCart = cart != null && cart.IsPushedBy(player.transform) ? cart.transform : null;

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
                if (!hit.transform.IsChildOf(player.transform) && !hit.transform.IsChildOf(chaser.transform) &&
                    (pushedCart == null || !hit.transform.IsChildOf(pushedCart)))
                    return false;
            }
            return true;
        }

        private IEnumerator PlayNightReveal(Vector3 hall, Vector3[] hallRoute, ClassroomHidingDoor door, Vector3[] escapeRoute)
        {
            player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            player.LockScriptedControls(this, blockInteraction: true);
            stress.LockIncreases(this);
            abnormalDirector?.TryReserveExternalEncounter(this);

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
            const float revealChaseSpeed = 8.5f;
            for (float elapsed = 0f; elapsed < 18f; elapsed += Time.deltaTime)
            {
                UpdateNightHunterMotion(true, revealChaseSpeed);
                Vector3 separation = Vector3.ProjectOnPlane(PlayerTarget - agent.nextPosition, Vector3.up);
                if (separation.sqrMagnitude <= revealFleeDistance * revealFleeDistance) break;
                yield return null;
            }

            look?.CancelFocus();
            look?.RestoreCameraPitch(0f);
            var cart = PushableCart.Active;
            if (cart != null && cart.IsPushedBy(player.transform)) cart.Release();
            yield return RunBackToClassroom(door, escapeRoute);
            yield return WatchHunterLeave(door, escapeRoute[escapeRoute.Length - 1]);

            _nightRevealSeen = true;
            if (Run is RunSaveData run) run.theThingIntroductionComplete = true;
            _nightRevealRoutine = null;
        }

        private void UpdateNightHeartbeat()
        {
            if (!IsActive || !HasNightHunterInArea || nightRevealHeartbeat == null)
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
                _nightRevealHeartbeatAudio.pitch = 1f;
            }
            if (_nightRevealHeartbeatAudio.clip != nightRevealHeartbeat)
                _nightRevealHeartbeatAudio.clip = nightRevealHeartbeat;
            _nightRevealHeartbeatAudio.volume = NightHeartbeatSourceVolume;
            if (!_nightRevealHeartbeatAudio.isPlaying && !AudioListener.pause)
                _nightRevealHeartbeatAudio.Play();
        }

        private IEnumerator WatchHunterLeave(ClassroomHidingDoor door, Vector3 hallPoint)
        {
            PlayerDialogueUI.ShowForSeconds(NightRevealDialogueSeconds,
                GameLocalization.Pair("CÁI QUÁI GÌ THẾ HẢ? CÁI NÀY ĐÂU CÓ TRONG HỒ SƠ CÔNG VIỆC!",
                    "WHAT THE HELL WAS THAT? THIS WASN'T IN THE JOB DESCRIPTION!"),
                GameLocalization.Pair("Tôi cần phải ra khỏi đây.", "I need to get out of here."));

            SetHuntDestination(hallPoint);
            Quaternion initialFacing = player.transform.rotation;
            Quaternion doorFacing = Quaternion.LookRotation(-door.Inward);
            for (float elapsed = 0f; elapsed < NightRevealDialogueSeconds; elapsed += Time.deltaTime)
            {
                // Turn back toward the door while the hunter closes the distance outside.
                float turn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(NightRevealDialogueSeconds - 1.2f, NightRevealDialogueSeconds - 0.2f, elapsed));
                player.transform.rotation = Quaternion.Slerp(initialFacing, doorFacing, turn);
                UpdateNightHunterMotion(true, 9.5f);
                yield return null;
            }

            player.transform.rotation = doorFacing;
            if (door.IsInside(PlayerTarget))
            {
                HoldHidingSpot(door, scripted: true);
                _revealPeek = true;
                _isPeeking = true;
                yield return new WaitForSeconds(0.45f);
            }

            Vector3 departureStart = agent.nextPosition;
            LeaveShelter(PlayerTarget, door);
            _ignoreSightUntil = Time.time + 8f;
            for (float elapsed = 0f; elapsed < NightRevealDialogueSeconds + 2f; elapsed += Time.deltaTime)
            {
                if (elapsed >= NightRevealDialogueSeconds - 0.45f && (agent.nextPosition - departureStart).sqrMagnitude >= 49f) break;
                yield return null;
            }

            _isPeeking = false;
            bool keepHiding = _revealPeek;
            if (keepHiding) yield return new WaitForSeconds(0.35f);
            _revealPeek = false;
            ReleaseHidingSpot();
            if (keepHiding) HoldHidingSpot(door);
        }

        private bool TryBuildRevealEscape(Vector3 hall, out ClassroomHidingDoor door, out Vector3[] route)
        {
            door = null;
            route = null;
            float bestScore = float.PositiveInfinity;
            Vector3 preferredRoom = _revealRoomPosition ?? nightRevealFallbackFloor;
            var path = new NavMeshPath();
            foreach (var candidate in _classroomDoors)
            {
                Vector3 outside = candidate.Center - candidate.Inward * Mathf.Max(2f, candidate.LeafWidth + _playerBody.radius);
                outside.y = hall.y;
                if (!NavMesh.SamplePosition(outside, out var sample, 2f, HuntFilter) ||
                    Vector3.Dot(sample.position - candidate.Center, candidate.Inward) >= -0.6f ||
                    !NavMesh.CalculatePath(hall, sample.position, HuntFilter, path) ||
                    path.status != NavMeshPathStatus.PathComplete)
                    continue;

                var corners = path.corners;
                float score = Vector3.Distance(candidate.Center, preferredRoom) * 0.6f;
                for (int i = 1; i < corners.Length; i++)
                    score += Vector3.Distance(corners[i - 1], corners[i]);
                if (score >= bestScore) continue;
                bestScore = score;
                route = corners;
                door = candidate;
            }

            return door != null && route != null && route.Length > 0;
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

                Vector3 outside = door.Center - door.Inward * Mathf.Max(2f, door.LeafWidth + _playerBody.radius);
                yield return RunRevealLeg(outside, true);
                yield return door.Swing(true, 0.3f);
                Vector3 inside = door.Center + door.Inward * Mathf.Max(1.1f, _playerBody.radius + 0.55f);
                yield return RunRevealLeg(inside, false);
                yield return door.Swing(false, 0.3f);
            }
            finally
            {
                if (eyes != null) eyes.localPosition = eyeHome;
                door.CloseImmediately();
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
            if (_revealEscapeDoor != null) _revealEscapeDoor.CloseImmediately();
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
