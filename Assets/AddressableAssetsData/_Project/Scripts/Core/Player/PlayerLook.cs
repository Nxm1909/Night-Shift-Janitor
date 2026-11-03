using System;
using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Handles First-Person camera look (Pitch) and character body rotation (Yaw).
    /// </summary>
    public class PlayerLook : MonoBehaviour
    {
        public const float MinimumSensitivityMultiplier = 0.01f;
        public const float MaximumSensitivityMultiplier = 10f;
        public static PlayerLook Instance { get; private set; }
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

        [Header("Pushing Cart Configs")]
        private bool _isUsingCart;
        [Tooltip("Mouse Sensitivity X reduction by percentage when pushing cart")]
        [SerializeField] private float mouseSensXPushingRatio = 0.1f;
        [SerializeField] private float minYawAngle = -60f;
        [SerializeField] private float maxYawAngle = 60f;

        [Header("Cursor Settings")]
        [SerializeField] private bool lockCursorOnStart = true;

        private float _cameraPitch = 0f;
        private float _authoredSensitivityX;
        private float _authoredSensitivityY;
        private float _sensitivityMultiplier = 1f;

        public Transform PlayerCamera => playerCamera;
        public float SensitivityMultiplier => _sensitivityMultiplier;
        public float CameraPitch => _cameraPitch;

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
            _cameraPitch = Mathf.Clamp(pitch > 180f ? pitch - 360f : pitch, minPitchAngle, maxPitchAngle);
            if (playerCamera != null)
                playerCamera.localRotation = Quaternion.Euler(_cameraPitch, 0f, 0f);
        }

        private void Awake()
        {
            Instance = this;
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

        public void ProcessLook(Vector2 lookInput)
        {
            if (lookInput == Vector2.zero) return;

            float mouseX = lookInput.x * mouseSensitivityX ;
            float mouseY = lookInput.y * mouseSensitivityY ;

            if(_isUsingCart == true)
            {
                mouseX *= mouseSensXPushingRatio;
            }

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

