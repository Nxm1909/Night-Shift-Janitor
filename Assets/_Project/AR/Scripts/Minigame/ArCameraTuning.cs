using System.Text;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#if UNITY_ANDROID || UNITY_EDITOR
using UnityEngine.XR.ARCore;
#endif

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Camera image quality for the AR app.
    /// - <see cref="UseArRenderer"/>: the AR camera draws with AR_Renderer (camera background only). The game's mobile
    ///   renderer also carries the PC horror passes (low virtual resolution, grain, dither, far blur, fog) that were
    ///   drawn over the camera picture and made it softer and darker than the phone's own camera app.
    /// - <see cref="ChooseCameraConfiguration"/>: among ARCore's camera configs, the widest texture (4:3 shows the full
    ///   sensor height, 16:9 crops it) at the highest resolution, 30 fps or more, then a 4:3 CPU image near 1280 px
    ///   wide (hand tracking and QR reading convert it every cycle; 4:3 keeps the hand in frame).
    /// </summary>
    public static class ArCameraTuning
    {
        public const string ArRendererName = "AR_Renderer";

        /// <returns>The renderer index used, or -1 when the active pipeline has no AR renderer (PC quality levels).</returns>
        public static int UseArRenderer(Camera camera)
        {
            if (camera == null || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)) return -1;
            var renderers = pipeline.rendererDataList;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null || renderers[i].name != ArRendererName) continue;
                camera.GetUniversalAdditionalCameraData().SetRenderer(i);
                return i;
            }
            return -1;
        }

        /// <summary>Score of a camera config: wider (lower texture aspect), then sharper (taller texture), then a moderate CPU image.</summary>
        public static float Score(Vector2Int texture, Vector2Int cpuImage, int maxFps)
        {
            if (texture.x <= 0 || texture.y <= 0) return float.MinValue;
            float aspect = texture.x / (float)texture.y;
            float score = -aspect * 1000f;                       // 4:3 (1.33) beats 16:9 (1.78)
            score += Mathf.Min(texture.y, 2160) * 0.1f;           // then the sharper texture
            // CPU image (hand tracking, QR): 4:3 keeps the full sensor height so the hand stays in frame, then near 1280 px wide
            if (cpuImage.x > 0 && cpuImage.y > 0) score -= cpuImage.x / (float)cpuImage.y * 50f;
            score -= Mathf.Abs(Mathf.Min(cpuImage.x, 1920) - 1280) * 0.01f;
            if (maxFps > 0 && maxFps < 30) score -= 100000f;      // never drop under 30 fps
            return score;
        }

        /// <summary>Picks and applies the best ARCore camera configuration. Returns a log of the choices.</summary>
        public static string ChooseCameraConfiguration(ARCameraManager cameraManager, ARSession arSession)
        {
            if (cameraManager == null || cameraManager.subsystem == null) return "no camera subsystem";
            var log = new StringBuilder();
            NativeArray<XRCameraConfiguration> configurations;
            try { configurations = cameraManager.GetConfigurations(Allocator.Temp); }
            catch (System.Exception e) { return "camera configs unavailable: " + e.Message; }
            using (configurations)
            {
                if (configurations.Length == 0) return "no camera configs";
                var current = cameraManager.currentConfiguration;
                int best = -1;
                float bestScore = float.MinValue;
                for (int i = 0; i < configurations.Length; i++)
                {
                    var config = configurations[i];
                    var texture = Vector2Int.zero;
                    var cpu = new Vector2Int(config.width, config.height);
                    int maxFps = config.framerate ?? 0;
#if UNITY_ANDROID || UNITY_EDITOR
                    if (arSession != null && arSession.subsystem is ARCoreSessionSubsystem arcore)
                    {
                        try
                        {
                            var native = config.AsArCameraConfig();
                            var (tw, th) = native.GetTextureDimensions(arcore.session);
                            texture = new Vector2Int(tw, th);
                            maxFps = native.GetFpsRange(arcore.session).maxFps;
                        }
                        catch (System.Exception e) { log.Append($"(texture size unavailable: {e.Message}) "); }
                    }
#endif
                    float score = Score(texture, cpu, maxFps);
                    log.AppendLine($"[AR] camera config {i}: cpu {cpu.x}x{cpu.y}, texture {texture.x}x{texture.y}, " +
                                   $"max {maxFps} fps{(current.HasValue && current.Value == config ? " (current)" : "")}");
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = i;
                    }
                }
                if (best < 0 || bestScore == float.MinValue)
                {
                    log.Append("[AR] camera config kept (texture sizes unknown)");
                    return log.ToString();
                }
                var chosen = configurations[best];
                if (current.HasValue && current.Value == chosen) log.Append($"[AR] camera config {best} already in use");
                else
                {
                    try
                    {
                        cameraManager.currentConfiguration = chosen;
                        log.Append($"[AR] camera config {best} selected");
                    }
                    catch (System.Exception e) { log.Append($"[AR] camera config {best} refused: {e.Message}"); }
                }
            }
            return log.ToString();
        }
    }
}
