using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Handles First-Person movement physics, sprinting, jumping, and gravity using CharacterController.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerMovement : MonoBehaviour
    {
        [Header("Movement Speeds")]
        [SerializeField] private float walkSpeed = 4f;
        [SerializeField] private float sprintSpeed = 7f;
        [SerializeField] private float acceleration = 10f;

        [Header("Crouching")]
        [Tooltip("Capsule height while crouched; its bottom stays on the floor.")]
        [SerializeField, Min(.5f)] private float crouchHeight = 2.0f;
        [SerializeField, Range(.1f, 1f)] private float crouchSpeedMultiplier = .45f;
        [Tooltip("Seconds to go down or stand back up.")]
        [SerializeField, Min(.01f)] private float crouchTransitionSeconds = .22f;

        [Header("Jumping & Gravity")]
        [SerializeField] private float jumpHeight = 1.2f;
        [SerializeField] private float gravity = -19.62f;

        private CharacterController _characterController;
        private Vector3 _velocity;
        private Vector3 _currentMoveVelocity;
        private float _externalSpeedMultiplier = 1f;
        private float _stamina = 1f;
        private bool _exhausted;
        private bool _isUsingCart;
        public float StaminaNormalized => _stamina;
        public bool IsSprinting { get; private set; }
        /// <summary>Crouched, or still going down; false as soon as the player starts to stand back up.</summary>
        public bool IsCrouching { get; private set; }
        private float _standHeight;
        private Vector3 _standCenter;
        private float _crouchBlend;
        private readonly Collider[] _headroomHits = new Collider[16];

        public void TickStamina(bool sprintRequested, bool moving, float seconds)
        {
            seconds = Mathf.Max(0f, seconds);
            if (!sprintRequested) _exhausted = false;
            IsSprinting = sprintRequested && !_isUsingCart && !IsCrouching && moving && !_exhausted && _stamina > 0f;
            _stamina = Mathf.Clamp01(_stamina + seconds * (IsSprinting ? -1f / 15f : 1f / 30f));
            if (_stamina <= 0f) _exhausted = true;
        }

        public bool IsGrounded => _characterController != null && _characterController.isGrounded;
        private Vector3 _restoredVelocity, _restoredAtPosition;
        private bool _hasRestoredVelocity;
        public Vector3 CurrentVelocity => !this ? Vector3.zero :
            _hasRestoredVelocity && transform.position == _restoredAtPosition
                ? _restoredVelocity : _characterController != null ? _characterController.velocity : Vector3.zero;
        public float ExternalSpeedMultiplier => _externalSpeedMultiplier;

        public void RestoreVelocity(Vector3 velocity)
        {
            if (!this) return;
            _restoredVelocity = velocity;
            _restoredAtPosition = transform.position;
            _hasRestoredVelocity = true;
            _currentMoveVelocity = new Vector3(velocity.x, 0f, velocity.z);
            _velocity.y = velocity.y;
        }

        private void Awake()
        {
            _characterController = GetComponent<CharacterController>();
            _standHeight = _characterController.height;
            _standCenter = _characterController.center;
        }

        /// <summary>C: crouch, or stand up again when there is room above. Not while pushing the cart (both hands on it).</summary>
        public void ToggleCrouch()
        {
            if (IsCrouching) TryStand();
            else if (!_isUsingCart && _characterController != null && _characterController.isGrounded) IsCrouching = true;
        }

        /// <summary>Stands up unless something is right above the head (a desk the player crawled under).</summary>
        public bool TryStand()
        {
            if (!IsCrouching) return true;
            if (!HasHeadroom()) return false;
            IsCrouching = false;
            return true;
        }

        /// <summary>Cutscenes and teleports: standing pose and capsule at once, whatever is above.</summary>
        public void ForceStand()
        {
            IsCrouching = false;
            _crouchBlend = 0f;
            ApplyCrouchCapsule();
        }

        private bool HasHeadroom()
        {
            if (_characterController == null) return true;
            float radius = _characterController.radius * .95f;
            float bottom = _standCenter.y - _standHeight * .5f;
            Vector3 low = transform.TransformPoint(new Vector3(_standCenter.x, bottom + _characterController.height - radius, _standCenter.z));
            Vector3 high = transform.TransformPoint(new Vector3(_standCenter.x, bottom + _standHeight - radius, _standCenter.z));
            int count = Physics.OverlapCapsuleNonAlloc(low, high, radius, _headroomHits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = _headroomHits[i];
                if (hit == null || hit.transform.IsChildOf(transform)) continue;
                if (hit.attachedRigidbody != null && !hit.attachedRigidbody.isKinematic) continue;   // loose props get pushed
                if (PushableCart.Active != null && hit.transform.IsChildOf(PushableCart.Active.transform)) continue;
                return false;
            }
            return true;
        }

        private void UpdateCrouch(float deltaTime)
        {
            float target = IsCrouching ? 1f : 0f;
            if (Mathf.Approximately(_crouchBlend, target)) return;
            float next = Mathf.MoveTowards(_crouchBlend, target, deltaTime / crouchTransitionSeconds);
            // Rising into a ceiling that appeared mid-way (a closing elevator door): stay down.
            if (next < _crouchBlend && !HasHeadroom()) { IsCrouching = true; return; }
            _crouchBlend = next;
            ApplyCrouchCapsule();
        }

        private void ApplyCrouchCapsule()
        {
            if (_characterController == null || _standHeight <= 0f) return;
            float eased = Mathf.SmoothStep(0f, 1f, _crouchBlend);
            float height = Mathf.Lerp(_standHeight, Mathf.Min(crouchHeight, _standHeight), eased);
            float bottom = _standCenter.y - _standHeight * .5f;
            _characterController.height = height;
            _characterController.center = new Vector3(_standCenter.x, bottom + height * .5f, _standCenter.z);
        }

        private void OnEnable()
        {
            PushableCart.PushingStateChanged += OnPushingStateChanged;
            OnPushingStateChanged(PushableCart.Active != null);
        }

        private void OnDisable()
        {
            PushableCart.PushingStateChanged -= OnPushingStateChanged;
        }

        private void OnPushingStateChanged(bool isPushing)
        {
            _isUsingCart = isPushing;
            if (!isPushing) return;
            IsSprinting = false;
            // Pushing needs both hands at the handle, standing.
            if (IsCrouching && !TryStand()) ForceStand();
            _currentMoveVelocity = Vector3.ClampMagnitude(_currentMoveVelocity, walkSpeed * _externalSpeedMultiplier);
        }

        public void ProcessMovement(Vector2 moveInput, bool isSprinting, bool jumpRequested)
        {
            if (_characterController == null) return;

            bool grounded = _characterController.isGrounded;
            if (grounded && _velocity.y < 0)
            {
                _velocity.y = -2f; // Slight downward force to keep grounded on slopes
            }

            UpdateCrouch(Time.deltaTime);

            // Target speed calculation
            TickStamina(isSprinting, moveInput.sqrMagnitude > 0.01f, Time.deltaTime);
            float targetSpeed = (IsSprinting ? sprintSpeed : walkSpeed) * _externalSpeedMultiplier *
                                Mathf.Lerp(1f, crouchSpeedMultiplier, _crouchBlend);

            // Direction calculation relative to player orientation
            Vector3 targetDir = (transform.right * moveInput.x + transform.forward * moveInput.y).normalized;
            Vector3 targetHorizontalVelocity = targetDir * (targetSpeed * moveInput.magnitude);

            // Smooth movement acceleration
            _currentMoveVelocity = Vector3.Lerp(_currentMoveVelocity, targetHorizontalVelocity, acceleration * Time.deltaTime);

            // Jump calculation (from a crouch, Space stands up instead)
            if (jumpRequested && IsCrouching) TryStand();
            else if (jumpRequested && grounded)
            {
                _velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
                NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.PlayerJump);
            }

            // Apply gravity
            _velocity.y += gravity * Time.deltaTime;

            // Combine horizontal move velocity and vertical gravity/jump velocity
            Vector3 finalMove = _currentMoveVelocity + Vector3.up * _velocity.y;

            // Move CharacterController
            CollisionFlags contacts = _characterController.Move(finalMove * Time.deltaTime);
            _hasRestoredVelocity = false;
            if (_velocity.y > 0f && (contacts & CollisionFlags.Above) != 0)
                _velocity.y = 0f;
        }

        public void SetExternalSpeedMultiplier(float multiplier)
        {
            _externalSpeedMultiplier = Mathf.Max(0.01f, multiplier);
        }
    }
}

