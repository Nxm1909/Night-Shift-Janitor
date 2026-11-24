using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Rendering;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

public sealed class MirrorPerformanceProbe
{
    [UnityTest]
    public IEnumerator ReflectionKeepsUpdatingWithoutShadowRequests()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        yield return new EnterPlayMode();
        var localization = NightShiftJanitor.Localization.GameLocalization.InitializeAsync();
        while (!localization.IsCompleted) yield return null;
        var mirror = Object.FindAnyObjectByType<PlanarMirror>();
        Assert.That(mirror, Is.Not.Null);
        var surface = mirror.GetComponent<MeshRenderer>();
        var center = surface.bounds.center;
        var probe = new GameObject("Mirror performance camera").AddComponent<Camera>();
        probe.transform.position = center + Vector3.right * 3f;
        probe.transform.LookAt(center);
        var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
        marker.transform.position = center + Vector3.right * 4.2f + Vector3.forward * .85f;
        marker.transform.localScale = Vector3.one * .45f;
        var markerMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.magenta };
        marker.GetComponent<MeshRenderer>().sharedMaterial = markerMaterial;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(PlanarMirror);
        type.GetField("_viewer", flags).SetValue(mirror, probe);
        yield return null;
        yield return null;
        var reflected = (Camera)type.GetField("_reflectionCamera", flags).GetValue(mirror);
        Assert.That(reflected, Is.Not.Null);
        Assert.That(reflected.GetUniversalAdditionalCameraData().renderShadows, Is.False);
        var rt = (RenderTexture)type.GetField("_texture", flags).GetValue(mirror);
        Assert.That(Mathf.Max(rt.width, rt.height), Is.LessThanOrEqualTo(768));

        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var pixels = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        pixels.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = previous;
        Assert.That(pixels.GetPixels32().Any(p => p.r > 180 && p.b > 180 && p.g < 30), Is.True);

        var deadline = type.GetField("_nextReflectionTime", flags);
        var update = type.GetMethod("LateUpdate", flags);
        update.Invoke(mirror, null);
        double firstUpdate = (double)deadline.GetValue(mirror);
        Assert.That(firstUpdate - Time.unscaledTimeAsDouble, Is.GreaterThan(0).And.LessThanOrEqualTo(.051));
        update.Invoke(mirror, null);
        Assert.That((double)deadline.GetValue(mirror), Is.EqualTo(firstUpdate));
        probe.transform.Translate(Vector3.right * .3f, Space.World);
        yield return new WaitForSecondsRealtime(.12f);
        Assert.That((double)deadline.GetValue(mirror), Is.GreaterThan(firstUpdate));
        Object.Destroy(pixels);
        Object.Destroy(markerMaterial);
    }

    [UnityTearDown]
    public IEnumerator Exit()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
}
