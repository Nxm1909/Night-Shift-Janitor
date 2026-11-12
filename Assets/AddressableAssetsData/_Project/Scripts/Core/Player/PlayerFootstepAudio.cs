using UnityEngine;

namespace NightShiftJanitor.Core
{
    [RequireComponent(typeof(PlayerController))]
    [RequireComponent(typeof(PlayerMovement))]
    [RequireComponent(typeof(PlayerInputs))]
    public sealed class PlayerFootstepAudio : MonoBehaviour
    {
        [SerializeField] private AudioSource footstepSource;
        [SerializeField, Min(0f)] private float minimumMoveSpeed = 0.15f;

        private PlayerController _playerController;
        private PlayerMovement _movement;
        private PlayerInputs _inputs;
        private float _walkPitch;

        public bool IsPlayingSprint => isActiveAndEnabled && footstepSource != null &&
            footstepSource.isPlaying && _movement.IsSprinting;

        private void Awake()
        {
            _playerController = GetComponent<PlayerController>();
            _movement = GetComponent<PlayerMovement>();
            _inputs = GetComponent<PlayerInputs>();

            if (footstepSource == null)
            {
                Debug.LogError("[PlayerFootstepAudio] Assign a dedicated AudioSource for footsteps.", this);
                enabled = false;
                return;
            }

            footstepSource.playOnAwake = false;
            _walkPitch = footstepSource.pitch;
            footstepSource.loop = true;
            footstepSource.spatialBlend = 0f;
            footstepSource.Stop();
        }

        private void Update()
        {
            Vector3 velocity = _movement.CurrentVelocity;
            float horizontalSpeed = new Vector2(velocity.x, velocity.z).magnitude;
            bool shouldPlay = Time.timeScale > 0f && _playerController.isActiveAndEnabled &&
                              _movement.IsGrounded && _inputs.MoveInput.sqrMagnitude > 0.01f &&
                              horizontalSpeed > minimumMoveSpeed && footstepSource.clip != null;

            if (shouldPlay)
            {
                footstepSource.pitch = _walkPitch * (_movement.IsSprinting ? 2f : 1f);
                if (!footstepSource.isPlaying) footstepSource.Play();
            }
            else if (footstepSource.isPlaying)
            {
                footstepSource.Stop();
            }
        }

        private void OnDisable()
        {
            if (footstepSource != null) footstepSource.Stop();
        }
    }
}
