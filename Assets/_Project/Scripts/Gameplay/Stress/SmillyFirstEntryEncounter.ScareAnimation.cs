using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class SmillyFirstEntryEncounter
    {
        private enum ScareVariant { Ceiling, Behind, FrontRush }

        [Header("Smilly Scare Motion")]
        [SerializeField, Min(0.1f)] private float rushSeconds = 0.3f;
        [SerializeField, Min(1f)] private float rushStartDistance = 4.8f;
        [SerializeField, Min(0.1f)] private float grabTurnSeconds = 0.28f;
        [SerializeField, Range(30f, 70f)] private float scareFieldOfView = 48f;
        [Header("Smilly 3D Rush Footsteps")]
        [SerializeField] private AudioClip rushFootstepSfx;
        [SerializeField, Range(0.5f, 3f)] private float rushFootstepPitch = 1.65f;
        [SerializeField, Min(1f), Tooltip("Footstep hits per second, independent of pitch.")]
        private float rushStepsPerSecond = 13f;
        [SerializeField, Range(0f, 1f)] private float rushFootstepVolume = 0.85f;

        private float _scareDistance = ScareFaceDistance;
        private bool _ceilingScare;
        private bool _scarePoseActive;
        private float _originalFov;
        private float _originalNearClip;
        private Quaternion _originalViewRotation;
        private Quaternion _originalBodyRotation;
        private Animator _scareAnimator;
        private bool _animatorWasEnabled;
        private ScareArm _leftScareArm, _rightScareArm;
        private AudioSource _rushAudio;
        private AudioSource _entryAudio;
        private AudioClip _analysedFootstep;
        private float _footstepAttackTime;

        private void PlayEntryNoise()
        {
            if (entrySfx == null) return;
            if (_entryAudio == null)
            {
                var sound = new GameObject("Smilly classroom can noise");
                sound.transform.SetParent(transform, false);
                _entryAudio = sound.AddComponent<AudioSource>();
                _entryAudio.playOnAwake = false;
                _entryAudio.spatialBlend = 1f;
                _entryAudio.minDistance = 2f;
                _entryAudio.maxDistance = 25f;
                _entryAudio.dopplerLevel = 0f;
                _entryAudio.outputAudioMixerGroup = sfxSource.outputAudioMixerGroup;
            }
            _entryAudio.transform.position = smilly.transform.position;
            _entryAudio.clip = entrySfx;
            _entryAudio.volume = _sfxVolume;
            _entryAudio.Play();
        }

        private IEnumerator PlayScareApproach()
        {
            var variant = (ScareVariant)Random.Range(0, 3);
            Transform view = classroomCamera.transform;
            Transform body = classroomPlayer.transform;
            _playerLook?.SetScriptedView(true);
            _originalFov = classroomCamera.fieldOfView;
            _originalNearClip = classroomCamera.nearClipPlane;
            classroomCamera.nearClipPlane = Mathf.Min(_originalNearClip, 0.03f);
            _originalViewRotation = view.localRotation;
            _originalBodyRotation = body.rotation;
            _scarePoseActive = true;
            _ceilingScare = variant == ScareVariant.Ceiling;
            _scareAnimator = smilly.GetComponentInChildren<Animator>(true);
            _animatorWasEnabled = _scareAnimator != null && _scareAnimator.enabled;
            if (_scareAnimator != null) _scareAnimator.enabled = false;
            _leftScareArm = new ScareArm(smilly.transform, ".L");
            _rightScareArm = new ScareArm(smilly.transform, ".R");
            smilly.SetActive(true);
            BeginScareLighting();
            PrepareRushAudio();
            float nextStep = 0f;

            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.01f) forward = body.forward;
            Vector3 attackDirection = variant == ScareVariant.Behind ? -forward : forward;
            if (_ceilingScare) attackDirection = (Vector3.up * 0.97f + forward * 0.24f).normalized;
            Quaternion bodyEnd = Quaternion.LookRotation(variant == ScareVariant.Behind ? -forward : forward);
            Quaternion viewEnd = Quaternion.Euler(_ceilingScare ? -76f : 0f, 0f, 0f);
            float seconds = variant == ScareVariant.FrontRush ? Mathf.Max(0.1f, rushSeconds) : Mathf.Max(0.1f, grabTurnSeconds);
            // Show the hands taking hold before the forced turn. The front attack crosses the
            // entire screen in a fraction of a second rather than using locomotion/navigation.
            if (variant != ScareVariant.FrontRush)
            {
                PlaceScareFace(view.position + attackDirection * (ScareFaceDistance + 0.3f), attackDirection);
                for (float t = 0f; t < 0.16f; t += Time.deltaTime)
                {
                    PoseScareHands(t / 0.16f);
                    TickRushSteps(ref nextStep);
                    yield return null;
                }
            }
            for (float elapsed = 0f; elapsed < seconds; elapsed += Time.deltaTime)
            {
                float t = Mathf.Clamp01(elapsed / seconds);
                float pull = t * t;
                body.rotation = Quaternion.Slerp(_originalBodyRotation, bodyEnd, Mathf.SmoothStep(0f, 1f, t));
                view.localRotation = Quaternion.Slerp(_originalViewRotation, viewEnd, Mathf.SmoothStep(0f, 1f, t));
                classroomCamera.fieldOfView = Mathf.Lerp(_originalFov, scareFieldOfView, pull);
                if (variant == ScareVariant.FrontRush)
                {
                    _scareDistance = Mathf.Lerp(Mathf.Max(1f, rushStartDistance), ScareFaceDistance, pull);
                    FrameScareFace();
                }
                else PlaceScareFace(view.position + attackDirection * Mathf.Lerp(ScareFaceDistance + 0.3f, ScareFaceDistance, pull), attackDirection);
                PoseScareHands(Mathf.Clamp01(t * 3f));
                TickRushSteps(ref nextStep);
                yield return null;
            }
            body.rotation = bodyEnd;
            view.localRotation = viewEnd;
            classroomCamera.fieldOfView = scareFieldOfView;
            _scareDistance = ScareFaceDistance;
            _showingScare = true;
            FrameScareFace();
            PoseScareHands(1f);
            if (_rushAudio != null) _rushAudio.Stop();
        }

        private void PlaceScareFace(Vector3 face, Vector3 direction)
        {
            smilly.transform.localScale = _smillyHomeScale * scareFramingScale;
            smilly.transform.rotation = Quaternion.LookRotation(-direction,
                _ceilingScare ? -Vector3.ProjectOnPlane(Vector3.up, direction).normalized : Vector3.up);
            smilly.transform.position += face - SmillyFacePosition;
            if (_rushAudio != null) _rushAudio.transform.position = face;
            UpdateScareLighting();
        }

        private void PrepareRushAudio()
        {
            if (_rushAudio == null)
            {
                var sound = new GameObject("Smilly moving rush footsteps");
                sound.transform.SetParent(transform, false);
                _rushAudio = sound.AddComponent<AudioSource>();
                _rushAudio.playOnAwake = false;
                _rushAudio.spatialBlend = 1f;
                _rushAudio.rolloffMode = AudioRolloffMode.Linear;
                _rushAudio.minDistance = 0.5f;
                _rushAudio.maxDistance = 18f;
                _rushAudio.dopplerLevel = 0f;
                _rushAudio.outputAudioMixerGroup = sfxSource.outputAudioMixerGroup;
            }
            _rushAudio.pitch = rushFootstepPitch;
            _rushAudio.volume = rushFootstepVolume;
            _rushAudio.clip = rushFootstepSfx;
            if (rushFootstepSfx != null && _analysedFootstep != rushFootstepSfx)
            {
                _analysedFootstep = rushFootstepSfx;
                _footstepAttackTime = 0f;
                // Retrigger the actual step transient, skipping any leading silence in the
                // imported recording so a fast cadence cannot repeatedly restart silence.
                rushFootstepSfx.LoadAudioData();
                var samples = new float[rushFootstepSfx.samples * rushFootstepSfx.channels];
                if (rushFootstepSfx.GetData(samples, 0))
                {
                    float peak = 0f;
                    foreach (float sample in samples) peak = Mathf.Max(peak, Mathf.Abs(sample));
                    for (int i = 0; i < samples.Length && peak > 0f; i++)
                        if (Mathf.Abs(samples[i]) >= peak * 0.12f)
                        {
                            _footstepAttackTime = Mathf.Max(0f, (float)i / rushFootstepSfx.channels / rushFootstepSfx.frequency - 0.008f);
                            break;
                        }
                }
            }
        }

        private void TickRushSteps(ref float nextStep)
        {
            nextStep -= Time.deltaTime;
            if (nextStep > 0f || _rushAudio == null || rushFootstepSfx == null) return;
            // Retrigger the attack of the same footstep clip; cadence and pitch are independent.
            _rushAudio.Play();
            _rushAudio.time = _footstepAttackTime;
            nextStep = 1f / Mathf.Max(1f, rushStepsPerSecond);
        }

        private void PoseScareHands(float weight)
        {
            Transform view = classroomCamera.transform;
            // A facing character's anatomical left is screen-right. Keep its arms on their
            // own sides throughout the rear turn too, instead of assuming the final camera yaw.
            float leftSide = _leftScareArm?.ScreenSide(view, SmillyFacePosition) ?? 1f;
            _leftScareArm?.Reach(view.position + view.right * (0.75f * leftSide) + view.forward * 0.4f - view.up * 0.17f, weight);
            _rightScareArm?.Reach(view.position - view.right * (0.75f * leftSide) + view.forward * 0.4f - view.up * 0.17f, weight);
        }

        private void RestoreScarePose()
        {
            if (_rushAudio != null) _rushAudio.Stop();
            if (!_scarePoseActive) return;
            _scarePoseActive = false;
            _showingScare = false;
            _leftScareArm?.Restore();
            _rightScareArm?.Restore();
            if (_scareAnimator != null) _scareAnimator.enabled = _animatorWasEnabled;
            if (classroomCamera != null)
            {
                classroomCamera.fieldOfView = _originalFov;
                classroomCamera.nearClipPlane = _originalNearClip;
                classroomCamera.transform.localRotation = _originalViewRotation;
            }
            if (classroomPlayer != null) classroomPlayer.transform.rotation = _originalBodyRotation;
            _playerLook?.SetScriptedView(false);
            _ceilingScare = false;
            _scareDistance = ScareFaceDistance;
        }

        private sealed class ScareArm
        {
            private readonly Transform _upper, _lower, _hand;
            private readonly Quaternion _upperRest, _lowerRest, _handRest;
            public ScareArm(Transform root, string side)
            {
                foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name == "Arm" + side) _upper = bone;
                    if (bone.name == "Forearm" + side) _lower = bone;
                    if (bone.name == "Hand" + side) _hand = bone;
                }
                if (_upper != null) _upperRest = _upper.localRotation;
                if (_lower != null) _lowerRest = _lower.localRotation;
                if (_hand != null) _handRest = _hand.localRotation;
            }
            public void Restore()
            {
                if (_upper != null) _upper.localRotation = _upperRest;
                if (_lower != null) _lower.localRotation = _lowerRest;
                if (_hand != null) _hand.localRotation = _handRest;
            }
            public float ScreenSide(Transform view, Vector3 face)
            {
                // Use the rig's actual shoulder placement; this also handles the inverted rig.
                return _upper != null && Vector3.Dot(_upper.position - face, view.right) < 0f ? -1f : 1f;
            }
            public void Reach(Vector3 target, float weight)
            {
                Restore();
                if (_upper == null || _lower == null || _hand == null) return;
                for (int i = 0; i < 6; i++) { Aim(_lower, target); Aim(_upper, target); }
                _upper.localRotation = Quaternion.Slerp(_upperRest, _upper.localRotation, weight);
                _lower.localRotation = Quaternion.Slerp(_lowerRest, _lower.localRotation, weight);
            }
            private void Aim(Transform joint, Vector3 target)
            {
                Vector3 reach = _hand.position - joint.position;
                Vector3 delta = target - joint.position;
                if (reach.sqrMagnitude > 0.00001f && delta.sqrMagnitude > 0.00001f)
                    joint.rotation = Quaternion.FromToRotation(reach, delta) * joint.rotation;
            }
        }
    }
}
