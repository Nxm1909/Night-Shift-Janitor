using System.IO;
using System.Linq;
using System.Text;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>
    /// Night Shift > AR > Place QR Codes in MainScene: two small QR codes (no board), one for the tenth floor and one for
    /// the schoolyard. Their position in the scene does not matter: every shift each code moves to a random ArQrSpot of
    /// its group (ArQrBoard.Relocate; spots: ArQrSpotTool). Re-running replaces the codes and keeps the spots.
    /// Also adds the Docker sync host (ArSyncHost) that puts the shift session in the codes.
    /// </summary>
    public static class ArQrBoardPlacer
    {
        const string ParentName = "AR QR Codes";
        const string MaterialPath = "Assets/_Project/AR/Materials/QrMarker.mat";

        [MenuItem("Night Shift/AR/Place QR Codes in MainScene")]
        public static void PlaceMenu() => Debug.Log(Place());

        public static string Place()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ArAreaCatalog>(ArAreaBaker.CatalogPath);
            if (catalog == null) return "Bake the area catalog first.";
            Scene scene = SceneManager.GetSceneByPath("Assets/Scenes/MainScene.unity");
            if (!scene.IsValid() || !scene.isLoaded) return "Open Assets/Scenes/MainScene.unity first.";

            foreach (var old in scene.GetRootGameObjects().Where(g => g.name == "AR QR Boards").ToArray())
                Object.DestroyImmediate(old);
            var parent = scene.GetRootGameObjects().FirstOrDefault(g => g.name == ParentName);
            if (parent == null)
            {
                parent = new GameObject(ParentName);
                SceneManager.MoveGameObjectToScene(parent, scene);
            }
            // replace the two codes, keep the hand-picked "Spots"
            foreach (var code in parent.GetComponentsInChildren<ArQrBoard>(true).Select(b => b.gameObject).ToArray())
                Object.DestroyImmediate(code);

            var shiftManager = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<ShiftTimeManager>(true)).FirstOrDefault();
            var events = shiftManager != null
                ? new SerializedObject(shiftManager).FindProperty("eventChannel").objectReferenceValue as ShiftEventChannel
                : null;
            var material = Material();
            int layer = LayerMask.NameToLayer("Interactable");
            var log = new StringBuilder();
            foreach (var (name, group) in new[]
            {
                ("AR QR - Tang 10", ArAreaBaker.TenthFloorGroup),
                ("AR QR - San truong", ArAreaBaker.YardGroup),
            })
            {
                var zone = catalog.areas.FirstOrDefault(a => a.group == group);
                if (zone == null) { log.AppendLine($"skip {name}: no '{group}' zone in the catalog"); continue; }
                var code = new GameObject(name);
                code.transform.SetParent(parent.transform, false);
                code.transform.position = zone.worldOrigin + Vector3.up * 1.5f;   // replaced at runtime
                code.transform.localScale = Vector3.one * 0.3f;
                if (layer >= 0) code.layer = layer;
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.DestroyImmediate(quad.GetComponent<Collider>());
                quad.name = "Code";
                quad.transform.SetParent(code.transform, false);
                var renderer = quad.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var trigger = code.AddComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(1f, 1f, 0.15f);
                var board = code.AddComponent<ArQrBoard>();
                board.Configure(catalog, group, events, renderer);
                log.AppendLine($"{name}: group {group}, {catalog.areas.Count(a => a.group == group)} zones, shift events {(events != null ? events.name : "none")}");
            }
            log.AppendLine(EnsureSyncHost(parent.transform, catalog, events));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return log.ToString();
        }

        /// <summary>The PC end of the Docker sync (ArSyncHost), next to the codes. Keeps its inspector settings when it exists.</summary>
        public static string EnsureSyncHost(Transform parent, ArAreaCatalog catalog, ShiftEventChannel events)
        {
            var host = parent.GetComponentInChildren<ArSyncHost>(true);
            if (host == null)
            {
                var go = new GameObject("AR Sync (Docker)");
                go.transform.SetParent(parent, false);
                host = go.AddComponent<ArSyncHost>();
            }
            host.Configure(catalog, events);
            EditorUtility.SetDirty(host);
            return $"{host.name}: broker sync host, shift events {(events != null ? events.name : "none")}";
        }

        static Material Material()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            bool created = material == null;
            if (created)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
                material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "QrMarker" };
            }
            else material.shader = Shader.Find("Universal Render Pipeline/Unlit");
            // Translucent black squares (alpha from the texture x _BaseColor.a) laid over the surface: they darken whatever
            // wall, desk or floor is underneath, so the code takes that surface's colour and texture and stays discreet.
            material.SetFloat("_Surface", 1f);   // transparent
            material.SetFloat("_Blend", 0f);     // alpha
            material.SetFloat("_AlphaClip", 0f);
            material.DisableKeyword("_ALPHATEST_ON");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.SetOverrideTag("RenderType", "Transparent");
            material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetColor("_BaseColor", new Color(0f, 0f, 0f, 0.45f));
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            if (created) AssetDatabase.CreateAsset(material, MaterialPath);
            else EditorUtility.SetDirty(material);
            return material;
        }
    }
}
