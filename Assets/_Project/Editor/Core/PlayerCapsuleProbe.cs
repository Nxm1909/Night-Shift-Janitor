using UnityEditor.SceneManagement;
using UnityEngine;

public static class PlayerCapsuleProbe
{
    public static void Measure()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var player = GameObject.Find("PlayerHolder");
        var model = player.transform.Find("Character/BillyRig") ?? GameObject.Find("BillyRig").transform;
        foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mesh = new Mesh();
            skin.BakeMesh(mesh);
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (Vector3 vertex in mesh.vertices)
            {
                float y = player.transform.InverseTransformPoint(skin.transform.TransformPoint(vertex)).y;
                min = Mathf.Min(min, y);
                max = Mathf.Max(max, y);
            }
            Debug.Log($"[Player dimensions] {skin.name} baked model Y {min:F4} to {max:F4}");
            Object.DestroyImmediate(mesh);
        }
        foreach (var bone in model.GetComponentsInChildren<Transform>(true))
            if (bone.name.ToLowerInvariant().Contains("head") || bone.name.ToLowerInvariant().Contains("eye"))
                Debug.Log($"[Player dimensions] {bone.name} at {player.transform.InverseTransformPoint(bone.position)}");
        var body = player.GetComponent<CharacterController>();
        var view = player.GetComponentInChildren<Camera>(true);
        Debug.Log($"[Player dimensions] Capsule center {body.center}, height {body.height}, radius {body.radius}; camera {player.transform.InverseTransformPoint(view.transform.position)}.");
    }
}
