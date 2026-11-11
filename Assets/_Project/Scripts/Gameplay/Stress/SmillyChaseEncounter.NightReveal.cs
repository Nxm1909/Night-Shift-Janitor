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
        [SerializeField] private AudioClip nightRevealAmbient;
        [SerializeField] private AbnormalArea nightRevealHallway;
        [SerializeField] private Vector3 nightRevealFallbackFloor = new(-561.9f, 2.82f, -92.28f);

        private const float NightRevealDialogueDelay = 5f;
        private const float NightRevealLeadIn = 15f;
        private const float RevealRunSpeed = 7.5f;
        private AudioSource _nightRevealAudio;
        private Coroutine _nightRevealRoutine;
        private ClassroomHidingDoor _revealEscapeDoor;
        private Vector3? _revealRoomPosition;
        private float _nightRevealElapsed;
        private bool _nightRevealCameraActive;
        private bool _nightRevealPlayerCameraWasEnabled;
        private bool _nightRevealSeen;

        private bool HasSeenNightReveal => _nightRevealSeen || Run?.theThingIntroductionComplete == true;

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
            _nightRevealAudio.clip = nightRevealAmbient;
            _nightRevealAudio.loop = true;
            _nightRevealAudio.Play();
        }

        private void UpdateNightReveal()
        {
            if (_nightRevealElapsed < NightRevealLeadIn)
            {
                float previous = _nightRevealElapsed;
                _nightRevealElapsed += Time.deltaTime;
                if (previous < NightRevealDialogueDelay && _nightRevealElapsed >= NightRevealDialogueDelay)
                {
                    PlayerDialogueUI.ShowForSeconds(5f,
                        GameLocalization.Pair("Tiếng gì thế?", "What was that sound?"),
                        GameLocalization.Pair("Tốt nhất là nên ra khỏi đây.", "I'd better get out of here."));
                }
                if (_nightRevealElapsed < NightRevealLeadIn) return;
            }

            Vector3 target = PlayerTarget;
            if (_doorTransit != null || _hidingDoor != null || nightRevealHallway == null ||
                !nightRevealHallway.Contains(target) || !huntArea.Contains(target) || IsSheltered(target))
                return;

            if (!NavMesh.SamplePosition(target, out var hall, 2.5f, HuntFilter) ||
                !agent.CalculatePath(hall.position, _huntPath) || _huntPath.status != NavMeshPathStatus.PathComplete)
                return;

            Vector3[] hallRoute = _huntPath.corners;
            if (!TryBuildRevealEscape(hall.position, out var door, out var escapeRoute)) return;

            _phase = ChasePhase.Revealing;
            _nightRevealRoutine = StartCoroutine(PlayNightReveal(hall.position, hallRoute, door, escapeRoute));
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
            yield return new WaitForSeconds(0.45f);

            agent.isStopped = false;
            SetHuntDestination(hall);
            float routeLength = 0f;
            for (int i = 1; i < hallRoute.Length; i++)
                routeLength += Vector3.Distance(hallRoute[i - 1], hallRoute[i]);
            float approachSpeed = Mathf.Max(chaseSpeed, routeLength / 9f);
            for (float elapsed = 0f; elapsed < 14f; elapsed += Time.deltaTime)
            {
                Vector3 offset = Vector3.ProjectOnPlane(PlayerTarget - agent.nextPosition, Vector3.up);
                if (elapsed >= 1.15f && CanSeePlayer(PlayerTarget)) break;
                float speed = offset.sqrMagnitude < 625f ? patrolSpeed : approachSpeed;
                UpdateNightHunterMotion(false, speed);
                yield return null;
            }

            if (source != null && scream != null) source.PlayOneShot(scream);
            look?.CancelFocus();
            look?.RestoreCameraPitch(0f);
            yield return RunBackToClassroom(door, escapeRoute);

            Vector3 departureStart = agent.nextPosition;
            LeaveShelter(PlayerTarget, door);
            _ignoreSightUntil = Time.time + 8f;
            for (float elapsed = 0f; elapsed < 7f && (agent.nextPosition - departureStart).sqrMagnitude < 49f;
                 elapsed += Time.deltaTime)
                yield return null;

            _nightRevealSeen = true;
            if (Run is RunSaveData run) run.theThingIntroductionComplete = true;
            _nightRevealRoutine = null;
            player.UnlockScriptedControls(this);
            PlayerDialogueUI.ShowForSeconds(5f,
                GameLocalization.Pair("CÁI QUÁI GÌ THẾ HẢ? CÁI NÀY ĐÂU CÓ TRONG HỒ SƠ CÔNG VIỆC!",
                    "WHAT THE HELL WAS THAT? THIS WASN'T IN THE JOB DESCRIPTION!"),
                GameLocalization.Pair("Tôi cần phải ra khỏi đây.", "I need to get out of here."));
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
                Vector3 inside = door.Center + door.Inward * Mathf.Max(1.7f, _playerBody.radius + 0.8f);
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
                    UpdateNightHunterMotion(true);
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
            if (_nightRevealAudio != null) _nightRevealAudio.Stop();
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
