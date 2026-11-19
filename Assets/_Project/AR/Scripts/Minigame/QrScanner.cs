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
    /// </summary>
    public sealed class QrScanner : MonoBehaviour
    {
        [SerializeField] ARCameraManager cameraManager;
        [SerializeField, Min(0.05f)] float interval = 0.25f;

        public event Action<ArQrPayload> Scanned;
        /// <summary>Last decoded text that was not one of our boards (shown as a hint).</summary>
        public string LastForeignText { get; private set; }

        readonly BarcodeReaderGeneric _reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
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
            Decode(width, height);
        }

        async void Decode(int width, int height)
        {
            _busy = true;
            try
            {
                var luma = _luma;
                var result = await Task.Run(() =>
                    _reader.Decode(new PlanarYUVLuminanceSource(luma, width, height, 0, 0, width, height, false)));
                if (result == null) return;
                if (ArQrPayload.TryParse(result.Text, out var payload)) Scanned?.Invoke(payload);
                else LastForeignText = result.Text;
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
