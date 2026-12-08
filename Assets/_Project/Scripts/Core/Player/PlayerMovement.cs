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

        public void TickStamina(bool sprintRequested, bool moving, float seconds)
        {
            seconds = Mathf.Max(0f, seconds);
            if (!sprintRequested) _exhausted = false;
            IsSprinting = sprintRequested && !_isUsingCart && moving && !_exhausted && _stamina > 0f;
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

            // Target speed calculation
            TickStamina(isSprinting, moveInput.sqrMagnitude > 0.01f, Time.deltaTime);
            float targetSpeed = (IsSprinting ? sprintSpeed : walkSpeed) * _externalSpeedMultiplier;

            // Direction calculation relative to player orientation
            Vector3 targetDir = (transform.right * moveInput.x + transform.forward * moveInput.y).normalized;
            Vector3 targetHorizontalVelocity = targetDir * (targetSpeed * moveInput.magnitude);

            // Smooth movement acceleration
            _currentMoveVelocity = Vector3.Lerp(_currentMoveVelocity, targetHorizontalVelocity, acceleration * Time.deltaTime);

            // Jump calculation
            if (jumpRequested && grounded)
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

