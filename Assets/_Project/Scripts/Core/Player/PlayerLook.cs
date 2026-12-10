using System;
using UnityEngine;
using System.Collections;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Handles First-Person camera look (Pitch) and character body rotation (Yaw).
    /// </summary>
    [DefaultExecutionOrder(20)]
    public class PlayerLook : MonoBehaviour
    {
        public const float MinimumSensitivityMultiplier = 0.01f;
        public const float MaximumSensitivityMultiplier = 10f;
        public static PlayerLook Instance { get; private set; }
        [Header("References")]
        [Tooltip("The camera transform to rotate vertically. If not assigned, will attempt to find Main Camera or child Camera.")]
        [SerializeField] private Transform playerCamera;
        [SerializeField] private Transform firstPersonBody;

        [Header("Sensitivity & Control")]
        [SerializeField] private float mouseSensitivityX = 15f;
        [SerializeField] private float mouseSensitivityY = 15f;
        [SerializeField, Range(0.02f, 0.05f)] private float lookSmoothTime = 0.035f;
        [SerializeField] private bool invertY = false;

        [Header("Pitch Constraints")]
        [SerializeField] private float minPitchAngle = -65f;
        [SerializeField] private float maxPitchAngle = 70f;
        [Tooltip("While a cutscene steers the body, the head may only turn this far left/right of it (a real neck turns ~70-80°).")]
        [SerializeField, Range(0f, 180f)] private float freeLookYawLimit = 90f;
        [Tooltip("While a cutscene walks the player after someone, the view eases back onto them this long after the mouse stops.")]
        [SerializeField, Min(0f)] private float followRecenterDelay = 1.2f;
        [SerializeField, Range(.05f, 1f)] private float followSmoothTime = .3f;

        [Header("Camera FOV")]
        [SerializeField, Range(60f, 65f)] private float baseFov = 62f;

        [Header("Pushing Cart Configs")]
        private bool _isUsingCart;
        [Tooltip("Mouse Sensitivity X reduction by percentage when pushing cart")]
        [SerializeField] private float mouseSensXPushingRatio = 0.1f;
        [SerializeField] private float minYawAngle = -60f;
        [SerializeField] private float maxYawAngle = 60f;

        [Header("Cursor Settings")]
        [SerializeField] private bool lockCursorOnStart = true;

        [Header("Camera Motion")]
        [SerializeField, Range(0f, 1f)] private float locomotionMotion = 1f;

        [Header("Head Tracking")]
        [SerializeField] private bool followHeadBone = true;
        [SerializeField] private Vector3 headEyeOffset = new Vector3(0f, 0.08f, 0.08f);

        private float _cameraPitch = 0f;
        private Vector2 _smoothedLookInput;
        private Vector2 _lookInputVelocity;
        private Transform _cameraHolder;
        private Transform _headBone;
        private Animation.PlayerAnimationPresenter _animationPresenter;
        private Quaternion _restHeadRotation;
        private Quaternion _holderRestRotation;
        private float _bodyActionPitch;
        private float _authoredSensitivityX;
        private float _authoredSensitivityY;
        private float _sensitivityMultiplier = 1f;
        private Coroutine _focusRoutine;
        private bool _focusIsInterruptible;
        private bool _scriptedView;
        private bool _scriptedFreeLook;
        private float _freeLookYaw;
        private float _freeLookHeading;
        private Transform _followTarget;
        private float _lastLookInputTime = float.NegativeInfinity;
        private float _followYawVelocity, _followPitchVelocity;
        private Vector3 _standingEyeLocalPosition;
        private Vector3 _freeLookRestCameraLocalPosition;
        private bool _freeLookBodyWasVisible;
        private PlayerMovement _movement;
        private PlayerController _controller;
        private float _stepPhase;
        private float _stepWeight;
        private float _sprintMotion;
        private float _previousVerticalSpeed;
        private bool _wasGrounded;
        private float _landingOffset;
        private float _landingVelocity;
        private Vector3 _baseCameraPosition;
        private Vector3 _animatedCameraPosition;
        private Quaternion _baseCameraRotation;
        private Quaternion _animatedCameraRotation;
        private bool _cameraMotionApplied;

        public Transform PlayerCamera => playerCamera;
        /// <summary>The humanoid Animator of the first-person body (null without one).</summary>
        public Animator BodyAnimator { get; private set; }
        public bool IsFocusing => _focusRoutine != null;
        public float SensitivityMultiplier => _sensitivityMultiplier;
        public float CameraPitch => _cameraPitch;
        internal float StepBob { get; private set; }
        internal float StepSway { get; private set; }
        internal float SprintMotion => _sprintMotion;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSingleton() => Instance = null;

        public void SetSensitivityMultiplier(float multiplier)
        {
            _sensitivityMultiplier = float.IsNaN(multiplier) || float.IsInfinity(multiplier)
                ? 1f : Mathf.Clamp(multiplier, MinimumSensitivityMultiplier, MaximumSensitivityMultiplier);
            mouseSensitivityX = _authoredSensitivityX * _sensitivityMultiplier;
            mouseSensitivityY = _authoredSensitivityY * _sensitivityMultiplier;
        }

        public void RestoreCameraPitch(float pitch)
        {
            ClearCameraMotion();
            _cameraPitch = Mathf.Clamp(pitch > 180f ? pitch - 360f : pitch, minPitchAngle, maxPitchAngle);
            if (playerCamera != null)
                playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
        }

        private void Awake()
        {
            Instance = this;
            _movement = GetComponent<PlayerMovement>();
            _controller = GetComponent<PlayerController>();
            _authoredSensitivityX = mouseSensitivityX;
            _authoredSensitivityY = mouseSensitivityY;
            if (playerCamera == null)
            {
                if (Camera.main != null && Camera.main.transform.IsChildOf(transform))
                {
                    playerCamera = Camera.main.transform;
                }
                else
                {
                    Camera childCam = GetComponentInChildren<Camera>();
                    if (childCam != null)
                    {
                        playerCamera = childCam.transform;
                    }
                }
            }
            int bodyLayer = LayerMask.NameToLayer("FirstPersonBody");
            if (firstPersonBody != null && firstPersonBody.GetComponent<ProceduralCharacterBody>() == null && bodyLayer >= 0 && playerCamera != null &&
                playerCamera.TryGetComponent(out Camera view))
            {
                foreach (var renderer in firstPersonBody.GetComponentsInChildren<Renderer>(true))
                {
                    string partName = renderer.gameObject.name;
                    bool isHeadPart = partName.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      partName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isHeadPart)
                    {
                        renderer.gameObject.layer = bodyLayer;
                        AddShadowTwin(renderer);
                    }
                }
                view.cullingMask &= ~(1 << bodyLayer);
                view.fieldOfView = baseFov;
            }

            _cameraHolder = playerCamera != null && playerCamera.parent != transform ? playerCamera.parent : null;
            if(playerCamera)_standingEyeLocalPosition=transform.InverseTransformPoint(playerCamera.position);
            if (firstPersonBody != null)
            {
                Animator bodyAnimator = firstPersonBody.GetComponentInChildren<Animator>(true);
                if (bodyAnimator != null && bodyAnimator.isHuman)
                {
                    _headBone = bodyAnimator.GetBoneTransform(HumanBodyBones.Head);
                    BodyAnimator = bodyAnimator;
                }
            }
            _animationPresenter = GetComponent<Animation.PlayerAnimationPresenter>();
            if (_headBone) _restHeadRotation = Quaternion.Inverse(transform.rotation) * _headBone.rotation;
            if (_cameraHolder) _holderRestRotation = _cameraHolder.localRotation;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            PushableCart.PushingStateChanged += OnPushingStateChanged;
            OnPushingStateChanged(PushableCart.Active != null);
        }

        private void OnDisable()
        {
            if(_scriptedFreeLook)SetScriptedFreeLook(false);
            ClearCameraMotion();
            if (_cameraHolder) _cameraHolder.localRotation = _holderRestRotation;
            _bodyActionPitch = 0f;
            PushableCart.PushingStateChanged -= OnPushingStateChanged;
        }

        private void OnPushingStateChanged(bool isPushing) => _isUsingCart = isPushing;

        private void Start()
        {
            SetSensitivityMultiplier(PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity", 1f));
            if (lockCursorOnStart && !PlayerInputs.MenuEntryRequested)
            {
                SetCursorState(true);
            }

            if (playerCamera != null)
            {
                _cameraPitch = playerCamera.localEulerAngles.x;
                if (_cameraPitch > 180f) _cameraPitch -= 360f;

            }
        }

        public float GetLookYawDelta(float inputX) => inputX * mouseSensitivityX;

        public void ProcessLook(Vector2 lookInput)
        {
            ClearCameraMotion();
            _smoothedLookInput = Vector2.SmoothDamp(_smoothedLookInput, lookInput, ref _lookInputVelocity, lookSmoothTime);
            if (lookInput == Vector2.zero && _smoothedLookInput.sqrMagnitude < 0.000001f)
            {
                _smoothedLookInput = Vector2.zero;
                _lookInputVelocity = Vector2.zero;
                return;
            }
            if (_focusRoutine != null)
            {
                if (!_focusIsInterruptible) return;
                StopCoroutine(_focusRoutine);
                _focusRoutine = null;
            }

            float mouseX = GetLookYawDelta(_smoothedLookInput.x);
            float mouseY = _smoothedLookInput.y * mouseSensitivityY ;

            if(_isUsingCart && !_scriptedFreeLook)
            {
                mouseX *= mouseSensXPushingRatio;
            }

            // Settings > Controls can invert the mouse on top of the authored default.
            if (invertY != GameSettings.InvertY)
            {
                _cameraPitch += mouseY;
            }
            else
            {
                _cameraPitch -= mouseY;
            }

            _cameraPitch = Mathf.Clamp(_cameraPitch, minPitchAngle, maxPitchAngle);
            if (_scriptedFreeLook)
            {
                _lastLookInputTime = Time.unscaledTime;
                _followYawVelocity = _followPitchVelocity = 0f;
                _freeLookYaw = _freeLookHeading + Mathf.Clamp(Mathf.DeltaAngle(_freeLookHeading,_freeLookYaw)+mouseX,-freeLookYawLimit,freeLookYawLimit);
                ApplyScriptedFreeLook();
                return;
            }
            if (playerCamera != null)
            {
                playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
            }

            transform.Rotate(Vector3.up * mouseX);
        }

        public void FocusOn(Transform target, float duration = 0.5f)
        {
            if (target == null) return;
            FocusOn(target.position, duration);
        }

        public void FocusOn(Vector3 targetPoint, float duration = 0.5f)
        {
            FocusOn(targetPoint, duration, interruptible: false);
        }

        public void FocusOn(Vector3 targetPoint, float duration, bool interruptible, Action onComplete = null)
        {
            if (playerCamera == null || _scriptedView || _scriptedFreeLook ||
                (targetPoint - playerCamera.position).sqrMagnitude < 0.0001f)
            {
                onComplete?.Invoke();
                return;
            }
            CancelFocus();
            _focusIsInterruptible = interruptible;
            _focusRoutine = StartCoroutine(FocusRoutine(targetPoint, Mathf.Max(0f, duration), onComplete));
        }

        public void CancelFocus()
        {
            if (_focusRoutine == null) return;
            StopCoroutine(_focusRoutine);
            _focusRoutine = null;
        }

        public void SetScriptedView(bool active)
        {
            ClearCameraMotion();
            _scriptedView = active;
            if (active) CancelFocus();
        }

        // Keep the view independent of route/body steering while a cinematic moves the player.
        // Looking around must not steer the equipment cart off the guard's route.
        public void SetScriptedFreeLook(bool active)
        {
            if (_scriptedFreeLook == active || playerCamera == null) return;
            ClearCameraMotion();
            CancelFocus();
            int bodyLayer = LayerMask.NameToLayer("FirstPersonBody");
            if (bodyLayer >= 0 && playerCamera.TryGetComponent(out Camera view))
            {
                int mask = 1 << bodyLayer;
                if (active)
                {
                    _freeLookBodyWasVisible = (view.cullingMask & mask) != 0;
                    view.cullingMask &= ~mask;
                }
                else if (_freeLookBodyWasVisible) view.cullingMask |= mask;
            }
            _followTarget = null;
            _followYawVelocity = _followPitchVelocity = 0f;
            if (active)
            {
                _freeLookRestCameraLocalPosition=playerCamera.localPosition;
                _freeLookHeading=transform.eulerAngles.y;
                _freeLookYaw=_freeLookHeading;
                _cameraPitch=0f;
                _smoothedLookInput=Vector2.zero;_lookInputVelocity=Vector2.zero;
            }
            else
            {
                transform.rotation = Quaternion.Euler(0f, _freeLookYaw, 0f);
                playerCamera.localPosition=_freeLookRestCameraLocalPosition;
                playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
            }
            _scriptedFreeLook = active;
        }

        private void ApplyScriptedFreeLook()
        {
            if (playerCamera != null)
            {
                // Match the normal animated eye socket instead of the prefab's
                // pre-animation pose, which can sit behind the character's neck.
                if(followHeadBone&&_headBone&&_cameraHolder)
                {
                    _cameraHolder.position=_headBone.position+transform.TransformVector(headEyeOffset);
                    playerCamera.position=_cameraHolder.TransformPoint(_freeLookRestCameraLocalPosition);
                }
                else playerCamera.position=transform.TransformPoint(_standingEyeLocalPosition);
                playerCamera.rotation = Quaternion.Euler(_cameraPitch, _freeLookYaw, 0f);
            }
        }

        /// <summary>
        /// While free-looking in a cutscene, keep the view on this transform (eye level on the person being followed):
        /// it eases there smoothly and, after the player looks around, drifts back once the mouse rests.
        /// Cleared when the scripted free look ends.
        /// </summary>
        public void SetScriptedLookTarget(Transform target) => _followTarget = target;

        private void FollowScriptedTarget()
        {
            if (_followTarget == null || playerCamera == null || Time.deltaTime <= 0f ||
                Time.unscaledTime - _lastLookInputTime < followRecenterDelay) return;
            Vector3 to = _followTarget.position - playerCamera.position;
            float across = new Vector2(to.x, to.z).magnitude;
            if (across < .1f) return;
            float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(-Mathf.Atan2(to.y, across) * Mathf.Rad2Deg, minPitchAngle, maxPitchAngle);
            _freeLookYaw = Mathf.SmoothDampAngle(_freeLookYaw, yaw, ref _followYawVelocity, followSmoothTime);
            _cameraPitch = Mathf.SmoothDamp(_cameraPitch, pitch, ref _followPitchVelocity, followSmoothTime);
            _freeLookYaw = _freeLookHeading + Mathf.Clamp(Mathf.DeltaAngle(_freeLookHeading, _freeLookYaw), -freeLookYawLimit, freeLookYawLimit);
        }

        public void SetScriptedLookHeading(Vector3 direction)
        {
            if(!_scriptedFreeLook||Vector3.ProjectOnPlane(direction,Vector3.up).sqrMagnitude<.001f)return;
            _freeLookHeading=Mathf.Atan2(direction.x,direction.z)*Mathf.Rad2Deg;
            _freeLookYaw=_freeLookHeading+Mathf.Clamp(Mathf.DeltaAngle(_freeLookHeading,_freeLookYaw),-freeLookYawLimit,freeLookYawLimit);
        }

        private void LateUpdate()
        {
            if (followHeadBone && _headBone != null && _cameraHolder != null && !_scriptedView && !_scriptedFreeLook && !IsFocusing)
            {
                _cameraHolder.position = _headBone.position + transform.TransformVector(headEyeOffset);
            }

            ClearCameraMotion();
            if (_cameraHolder && _headBone)
            {
                float targetBend = 0f;
                if (!_scriptedView && !_scriptedFreeLook && !IsFocusing && _animationPresenter && _animationPresenter.IsBodyActionActive)
                {
                    Quaternion delta = Quaternion.Inverse(_restHeadRotation) * Quaternion.Inverse(transform.rotation) * _headBone.rotation;
                    targetBend = Mathf.Clamp(Mathf.DeltaAngle(0f, delta.eulerAngles.x), -25f, 55f);
                }
                _bodyActionPitch = Mathf.Lerp(_bodyActionPitch, targetBend, 1f - Mathf.Exp(-12f * Time.deltaTime));
                _cameraHolder.localRotation = _holderRestRotation * Quaternion.Euler(_bodyActionPitch, 0f, 0f);
            }
            if (_scriptedFreeLook) { FollowScriptedTarget(); ApplyScriptedFreeLook(); return; }
            if (playerCamera == null || _movement == null) return;

            bool grounded = _movement.IsGrounded;
            Vector3 velocity = transform.InverseTransformDirection(_movement.CurrentVelocity);
            bool controlsUnavailable = _controller != null && (!_controller.isActiveAndEnabled || _controller.HasScriptedControls);
            if (locomotionMotion <= 0f || !GameSettings.CameraBob || _scriptedView || IsFocusing || controlsUnavailable)
            {
                _stepWeight = 0f;
                _sprintMotion = 0f;
                _landingOffset = 0f;
                _landingVelocity = 0f;
                _wasGrounded = grounded;
                _previousVerticalSpeed = 0f;
                StepBob = 0f;
                StepSway = 0f;
                return;
            }

            float deltaTime = Time.deltaTime;
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            float sprintBlend = _movement.IsSprinting ? Mathf.InverseLerp(3.5f, 7f, speed) : 0f;
            float movementWeight = Mathf.InverseLerp(0.2f, 3.5f, speed);
            float motionResponse = 1f - Mathf.Exp(-8f * deltaTime);
            _sprintMotion = Mathf.Lerp(_sprintMotion, grounded ? sprintBlend : 0f, 1f - Mathf.Exp(-5f * deltaTime));
            float targetWeight = grounded ? movementWeight * Mathf.Lerp(0.45f, 0.52f, _sprintMotion) : 0f;
            _stepWeight = Mathf.Lerp(_stepWeight, targetWeight, motionResponse);
            if (targetWeight > 0f)
            {
                float walkCadence = Mathf.Lerp(0.8f, 1.35f, movementWeight);
                float stepsPerSecond = Mathf.Lerp(walkCadence, 3.55f, _sprintMotion);
                _stepPhase = Mathf.Repeat(_stepPhase + stepsPerSecond * deltaTime, 2f);
            }

            if (grounded && !_wasGrounded && _previousVerticalSpeed < -2f)
                _landingOffset = -Mathf.Min(0.045f, -_previousVerticalSpeed * 0.004f);

            _wasGrounded = grounded;
            _previousVerticalSpeed = velocity.y;
            _landingOffset = Mathf.SmoothDamp(_landingOffset, 0f, ref _landingVelocity, 0.085f, Mathf.Infinity, deltaTime);

            float step = _stepPhase * Mathf.PI;
            float weight = _stepWeight * locomotionMotion;
            float verticalBob = Mathf.Sin(step * 2f);
            StepBob = verticalBob * weight;
            StepSway = Mathf.Sin(step) * weight;
            float strafe = Mathf.Clamp(velocity.x / 4f, -1f, 1f) * weight;

            _baseCameraPosition = playerCamera.localPosition;
            _baseCameraRotation = playerCamera.localRotation;
            _animatedCameraPosition = _baseCameraPosition + Vector3.up * (StepBob * 0.024f + _landingOffset * locomotionMotion);
            float pitch = StepBob * Mathf.Lerp(0.32f, 0.2f, _sprintMotion);
            float yaw = StepSway * Mathf.Lerp(0.4f, 0.28f, _sprintMotion);
            float roll = StepSway * Mathf.Lerp(0.48f, 0.36f, _sprintMotion) - strafe * 0.35f;
            _animatedCameraRotation = _baseCameraRotation * Quaternion.Euler(pitch, yaw, roll);
            playerCamera.SetLocalPositionAndRotation(_animatedCameraPosition, _animatedCameraRotation);
            _cameraMotionApplied = true;
        }

        private void ClearCameraMotion()
        {
            if (!_cameraMotionApplied || playerCamera == null) return;

            // Camera collision and scripted sequences can supply their own pose.
            if (playerCamera.localPosition == _animatedCameraPosition)
                playerCamera.localPosition = _baseCameraPosition;
            if (playerCamera.localRotation == _animatedCameraRotation)
                playerCamera.localRotation = _baseCameraRotation;
            _cameraMotionApplied = false;
        }

        private IEnumerator FocusRoutine(Vector3 targetPoint, float duration, Action onComplete)
        {
            ClearCameraMotion();
            Vector3 direction = targetPoint - playerCamera.position;
            Quaternion startBody = transform.rotation;
            float startPitch = _cameraPitch;
            Quaternion targetBody = Quaternion.Euler(0f, Quaternion.LookRotation(new Vector3(direction.x, 0f, direction.z)).eulerAngles.y, 0f);
            float targetPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg, minPitchAngle, maxPitchAngle);
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = duration <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
                transform.rotation = Quaternion.Slerp(startBody, targetBody, t);
                _cameraPitch = Mathf.Lerp(startPitch, targetPitch, t);
                playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
                yield return null;
            }
            transform.rotation = targetBody;
            _cameraPitch = targetPitch;
            playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
            _focusRoutine = null;
            onComplete?.Invoke();
        }

        public void SetCursorState(bool isLocked)
        {
            if (isLocked && MobilePlatform.IsMobile) isLocked = false;   // touch: no cursor to capture
            Cursor.lockState = isLocked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !isLocked;
        }
            /// <summary>
        /// The head and hair sit on a layer the first-person camera skips (the eye is inside them), and in URP what
        /// the camera skips casts no shadow: the player's shadow had no head. A shadows-only twin on a visible layer
        /// puts the head back into the shadow without ever drawing it in front of the eye.
        /// </summary>
        private static void AddShadowTwin(Renderer source)
        {
            if (source == null || source.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off) return;
            var twin = new GameObject(source.name + " (shadow)");
            twin.layer = 0;   // Default: drawn by the camera, so its shadow is cast
            twin.transform.SetParent(source.transform, false);
            Renderer copy;
            if (source is SkinnedMeshRenderer skin)
            {
                var skinned = twin.AddComponent<SkinnedMeshRenderer>();
                skinned.sharedMesh = skin.sharedMesh; skinned.bones = skin.bones; skinned.rootBone = skin.rootBone;
                skinned.localBounds = skin.localBounds; skinned.updateWhenOffscreen = true;
                copy = skinned;
            }
            else if (source.TryGetComponent(out MeshFilter filter))
            {
                twin.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                copy = twin.AddComponent<MeshRenderer>();
            }
            else { Destroy(twin); return; }
            copy.sharedMaterials = source.sharedMaterials;
            copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            copy.receiveShadows = false;
        }
    }
}
