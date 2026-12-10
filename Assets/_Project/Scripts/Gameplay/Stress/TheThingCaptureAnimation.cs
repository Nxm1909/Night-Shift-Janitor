using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    internal static class TheThingCaptureAnimation
    {
        private const float ReachSeconds = 0.26f;
        private const float PullSeconds = 0.42f;
        private const float FaceSeconds = 0.55f;
        private const float TurnSeconds = 0.34f;
        private const float ThrowSeconds = 0.42f;
        private const float WindUpSeconds = 0.36f;
        private const float StrikeSeconds = 0.18f;

        public static IEnumerator Play(Transform hunter, Animator animator, CharacterController body, Transform camera,
            ClassroomHidingDoor door, AudioClip strikeSfx, float strikeVolume,
            AudioClip grabScreamSfx = null, float grabScreamVolume = 1f)
        {
            using var cinematic = new EncounterCinematic(hunter, NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager>());
            Transform victim = body.transform;
            Vector3 originalPosition = victim.position;
            Vector3 originalHunterPosition = hunter.position;
            Quaternion originalRotation = victim.rotation;
            Quaternion originalHunterRotation = hunter.rotation;
            Quaternion originalView = camera != null ? camera.localRotation : Quaternion.identity;
            bool bodyWasEnabled = body.enabled;
            bool animatorWasEnabled = animator != null && animator.enabled;
            var arm = new CaptureArm(animator);
            float footOffset = victim.position.y - body.bounds.min.y;
            Vector3 eyeOffset = camera != null ? camera.position - victim.position : Vector3.up * 2.4f;
            // Its face, not its chest: the head bone, or high on its body when the rig has none.
            Vector3 Face() => arm.Head != null ? arm.Head.position : hunter.position + Vector3.up * 3.9f;
            Vector3 grabDirection = Vector3.ProjectOnPlane(victim.position - hunter.position, Vector3.up).normalized;
            if (grabDirection.sqrMagnitude < 0.01f) grabDirection = hunter.forward;
            Vector3 pickup = originalPosition;
            if (door != null)
            {
                pickup = door.Center - door.Inward * 1.05f;
                pickup.y = originalPosition.y;
            }
            Vector3 throwDirection = grabDirection;
            if (door != null)
            {
                // Turn into the corridor once the victim has cleared the doorway.
                Vector3 corridor = Vector3.Cross(Vector3.up, door.Inward);
                throwDirection = ClearDistance(pickup, corridor, 3f, hunter, victim) >=
                    ClearDistance(pickup, -corridor, 3f, hunter, victim) ? corridor : -corridor;
            }
            Quaternion grabRotation = Quaternion.LookRotation(grabDirection);
            Quaternion throwRotation = Quaternion.LookRotation(throwDirection);
            float gripRadius = Mathf.Clamp(Vector3.ProjectOnPlane(pickup - hunter.position, Vector3.up).magnitude, 0.85f, 1.25f);
            float liftHeight = door != null ? 0.95f : 1.35f;
            Vector3 lift = pickup + Vector3.up * liftHeight;
            Vector3 heldInFront = hunter.position + throwDirection * gripRadius;
            heldInFront.y = originalPosition.y + 1.35f;
            float throwDistance = ClearDistance(heldInFront - Vector3.up, throwDirection, 1.55f, hunter, victim);
            Vector3 landing = heldInFront + throwDirection * throwDistance;
            landing.y = originalPosition.y - footOffset + 0.28f;
            Vector3 chest = landing + throwDirection * 0.74f + Vector3.up * 0.17f;
            float stepDistance = ClearDistance(hunter.position, throwDirection,
                Mathf.Clamp(throwDistance * 0.75f, 0.35f, 1.1f), hunter, victim);
            Vector3 step = throwDirection * stepDistance;
            Quaternion faceHunter = Quaternion.LookRotation(-throwDirection);
            Quaternion lyingBack = faceHunter * Quaternion.Euler(-82f, 0f, 0f);
            body.enabled = false;
            float shake = 0f;
            if (animator != null) animator.enabled = false;

            bool completed = false;
            try
            {
                for (float time = 0f; time < ReachSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float t = Mathf.SmoothStep(0f, 1f, time / ReachSeconds);
                    hunter.rotation = Quaternion.Slerp(originalHunterRotation, grabRotation, t);
                    AimView(camera, Face(), 12f);
                    arm.Reach(originalPosition + Vector3.up * 1.1f, t, 19f * t, hunter.right);
                    yield return null;
                }
                shake = 1f;   // the grab
                // Yanked up in front of its face: fast, slowing at the end (no lazy linear lift).
                Quaternion faceGrip = Quaternion.LookRotation(-grabDirection);
                Vector3 FaceHold(float distance) => Face() + grabDirection * distance - eyeOffset;
                for (float time = 0f; time < PullSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float x = Mathf.Clamp01(time / PullSeconds), t = 1f - (1f - x) * (1f - x) * (1f - x);
                    Vector3 via = door != null ? Vector3.Lerp(originalPosition, lift, Mathf.Clamp01(t * 1.6f)) : originalPosition;
                    Vector3 position = Vector3.Lerp(via, FaceHold(.95f), door != null ? Mathf.Clamp01(t * 1.6f - .6f) : t);
                    victim.SetPositionAndRotation(position, Quaternion.Slerp(originalRotation, faceGrip, t));
                    AimView(camera, Face(), 22f);
                    shake = Mathf.MoveTowards(shake, .55f, Time.unscaledDeltaTime * 1.5f);
                    Shake(camera, shake);
                    arm.Reach(position + Vector3.up * 1.1f, 1f, Mathf.Lerp(19f, 4f, t), hunter.right);
                    yield return null;
                }
                // Face to face: it holds the player up and pulls closer while they struggle.
                if (grabScreamSfx != null) AudioSource.PlayClipAtPoint(grabScreamSfx, hunter.position, grabScreamVolume);
                lift = FaceHold(.95f);
                for (float time = 0f; time < FaceSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float t = Mathf.SmoothStep(0f, 1f, time / FaceSeconds);
                    Vector3 position = Vector3.Lerp(lift, FaceHold(.72f), t);
                    victim.SetPositionAndRotation(position, faceGrip);
                    AimView(camera, Face(), 30f);
                    Shake(camera, .5f + .25f * Mathf.Sin(time * 31f));
                    arm.Reach(position + Vector3.up * 1.1f, 1f, 4f + 3f * t, hunter.right);
                    yield return null;
                }
                lift = victim.position;
                for (float time = 0f; time < TurnSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float t = Mathf.SmoothStep(0f, 1f, time / TurnSeconds);
                    hunter.rotation = Quaternion.Slerp(grabRotation, throwRotation, t);
                    Vector3 front = hunter.position + hunter.forward * gripRadius;
                    front.y = Mathf.Lerp(lift.y, heldInFront.y, t);
                    Vector3 position = Vector3.Lerp(lift, front, t);
                    victim.SetPositionAndRotation(position, Quaternion.LookRotation(-hunter.forward));
                    AimView(camera, Face(), 16f);
                    Shake(camera, .3f * (1f - t));
                    arm.Reach(position + Vector3.up * 1.1f, 1f, 4f, hunter.right);
                    yield return null;
                }
                hunter.rotation = throwRotation;
                for (float time = 0f; time < ThrowSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float t = Mathf.Clamp01(time / ThrowSeconds);
                    Vector3 position = Vector3.Lerp(heldInFront, landing, t);
                    position.y = Mathf.Lerp(heldInFront.y, landing.y, t * t);
                    victim.SetPositionAndRotation(position, Quaternion.Slerp(faceHunter, lyingBack, t));
                    AimView(camera, Face(), 16f, Mathf.Sin(t * Mathf.PI * 0.75f) * 28f);
                    arm.Reach(Vector3.Lerp(heldInFront + Vector3.up * 1.1f, hunter.position + Vector3.up * 3.25f + throwDirection * 0.4f, t),
                        1f, Mathf.Lerp(4f, 16f, t), hunter.right);
                    yield return null;
                }
                victim.SetPositionAndRotation(landing, lyingBack);
                Shake(camera, 1.4f);   // hitting the floor
                for (float time = 0f; time < WindUpSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float t = Mathf.Clamp01(time / WindUpSeconds);
                    hunter.position = originalHunterPosition + step * Mathf.SmoothStep(0f, 1f, t);
                    Vector3 focus = Face();
                    AimView(camera, focus, 17f, Mathf.Lerp(20f, 5f, t));
                    arm.Reach(focus + Vector3.up * (0.65f * t), 1f, Mathf.Lerp(16f, 8f, t), hunter.right);
                    yield return null;
                }
                hunter.position = originalHunterPosition + step;
                Vector3 watch = Face();
                if (strikeSfx != null) AudioSource.PlayClipAtPoint(strikeSfx, hunter.position, strikeVolume);
                for (float time = 0f; time < StrikeSeconds; time += Time.unscaledDeltaTime * (cinematic.SkipRequested ? 20f : 1f))
                {
                    float t = Mathf.Clamp01(time / StrikeSeconds);
                    arm.Reach(Vector3.Lerp(watch + Vector3.up * 0.65f, chest, t), 1f,
                        Mathf.Lerp(8f, 48f, t), hunter.right);
                    AimView(camera, Vector3.Lerp(watch, chest, t * 0.3f), 24f, 5f + t * 13f);
                    yield return null;
                }
                arm.Reach(chest, 1f, 48f, hunter.right);
                Shake(camera, 2.2f);   // the blow; the screen cuts to black right after
                yield return new WaitForSecondsRealtime(0.25f);
                completed = true;
            }
            finally
            {
                if (!completed)
                {
                    victim.SetPositionAndRotation(originalPosition, originalRotation);
                    hunter.SetPositionAndRotation(originalHunterPosition, originalHunterRotation);
                    if (camera != null) camera.localRotation = originalView;
                    body.enabled = bodyWasEnabled;
                    arm.Restore();
                    if (animator != null) animator.enabled = animatorWasEnabled;
                }
            }
        }

        private static float ClearDistance(Vector3 start, Vector3 direction, float distance,
            Transform hunter, Transform victim)
        {
            foreach (RaycastHit hit in Physics.SphereCastAll(start + Vector3.up * 0.5f, 0.24f, direction,
                         distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(victim) || hit.transform.IsChildOf(hunter)) continue;
                distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance - 0.3f));
            }
            return distance;
        }

        /// <summary>A jolt on top of the aimed view: random rotation of <paramref name="amount"/> × a few degrees.</summary>
        private static void Shake(Transform view, float amount)
        {
            if (view == null || amount <= 0f) return;
            view.rotation *= Quaternion.Euler(Random.Range(-3f, 3f) * amount, Random.Range(-3f, 3f) * amount,
                Random.Range(-4f, 4f) * amount);
        }

        private static void AimView(Transform view, Vector3 focus, float speed, float roll = 0f)
        {
            if (view == null || (focus - view.position).sqrMagnitude < 0.01f) return;
            Quaternion rotation = Quaternion.LookRotation(focus - view.position, Vector3.up) *
                Quaternion.AngleAxis(roll, Vector3.forward);
            view.rotation = Quaternion.Slerp(view.rotation, rotation, 1f - Mathf.Exp(-speed * Time.unscaledDeltaTime));
        }

        // The Thing uses a Generic rig. Pose its arm chain in world space to follow the player root.
        private sealed class CaptureArm
        {
            private readonly Transform _shoulder;
            private readonly Transform _elbow;
            private readonly Transform _wrist;
            private readonly Transform _torso;
            private readonly Transform _hips;
            public Transform Head { get; }
            private readonly Quaternion _shoulderRest;
            private readonly Quaternion _elbowRest;
            private readonly Quaternion _wristRest;
            private readonly Quaternion _torsoRest;
            private readonly Quaternion _hipsRest;
            private readonly Vector3 _hipsPosition;

            public CaptureArm(Animator animator)
            {
                if (animator == null) return;
                foreach (Transform bone in animator.GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name == "Bone.013") _shoulder = bone;
                    if (bone.name == "Bone.014") _elbow = bone;
                    if (bone.name == "Bone.015") _wrist = bone;
                    if (bone.name == "Bone") _torso = bone;
                    if (bone.name == "Bone.005") _hips = bone;
                    if (bone.name == "Bone.004") Head = bone;
                }
                if (_torso != null) _torsoRest = _torso.localRotation;
                if (_hips != null)
                {
                    _hipsRest = _hips.localRotation;
                    _hipsPosition = _hips.localPosition;
                }
                if (_shoulder == null || _elbow == null || _wrist == null) return;
                _shoulderRest = _shoulder.localRotation;
                _elbowRest = _elbow.localRotation;
                _wristRest = _wrist.localRotation;
            }

            public void Restore()
            {
                if (_torso != null) _torso.localRotation = _torsoRest;
                if (_hips != null) _hips.SetLocalPositionAndRotation(_hipsPosition, _hipsRest);
                if (_shoulder == null || _elbow == null || _wrist == null) return;
                _shoulder.localRotation = _shoulderRest;
                _elbow.localRotation = _elbowRest;
                _wrist.localRotation = _wristRest;
            }

            public void Reach(Vector3 target, float weight, float bend, Vector3 right)
            {
                Restore();
                if (_torso != null && _hips != null)
                {
                    Vector3 planted = _hips.position;
                    Quaternion hipsRotation = _hips.rotation;
                    _torso.rotation = Quaternion.AngleAxis(bend, right) * _torso.rotation;
                    _hips.SetPositionAndRotation(planted, hipsRotation);
                }
                if (_shoulder == null || _elbow == null || _wrist == null) return;
                for (int iteration = 0; iteration < 5; iteration++)
                {
                    AimJoint(_elbow, target);
                    AimJoint(_shoulder, target);
                }
                _shoulder.localRotation = Quaternion.Slerp(_shoulderRest, _shoulder.localRotation, weight);
                _elbow.localRotation = Quaternion.Slerp(_elbowRest, _elbow.localRotation, weight);
            }

            private void AimJoint(Transform joint, Vector3 target)
            {
                Vector3 handTip = _wrist.position + (_wrist.position - _elbow.position) * 1.05f;
                Vector3 reach = handTip - joint.position;
                Vector3 desired = target - joint.position;
                if (reach.sqrMagnitude < 0.001f || desired.sqrMagnitude < 0.001f) return;
                joint.rotation = Quaternion.FromToRotation(reach, desired) * joint.rotation;
            }
        }
    }
}
