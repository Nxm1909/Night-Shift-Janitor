using UnityEngine;
using NightShiftJanitor.Core;

namespace NightShiftJanitor.Gameplay.Items
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(40)]
    public sealed class FlashlightHeldVisual : MonoBehaviour
    {
        [SerializeField] private Light flashlight;
        [SerializeField] private bool startsOn;
        [SerializeField] private LayerMask aimMask = Physics.DefaultRaycastLayers;
        [SerializeField, Min(0.1f)] private float closeDimmingDistance = 4f;
        [SerializeField, Min(0.01f)] private float wallClearance = 0.85f;
        [SerializeField, Min(0f)] private float maxRetraction = 0.42f;
        [SerializeField, Range(0f, 1f)] private float swayAmount = 1f;
        [SerializeField, Min(0.01f)] private float aimFollowTime = 0.11f;
        [SerializeField, Min(0f)] private float beamStepSway = 1.4f;
        [SerializeField] private bool emitFromFlashlightForward = false;
        [Tooltip("Raise/lower the holding arm with the view pitch so the flashlight itself points where the player looks.")]
        [SerializeField] private bool aimArmWithView = true;
        [SerializeField, Range(0f, 90f)] private float maxArmPitch = 80f;
        [Tooltip("How far the beam may leave the flashlight's own axis while it tracks the crosshair.")]
        [SerializeField, Range(0f, 45f)] private float maxBeamDeviation = 8f;

        // The follow lag is soft-limited to 5-6 degrees; past ~2.5x that the shown sway no longer changes.
        private const float MaxHeldLag = 15f;

        public bool IsOn { get; private set; }
        public Light BeamLight => flashlight;
        /// <summary>Beam intensity before close-range dimming.</summary>
        public float FullBeamIntensity => _fullBeamIntensity;

        private Camera _aimCamera;
        private float _fullBeamIntensity;
        private PlayerLook _playerLook;
        private Vector3 _restPosition;
        private Vector3 _restLensPosition;
        private Quaternion _restLensRotation;
        private Quaternion _followRotation;
        private bool _hasFollowRotation;
        private Quaternion _beamRotation;
        private bool _hasBeamRotation;
        private Vector2 _filteredStep;
        private Vector2 _heldStep;
        private float _retraction;
        private float _retractionVelocity;
        private bool _beamSuppressed;
        private Quaternion _beamInHeldSpace;
        private Transform _holdingArm;
        private Transform _holdingForearm;
        private Transform _holdingHand;
        private bool _holdingRight;
        private NightShiftJanitor.Core.Animation.PlayerAnimationPresenter _animationPresenter;
        private readonly System.Collections.Generic.List<SkinnedMeshRenderer> _armSkinsWithFreshBounds = new();
        private float _armAimPitch;
        private bool _hasArmAimPitch;

        private void Awake()
        {
            flashlight ??= GetComponentInChildren<Light>(true);
            _fullBeamIntensity = flashlight != null ? flashlight.intensity : 0f;
            if (flashlight != null)
            {
                _restLensPosition = flashlight.transform.localPosition;
                _restLensRotation = flashlight.transform.localRotation;
                _beamInHeldSpace = Quaternion.LookRotation(transform.InverseTransformDirection(flashlight.transform.forward),
                    transform.InverseTransformDirection(flashlight.transform.up));
            }
            _playerLook = GetComponentInParent<PlayerLook>();
            Animator body = GetComponentInParent<Animator>();
            if (body != null && body.isHuman)
            {
                Transform rightArm = body.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform leftArm = body.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                bool right = rightArm != null && transform.IsChildOf(rightArm);
                bool left = !right && leftArm != null && transform.IsChildOf(leftArm);
                if (right || left)
                {
                    _holdingArm = right ? rightArm : leftArm;
                    _holdingRight = right;
                    _holdingForearm = body.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
                    _holdingHand = body.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
                    KeepArmSkinsVisible(body);
                }
            }
            _animationPresenter = _playerLook != null
                ? _playerLook.GetComponent<NightShiftJanitor.Core.Animation.PlayerAnimationPresenter>() : null;
            _restPosition = transform.localPosition;
            if (flashlight != null && flashlight.type != LightType.Spot)
            {
                Debug.LogWarning($"{name} expects a Spot Light for its forward beam.", this);
            }

            SetLit(startsOn);
        }

        private void LateUpdate()
        {
            if (flashlight == null)
            {
                return;
            }

            if (_aimCamera == null)
            {
                Transform playerCamera = _playerLook != null ? _playerLook.PlayerCamera : null;
                _aimCamera = playerCamera != null ? playerCamera.GetComponent<Camera>() : Camera.main;
            }
            if (_aimCamera == null)
            {
                return;
            }

            float range = flashlight.range;
            Ray crosshairRay = _aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            if (_playerLook != null && transform.parent != null)
            {
                AimHoldingArm();
                UpdateHeldMotion(crosshairRay);
                KeepLensInFrontOfWall(crosshairRay.origin);
            }

            if (!IsOn) return;

            Transform lens = flashlight.transform;
            float deltaTime = Time.deltaTime;
            bool firstFrame = !_hasBeamRotation;

            if (emitFromFlashlightForward)
            {
                lens.localRotation = _restLensRotation;
                _hasBeamRotation = true;
            }
            else
            {
                Vector3 target = crosshairRay.GetPoint(range);
                if (Physics.Raycast(crosshairRay, out RaycastHit aimHit, range, aimMask,
                    QueryTriggerInteraction.Ignore))
                {
                    target = aimHit.point;
                }

                Vector3 direction = target - lens.position;
                if (direction.sqrMagnitude <= 0.0001f) direction = crosshairRay.direction;

                // Filter the emitted rotation in world space so a change in hit depth cannot snap the beam.
                Quaternion lensAxis = LensRestRotation();
                Quaternion targetRotation = Quaternion.LookRotation(direction, _aimCamera.transform.up);
                _beamRotation = firstFrame ? targetRotation : Quaternion.Slerp(_beamRotation, targetRotation,
                    1f - Mathf.Exp(-deltaTime / aimFollowTime));
                // Bound the filter itself: a lag far past what can be shown would hold the beam pinned at the limit
                // after a fast turn and then let it go all at once.
                _beamRotation = Quaternion.RotateTowards(lensAxis, _beamRotation, maxBeamDeviation * 2f);
                _hasBeamRotation = true;
                Quaternion emittedRotation = _beamRotation;
                if (_playerLook != null)
                {
                    // Keep the light moving with the hand independently of aim smoothing.
                    emittedRotation *= Quaternion.Euler(_heldStep.x * beamStepSway,
                        _heldStep.y * beamStepSway * 0.55f, 0f);
                }
                // The beam may only fine-tune toward the crosshair; it never leaves the flashlight's own axis. The limit
                // is soft, so the delayed beam eases into it instead of sticking to it.
                lens.rotation = SwayMath.SoftLimitAround(lensAxis, emittedRotation, maxBeamDeviation);
            }

            // Dim against the surface the emitted light is actually sweeping over.
            bool hasSurface = Physics.Raycast(lens.position, lens.forward, out RaycastHit beamHit,
                closeDimmingDistance, aimMask, QueryTriggerInteraction.Ignore);
            float distanceRatio = hasSurface ? Mathf.Clamp01(beamHit.distance / closeDimmingDistance) : 1f;
            float intensity = _fullBeamIntensity * distanceRatio * distanceRatio;
            float brightnessTime = intensity < flashlight.intensity ? 0.025f : 0.1f;
            flashlight.intensity = firstFrame ? intensity : Mathf.Lerp(flashlight.intensity, intensity,
                1f - Mathf.Exp(-deltaTime / brightnessTime));
        }

        private void UpdateHeldMotion(Ray viewRay)
        {
            Transform view = _aimCamera.transform;
            float targetRetraction = 0f;
            if (Physics.Raycast(viewRay, out RaycastHit wall, wallClearance, aimMask, QueryTriggerInteraction.Ignore))
                targetRetraction = Mathf.Min(maxRetraction, wallClearance - wall.distance);

            float deltaTime = Time.deltaTime;
            Vector2 stepMotion = new Vector2(_playerLook.StepBob, _playerLook.StepSway);
            _filteredStep = Vector2.Lerp(_filteredStep, stepMotion, 1f - Mathf.Exp(-deltaTime / 0.085f));
            Vector2 runningStep = new Vector2(_filteredStep.x * 0.48f, _filteredStep.y * 0.75f);
            _heldStep = Vector2.Lerp(stepMotion, runningStep, _playerLook.SprintMotion);

            float response = targetRetraction > _retraction ? 0.055f : 0.13f;
            _retraction = Mathf.SmoothDamp(_retraction, targetRetraction, ref _retractionVelocity, response, Mathf.Infinity, deltaTime);

            if (!_hasFollowRotation)
            {
                _followRotation = view.rotation;
                _hasFollowRotation = true;
            }

            _followRotation = Quaternion.Slerp(_followRotation, view.rotation, 1f - Mathf.Exp(-deltaTime / aimFollowTime));
            _followRotation = Quaternion.RotateTowards(view.rotation, _followRotation, MaxHeldLag);
            Vector3 lag = (Quaternion.Inverse(view.rotation) * _followRotation).eulerAngles;
            float pitch = SwayMath.SoftLimit(Mathf.DeltaAngle(0f, lag.x), 5f) * swayAmount;
            float yaw = SwayMath.SoftLimit(Mathf.DeltaAngle(0f, lag.y), 6f) * swayAmount;
            float step = _heldStep.x * swayAmount;

            Vector3 offset = view.right * (yaw * 0.002f - step * 0.009f)
                + view.up * (pitch * -0.0015f + step * 0.008f)
                - viewRay.direction * _retraction;
            transform.localPosition = _restPosition + transform.parent.InverseTransformVector(offset);
            transform.rotation = Quaternion.LookRotation(viewRay.direction, view.up) *
                Quaternion.Euler(pitch, yaw + step * 0.75f, -yaw * 0.3f) * Quaternion.Inverse(_beamInHeldSpace);
        }

        private Quaternion LensRestRotation()
        {
            Transform lens = flashlight.transform;
            return lens.parent != null ? lens.parent.rotation * _restLensRotation : _restLensRotation;
        }

        /// <summary>
        /// The hold animation is authored for a level view. After the Animator, follow the smoothed view pitch:
        /// looking down swings the arm at the shoulder; looking up swings the pose around the camera so the hand
        /// keeps its place on screen, then bends the arm (two-bone IK) so it still reaches from the shoulder. It depends only on the view, never on how the
        /// item sits in the hand socket (UpdateHeldMotion points the flashlight itself). Yaw follows the body.
        /// </summary>
        private void AimHoldingArm()
        {
            if (!aimArmWithView || _holdingArm == null || _holdingForearm == null || _holdingHand == null) return;
            if (_animationPresenter != null && _animationPresenter.IsBodyActionActive)
            {
                // Pick-ups and cleaning keep their authored arm motion; afterwards the aim eases back in from level
                // instead of snapping to the view pitch.
                _armAimPitch = 0f;
                _hasArmAimPitch = true;
                return;
            }
            // The hand-sigil drawing hand poses this arm itself: fade the aim out by its weight.
            float scriptedWeight = _holdingRight ? Mathf.Clamp01(ArmPoseOverride.RightArmWeight) : 0f;
            if (scriptedWeight >= 0.999f) return;

            Transform body = _playerLook.transform;
            float viewPitch = PitchOf(_aimCamera.transform.forward, body.up);
            _armAimPitch = _hasArmAimPitch
                ? Mathf.LerpAngle(_armAimPitch, viewPitch, 1f - Mathf.Exp(-Time.deltaTime / aimFollowTime))
                : viewPitch;
            _hasArmAimPitch = true;

            float pitch = Mathf.Clamp(_armAimPitch, -maxArmPitch, maxArmPitch) * (1f - scriptedWeight);
            if (Mathf.Abs(pitch) < 0.01f) return;

            Quaternion swing = Quaternion.AngleAxis(pitch, body.right);
            if (pitch > 0f)
            {
                // Looking down: swinging around the eyes would push the hand into the chest, so pivot at the shoulder.
                _holdingArm.rotation = swing * _holdingArm.rotation;
                return;
            }

            // Looking up: the shoulder sits below the eyes, so a shoulder swing drops the hand off screen.
            // Swing the hand around the eyes instead, then slide it along its own view ray until the arm can
            // reach it: any point on that ray keeps the same place on screen.
            Vector3 pivot = _aimCamera.transform.position;
            Vector3 shoulder = _holdingArm.position;
            float armLength = Vector3.Distance(shoulder, _holdingForearm.position) +
                Vector3.Distance(_holdingForearm.position, _holdingHand.position);
            Vector3 swung = swing * (_holdingHand.position - pivot);
            float distance = swung.magnitude;
            if (distance < 0.0001f || armLength < 0.0001f) return;
            Vector3 ray = swung / distance;
            Vector3 fromShoulder = pivot - shoulder;
            float along = Vector3.Dot(fromShoulder, ray);
            float discriminant = along * along - (fromShoulder.sqrMagnitude - armLength * armLength * 0.94f);
            if (discriminant > 0f) distance = Mathf.Min(distance, -along + Mathf.Sqrt(discriminant));
            Vector3 handTarget = pivot + ray * distance;
            Quaternion handRotation = swing * _holdingHand.rotation;

            SolveTwoBoneArm(handTarget);
            _holdingHand.rotation = handRotation;
        }

        private void SolveTwoBoneArm(Vector3 target)
        {
            Vector3 shoulder = _holdingArm.position;
            float upper = Vector3.Distance(shoulder, _holdingForearm.position);
            float lower = Vector3.Distance(_holdingForearm.position, _holdingHand.position);
            Vector3 toTarget = target - shoulder;
            float reach = toTarget.magnitude;
            if (upper < 0.0001f || lower < 0.0001f || reach < 0.0001f) return;

            Vector3 axis = toTarget / reach;
            reach = Mathf.Clamp(reach, Mathf.Abs(upper - lower) + 0.001f, upper + lower - 0.001f);
            // A fixed "down and outward" elbow keeps the bend from flipping between frames.
            Transform body = _playerLook.transform;
            float side = Vector3.Dot(shoulder - body.position, body.right) >= 0f ? 1f : -1f;
            Vector3 bend = Vector3.ProjectOnPlane(-body.up + body.right * (0.6f * side) - body.forward * 0.2f, axis);
            if (bend.sqrMagnitude < 0.000001f) bend = Vector3.ProjectOnPlane(body.right * side, axis);
            bend.Normalize();

            float cosShoulder = Mathf.Clamp((upper * upper + reach * reach - lower * lower) / (2f * upper * reach), -1f, 1f);
            float sinShoulder = Mathf.Sqrt(1f - cosShoulder * cosShoulder);
            Vector3 elbow = shoulder + (axis * cosShoulder + bend * sinShoulder) * upper;

            _holdingArm.rotation = Quaternion.FromToRotation(_holdingForearm.position - shoulder, elbow - shoulder) *
                _holdingArm.rotation;
            Vector3 elbowNow = _holdingForearm.position;
            Vector3 handGoal = shoulder + axis * reach;
            _holdingForearm.rotation = Quaternion.FromToRotation(_holdingHand.position - elbowNow, handGoal - elbowNow) *
                _holdingForearm.rotation;
        }

        /// <summary>
        /// Skinned bounds follow the authored animation, not the arm aim applied afterwards. Looking up then
        /// leaves the body's bounds below the view and Unity culls the whole arm mesh, so while the flashlight
        /// is held the meshes skinned to this arm recompute their bounds every frame.
        /// </summary>
        private void KeepArmSkinsVisible(Animator body)
        {
            foreach (SkinnedMeshRenderer skin in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (skin.updateWhenOffscreen || skin.bones == null) continue;
                if (System.Array.IndexOf(skin.bones, _holdingHand) < 0 &&
                    System.Array.IndexOf(skin.bones, _holdingForearm) < 0) continue;
                skin.updateWhenOffscreen = true;
                _armSkinsWithFreshBounds.Add(skin);
            }
        }

        // Positive is downward, matching the camera's local X rotation.
        private static float PitchOf(Vector3 direction, Vector3 up) =>
            -Mathf.Asin(Mathf.Clamp(Vector3.Dot(direction.normalized, up), -1f, 1f)) * Mathf.Rad2Deg;

        private void KeepLensInFrontOfWall(Vector3 viewOrigin)
        {
            Transform lens = flashlight.transform;
            if (lens == transform) return;

            lens.localPosition = _restLensPosition;
            Vector3 toLens = lens.position - viewOrigin;
            if (Physics.Raycast(viewOrigin, toLens.normalized, out RaycastHit wall, toLens.magnitude,
                    aimMask, QueryTriggerInteraction.Ignore))
            {
                lens.position = viewOrigin + toLens.normalized * Mathf.Max(0f, wall.distance - 0.08f);
            }
        }

        private void OnDestroy()
        {
            foreach (SkinnedMeshRenderer skin in _armSkinsWithFreshBounds)
                if (skin != null) skin.updateWhenOffscreen = false;
            _armSkinsWithFreshBounds.Clear();
            SetLit(false);
        }

        public void Toggle()
        {
            SetLit(!IsOn);
        }

        public void SetLit(bool value)
        {
            if (IsOn != value) _hasBeamRotation = false;
            IsOn = value;
            RefreshBeam();
        }

        internal void SetBeamSuppressed(bool suppressed)
        {
            _beamSuppressed = suppressed;
            RefreshBeam();
        }

        private void RefreshBeam()
        {
            if (flashlight != null)
            {
                flashlight.enabled = IsOn && !_beamSuppressed;
            }
        }
    }
}
