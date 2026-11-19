using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using ZXing;
using ZXing.Common;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Reads the QR board shown by the PC game from the AR camera image. Uses the luminance (Y) plane
    /// of ARCore's YUV image directly, decoded with ZXing.Net on a worker thread.
    /// Each decode also reports a <see cref="QrSighting"/> (camera pose and rays to the three finder patterns, from the
    /// CPU-image intrinsics) so the controller can locate the code in 3D (<see cref="QrTriangulator"/>).
    /// </summary>
    public sealed class QrScanner : MonoBehaviour
    {
        [SerializeField] ARCameraManager cameraManager;
        [SerializeField, Min(0.05f)] float interval = 0.25f;

        public event Action<ArQrPayload> Scanned;
        /// <summary>Every decode with a usable camera pose and intrinsics.</summary>
        public event Action<ArQrPayload, QrSighting> Sighted;
        /// <summary>Camera whose pose matches the CPU image (set by the controller).</summary>
        public Transform CameraTransform { get; set; }
        public float Interval { get => interval; set => interval = Mathf.Max(0.05f, value); }
        /// <summary>Last decoded text that was not one of our boards (shown as a hint).</summary>
        public string LastForeignText { get; private set; }

        readonly BarcodeReaderGeneric _reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,   // QR codes decode at any rotation; rotating the image would also move the finder points
            Options = new DecodingOptions { TryHarder = true, PossibleFormats = new[] { BarcodeFormat.QR_CODE } }
        };
        byte[] _luma;
        float _next;
        bool _busy;

        public void SetCameraManager(ARCameraManager manager) => cameraManager = manager;

        void Update()
        {
            if (_busy || Time.unscaledTime < _next || cameraManager == null) return;
            _next = Time.unscaledTime + interval;
            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image)) return;
            // pose and intrinsics of this very frame, for the 3D location of the code
            bool locatable = CameraTransform != null && cameraManager.TryGetIntrinsics(out _intrinsics) &&
                             _intrinsics.focalLength.x > 0f && ARSession.state == ARSessionState.SessionTracking;
            if (locatable)
            {
                _cameraPosition = CameraTransform.position;
                _cameraRotation = CameraTransform.rotation;
            }
            int width, height;
            using (image)
            {
                if (image.planeCount < 1) return;
                var plane = image.GetPlane(0);
                width = image.width;
                height = image.height;
                if (_luma == null || _luma.Length != width * height) _luma = new byte[width * height];
                var data = plane.data;
                if (plane.pixelStride == 1 && plane.rowStride == width)
                    Unity.Collections.NativeArray<byte>.Copy(data, 0, _luma, 0, width * height);
                else
                    for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                            _luma[y * width + x] = data[y * plane.rowStride + x * plane.pixelStride];
            }
            Decode(width, height, locatable);
        }

        XRCameraIntrinsics _intrinsics;
        Vector3 _cameraPosition;
        Quaternion _cameraRotation;

        async void Decode(int width, int height, bool locatable)
        {
            var intrinsics = _intrinsics;
            var position = _cameraPosition;
            var rotation = _cameraRotation;
            _busy = true;
            try
            {
                var luma = _luma;
                var result = await Task.Run(() =>
                    _reader.Decode(new PlanarYUVLuminanceSource(luma, width, height, 0, 0, width, height, false)));
                if (result == null) return;
                if (!ArQrPayload.TryParse(result.Text, out var payload))
                {
                    LastForeignText = result.Text;
                    return;
                }
                Scanned?.Invoke(payload);
                var points = result.ResultPoints;
                if (!locatable || points == null || points.Length < 3 || Sighted == null) return;
                // the intrinsics describe the full-resolution CPU image; scale if the image was smaller
                var scale = new Vector2(width / (float)Mathf.Max(1, intrinsics.resolution.x), height / (float)Mathf.Max(1, intrinsics.resolution.y));
                if (intrinsics.resolution.x <= 0 || intrinsics.resolution.y <= 0) scale = Vector2.one;
                var focal = Vector2.Scale(intrinsics.focalLength, scale);
                var principal = Vector2.Scale(intrinsics.principalPoint, scale);
                var directions = new Vector3[3];
                for (int i = 0; i < 3; i++)
                    directions[i] = QrSighting.RayDirection(new Vector2(points[i].X, points[i].Y), focal, principal, rotation);
                Sighted.Invoke(payload, new QrSighting(position, directions));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AR] QR decode failed: " + e.Message, this);
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
