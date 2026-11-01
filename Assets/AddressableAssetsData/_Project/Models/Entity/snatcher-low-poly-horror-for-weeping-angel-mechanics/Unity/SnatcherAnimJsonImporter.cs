// Place in Assets/Editor/. Two tools:
//  1) Tools/Snatcher/Create Animator Controller From Selected GLB  -> select Snatcher_WeepingAngel.glb (imported as Mecanim) and run.
//  2) Tools/Snatcher/Build Clips From JSON                          -> rebuilds the same clips from snatcher_weeping_angel_anim.json
//     for any import of the Snatcher rig (glTFast, UnityGLTF, FBX via Blender). Handedness + hips scale are auto-detected.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public class SnatcherAnimJsonImporter : EditorWindow
{
    [Serializable] class RestBone { public string bone; public string parent; public float[] rot; public float[] pos; }
    [Serializable] class BoneTrack { public string bone; public float[] rot; public float[] pos; }
    [Serializable] class ClipData { public string name; public string kind; public bool loop; public float duration; public float[] times; public BoneTrack[] bones; }
    [Serializable] class RootData { public int fps; public RestBone[] rest; public ClipData[] clips; }
    enum Flip { None, X, Z }

    TextAsset json;
    GameObject modelRoot;
    string outFolder = "Assets/Snatcher/Animations";
    bool makeController = true;

    [MenuItem("Tools/Snatcher/Build Clips From JSON")]
    static void Open() => GetWindow<SnatcherAnimJsonImporter>("Snatcher Anim");

    [MenuItem("Tools/Snatcher/Create Animator Controller From Selected GLB")]
    static void FromGlb()
    {
        var path = AssetDatabase.GetAssetPath(Selection.activeObject);
        var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .Where(c => c.name.StartsWith("WA_")).ToList();
        if (clips.Count == 0)
        {
            EditorUtility.DisplayDialog("Snatcher", "No WA_* clips found. Select the GLB and set its importer Animation mode to Mecanim.", "OK");
            return;
        }
        BuildController(Path.GetDirectoryName(path).Replace('\\', '/') + "/Snatcher_WeepingAngel.controller", clips);
    }

    void OnGUI()
    {
        json = (TextAsset)EditorGUILayout.ObjectField("Anim JSON", json, typeof(TextAsset), false);
        modelRoot = (GameObject)EditorGUILayout.ObjectField("Model root (has Animator)", modelRoot, typeof(GameObject), true);
        outFolder = EditorGUILayout.TextField("Output folder", outFolder);
        makeController = EditorGUILayout.Toggle("Create AnimatorController", makeController);
        using (new EditorGUI.DisabledScope(!json || !modelRoot))
            if (GUILayout.Button("Build clips")) Build();
    }

    static Quaternion Q(float[] a, int i, Flip f)
    {
        var q = new Quaternion(a[i], a[i + 1], a[i + 2], a[i + 3]);
        if (f == Flip.X) return new Quaternion(q.x, -q.y, -q.z, q.w);
        if (f == Flip.Z) return new Quaternion(-q.x, -q.y, q.z, q.w);
        return q;
    }
    static Vector3 V(float[] a, int i, Flip f)
    {
        var v = new Vector3(a[i], a[i + 1], a[i + 2]);
        if (f == Flip.X) return new Vector3(-v.x, v.y, v.z);
        if (f == Flip.Z) return new Vector3(v.x, v.y, -v.z);
        return v;
    }
    static string Key(string n) => n.Replace("mixamorig:", "").Replace("mixamorig_", "").Replace("mixamorig", "");

    void Build()
    {
        var data = JsonUtility.FromJson<RootData>(json.text);
        var map = new Dictionary<string, Transform>();
        foreach (var t in modelRoot.GetComponentsInChildren<Transform>(true)) map[Key(t.name)] = t;

        // detect handedness conversion used by the importer
        Flip best = Flip.X; float bestErr = float.MaxValue;
        foreach (Flip f in Enum.GetValues(typeof(Flip)))
        {
            float err = 0; int n = 0;
            foreach (var b in data.rest)
                if (map.TryGetValue(Key(b.bone), out var t)) { err += Quaternion.Angle(t.localRotation, Q(b.rot, 0, f)); n++; }
            if (n > 0 && err / n < bestErr) { bestErr = err / n; best = f; }
        }
        var hipsRest = data.rest.First(b => Key(b.bone) == "Hips");
        float posScale = 1f;
        if (map.TryGetValue("Hips", out var hipsT))
        {
            float m = new Vector3(hipsRest.pos[0], hipsRest.pos[1], hipsRest.pos[2]).magnitude;
            if (m > 1e-4f && hipsT.localPosition.magnitude > 1e-6f) posScale = hipsT.localPosition.magnitude / m;
        }
        Debug.Log($"[Snatcher] handedness flip = {best} (avg rest error {bestErr:F2}°), hips position scale = {posScale:F4}");

        Directory.CreateDirectory(outFolder);
        AssetDatabase.Refresh();
        var made = new List<AnimationClip>();
        foreach (var c in data.clips)
        {
            var clip = new AnimationClip { name = c.name, frameRate = data.fps };
            foreach (var tr in c.bones)
            {
                if (!map.TryGetValue(Key(tr.bone), out var t)) { Debug.LogWarning("[Snatcher] bone not found: " + tr.bone); continue; }
                string path = AnimationUtility.CalculateTransformPath(t, modelRoot.transform);
                var cx = new AnimationCurve(); var cy = new AnimationCurve(); var cz = new AnimationCurve(); var cw = new AnimationCurve();
                for (int k = 0; k < c.times.Length; k++)
                {
                    var q = Q(tr.rot, k * 4, best);
                    cx.AddKey(c.times[k], q.x); cy.AddKey(c.times[k], q.y); cz.AddKey(c.times[k], q.z); cw.AddKey(c.times[k], q.w);
                }
                Set(clip, path, "m_LocalRotation.x", cx); Set(clip, path, "m_LocalRotation.y", cy);
                Set(clip, path, "m_LocalRotation.z", cz); Set(clip, path, "m_LocalRotation.w", cw);
                if (tr.pos != null && tr.pos.Length >= 3)
                {
                    var px = new AnimationCurve(); var py = new AnimationCurve(); var pz = new AnimationCurve();
                    for (int k = 0; k < c.times.Length; k++)
                    {
                        var p = V(tr.pos, k * 3, best) * posScale;
                        px.AddKey(c.times[k], p.x); py.AddKey(c.times[k], p.y); pz.AddKey(c.times[k], p.z);
                    }
                    Set(clip, path, "m_LocalPosition.x", px); Set(clip, path, "m_LocalPosition.y", py); Set(clip, path, "m_LocalPosition.z", pz);
                }
            }
            clip.EnsureQuaternionContinuity();
            var s = AnimationUtility.GetAnimationClipSettings(clip);
            s.loopTime = c.loop;
            AnimationUtility.SetAnimationClipSettings(clip, s);
            string assetPath = $"{outFolder}/{c.name}.anim";
            AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(clip, assetPath);
            made.Add(clip);
        }
        AssetDatabase.SaveAssets();
        if (makeController) BuildController($"{outFolder}/Snatcher_WeepingAngel.controller", made);
        Debug.Log($"[Snatcher] built {made.Count} clips in {outFolder}");
    }

    static void Set(AnimationClip clip, string path, string prop, AnimationCurve curve)
    {
        for (int k = 0; k < curve.length; k++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
        }
        clip.SetCurve(path, typeof(Transform), prop, curve);
    }

    static void BuildController(string path, List<AnimationClip> clips)
    {
        AssetDatabase.DeleteAsset(path);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(path);
        var sm = ctrl.layers[0].stateMachine;
        AnimatorState def = null;
        foreach (var c in clips.OrderBy(c => c.name))
        {
            var st = sm.AddState(c.name);
            st.motion = c;
            st.writeDefaultValues = false;
            if (c.name == "WA_Pose_00_Weep") def = st;
        }
        if (def != null) sm.defaultState = def;
        AssetDatabase.SaveAssets();
        Debug.Log("[Snatcher] AnimatorController created: " + path + " (states are driven by WeepingAngelController via Animator.Play, no transitions needed)");
        Selection.activeObject = ctrl;
    }
}
#endif
