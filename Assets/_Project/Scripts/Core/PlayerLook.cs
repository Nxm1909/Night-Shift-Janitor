using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Handles First-Person camera look (Pitch) and character body rotation (Yaw).
    /// </summary>
    public class PlayerLook : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("The camera transform to rotate vertically. If not assigned, will attempt to find Main Camera or child Camera.")]
        [SerializeField] private Transform playerCamera;

        [Header("Sensitivity & Control")]
        [SerializeField] private float mouseSensitivityX = 15f;
        [SerializeField] private float mouseSensitivityY = 15f;
        [SerializeField] private bool invertY = false;

        [Header("Pitch Constraints")]
        [SerializeField] private float minPitchAngle = -85f;
        [SerializeField] private float maxPitchAngle = 85f;

        [Header("Cursor Settings")]
        [SerializeField] private bool lockCursorOnStart = true;

        private float _cameraPitch = 0f;

        public Transform PlayerCamera => playerCamera;

        private void Awake()
        {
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
        }

        private void Start()
        {
            if (lockCursorOnStart)
            {
                SetCursorState(true);
            }

            if (playerCamera != null)
            {
                _cameraPitch = playerCamera.localEulerAngles.x;
                if (_cameraPitch > 180f) _cameraPitch -= 360f;
            }
        }

        public void ProcessLook(Vector2 lookInput)
        {
            if (lookInput == Vector2.zero) return;

            float mouseX = lookInput.x * mouseSensitivityX * Time.deltaTime;
            float mouseY = lookInput.y * mouseSensitivityY * Time.deltaTime;

            if (invertY)
            {
                _cameraPitch += mouseY;
            }
            else
            {
                _cameraPitch -= mouseY;
            }

            _cameraPitch = Mathf.Clamp(_cameraPitch, minPitchAngle, maxPitchAngle);

            if (playerCamera != null)
            {
                playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
            }

            transform.Rotate(Vector3.up * mouseX);
        }

        public void SetCursorState(bool isLocked)
        {
            Cursor.lockState = isLocked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !isLocked;
        }
    }
}

