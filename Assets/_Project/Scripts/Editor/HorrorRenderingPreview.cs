using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Rendering;

namespace NightShiftJanitor.EditorTools
{
    public static class HorrorRenderingPreview
    {
        // A/B captures use the same camera without editing or saving its scene.
        public static object CaptureComparison()
        {
            Camera camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("No Main Camera.");
            var features = HorrorRenderingSetup.RendererPaths
                .SelectMany(p => AssetDatabase.LoadAssetAtPath<UniversalRendererData>(p).rendererFeatures)
                .Where(f => f is HorrorFogRendererFeature || f is HorrorStyleRendererFeature).ToArray();
            bool[] active = features.Select(f => f.isActive).ToArray();
            string output = Path.GetFullPath("learning/rendering-2026-10-08");
            Directory.CreateDirectory(output);
            var files = new List<string>();
            try
            {
                foreach (var size in new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080), new Vector2Int(1920, 820) })
                {
                    foreach (bool enabled in new[] { false, true })
                    {
                        foreach (var feature in features) feature.SetActive(enabled);
                        string path = Path.Combine(output, (enabled ? "after" : "before") + "-" + size.x + "x" + size.y + ".png");
                        Capture(camera, size.x, size.y, path);
                        files.Add(path);
                    }
                }
            }
            finally
            {
                for (int i = 0; i < features.Length; i++) features[i].SetActive(active[i]);
            }
            return files.ToArray();
        }

        public static string Capture(Camera camera, int width, int height, string path)
        {
            RenderTexture oldTarget = camera.targetTexture;
            RenderTexture oldActive = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                target.Create();
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                pixels.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, pixels.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
