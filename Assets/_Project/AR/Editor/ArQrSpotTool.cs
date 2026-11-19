using System.Collections.Generic;
using System.Linq;
using System.Text;
using NightShiftJanitor.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>
    /// Hand-picked QR code places (ArQrSpot) in MainScene, under "AR QR Codes/Spots".
    /// - Night Shift > AR > Add QR Spot at Scene View Centre: aim the Scene view at a wall and run it.
    /// - Night Shift > AR > Rebuild Default QR Spots: the agreed list (tenth floor and schoolyard), snapped onto the surfaces.
    /// </summary>
    public static class ArQrSpotTool
    {
        const string RootName = "AR QR Codes";
        const string SpotsName = "Spots";

        // name, ray start, ray direction (the spot lands where the ray meets the surface)
        static readonly (string name, Vector3 from, Vector3 dir)[] Defaults =
        {
            // Tenth floor: middle hallway (gallery), the side of each of the 4 columns facing the far end (+X)
            ("Sanh giua - cot 1", new Vector3(-535.0f, 5.95f, -214.9f), Vector3.left),
            ("Sanh giua - cot 2", new Vector3(-550.1f, 5.95f, -214.9f), Vector3.left),
            ("Sanh giua - cot 3", new Vector3(-565.4f, 5.95f, -214.9f), Vector3.left),
            ("Sanh giua - cot 4", new Vector3(-582.0f, 5.95f, -214.9f), Vector3.left),
            // Tenth floor: back hallway, end wall past the bins
            ("Hanh lang phia sau - tuong cuoi", new Vector3(-526.0f, 6.0f, -241.0f), Vector3.back),
            // Tenth floor: restroom, outside of the cubicle block (facing the basins) and above the last urinal
            ("Nha ve sinh - vach buong", new Vector3(-623.0f, 6.2f, -248.5f), Vector3.back),
            ("Nha ve sinh - tren bon tieu", new Vector3(-612.8f, 6.75f, -255.25f), Vector3.right),
            // Tenth floor: classroom North B, north wall by the clock corner (above the desk ends) and the west wall either
            // side of the teacher's chair
            ("Phong hoc - goc dong ho", new Vector3(-563.2f, 6.05f, -252.0f), Vector3.back),
            ("Phong hoc - trai ghe giao vien", new Vector3(-593.0f, 5.75f, -259.9f), Vector3.left),
            ("Phong hoc - phai ghe giao vien", new Vector3(-593.0f, 5.75f, -257.8f), Vector3.left),

            // Schoolyard: building H (AHB) lobby under the tower, back wall either side of the centre (floor 0.87)
            ("Toa H - tuong sanh trai", new Vector3(90f, 1.75f, -52.9f), Vector3.right),
            ("Toa H - tuong sanh phai", new Vector3(90f, 1.75f, -58.9f), Vector3.right),
            // Schoolyard: car park, retaining wall under the deck right of each rear stair (ground -0.06)
            ("Bai xe - canh cau thang 1", new Vector3(0.6f, 0.75f, -56f), Vector3.forward),
            ("Bai xe - canh cau thang 2", new Vector3(36.6f, 0.95f, -56f), Vector3.forward),
            // Schoolyard: building E, rear window niches (floor 0.9) and the solid side walls of the stair towers
            ("Toa E - hoc cua so 1", new Vector3(12.6f, 2.4f, -125f), Vector3.forward),
            ("Toa E - hoc cua so 2", new Vector3(-1.1f, 2.4f, -125f), Vector3.forward),
            ("Toa E - tuong hong trai", new Vector3(37f, 1.45f, -112f), Vector3.left),
            ("Toa E - tuong hong phai", new Vector3(-15f, 1.45f, -112f), Vector3.right),
            // Schoolyard: building XV ground-floor lobby (floor 2.4): back wall in the middle and between the two lift banks,
            // and the inside of the front wall
            ("XV - tuong sau giua", new Vector3(-3f, 3.9f, -170f), Vector3.back),
            ("XV - tuong giua hai cum thang may", new Vector3(-23.5f, 3.9f, -170f), Vector3.back),
            ("XV - tuong truoc", new Vector3(-15f, 3.9f, -160f), Vector3.forward),
        };

        [MenuItem("Night Shift/AR/Add QR Spot at Scene View Centre")]
        static void AddAtSceneView()
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null) { Debug.LogWarning("Open a Scene view first."); return; }
            var cam = view.camera.transform;
            var spot = CreateSpot("QR spot", cam.position, cam.forward, out string message);
            Debug.Log(message);
            if (spot != null)
            {
                Selection.activeGameObject = spot.gameObject;
                EditorSceneManager.MarkSceneDirty(spot.gameObject.scene);
            }
        }

        [MenuItem("Night Shift/AR/Rebuild Default QR Spots")]
        public static void RebuildMenu() => Debug.Log(Rebuild());

        public static string Rebuild()
        {
            var log = new StringBuilder();
            var parent = SpotsParent(createIfMissing: true);
            for (int i = parent.childCount - 1; i >= 0; i--) Object.DestroyImmediate(parent.GetChild(i).gameObject);
            Physics.SyncTransforms();
            foreach (var (name, from, dir) in Defaults)
            {
                var spot = CreateSpot(name, from, dir, out string message);
                log.AppendLine(message);
            }
            EditorSceneManager.MarkSceneDirty(parent.gameObject.scene);
            EditorSceneManager.SaveScene(parent.gameObject.scene);
            return log.ToString();
        }

        /// <summary>Raycasts onto fixed scenery and creates a spot facing out of the surface, in the zone that contains it.</summary>
        public static ArQrSpot CreateSpot(string name, Vector3 from, Vector3 direction, out string message)
        {
            var hits = Physics.RaycastAll(from, direction.normalized, 30f, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
            RaycastHit hit = default;
            bool found = false;
            foreach (var h in hits)
            {
                if (h.collider.attachedRigidbody != null || h.collider.GetComponentInParent<NightShiftJanitor.Core.Interfaces.IInteractable>() != null)
                    continue;
                hit = h;
                found = true;
                break;
            }
            if (!found) { message = $"{name}: nothing hit from {from}"; return null; }
            var zone = ZoneAt(hit.point);
            if (zone == null) { message = $"{name}: {hit.point} on '{hit.collider.name}' is outside every AR zone"; return null; }
            var go = new GameObject(name);
            go.transform.SetParent(SpotsParent(createIfMissing: true), true);
            Vector3 n = hit.normal;
            Vector3 up = Mathf.Abs(n.y) > 0.9f ? Vector3.ProjectOnPlane(direction, n).normalized : Vector3.up;
            if (up.sqrMagnitude < 0.5f) up = Vector3.forward;
            go.transform.SetPositionAndRotation(hit.point, Quaternion.LookRotation(-n, up));
            var spot = go.AddComponent<ArQrSpot>();
            spot.areaId = zone.id;
            spot.group = zone.group;
            message = $"{name}: {zone.displayName} [{zone.group}] at {hit.point} on '{hit.collider.name}' (normal {n})";
            return spot;
        }

        static ArAreaDefinition ZoneAt(Vector3 p)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ArAreaCatalog>(ArAreaBaker.CatalogPath);
            if (catalog == null) return null;
            ArAreaDefinition best = null;
            float bestArea = float.MaxValue;
            foreach (var a in catalog.areas)
            {
                Vector2 half = a.walkableSize * 0.5f + new Vector2(0.6f, 0.6f);
                if (Mathf.Abs(p.x - a.worldOrigin.x) > half.x || Mathf.Abs(p.z - a.worldOrigin.z) > half.y) continue;
                if (p.y < a.worldOrigin.y - 1f || p.y > a.worldOrigin.y + 8f) continue;
                float area = half.x * half.y;
                if (area < bestArea) { bestArea = area; best = a; }   // overlapping zones: the smallest (most specific) wins
            }
            return best;
        }

        static Transform SpotsParent(bool createIfMissing)
        {
            Scene scene = SceneManager.GetSceneByPath("Assets/Scenes/MainScene.unity");
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName);
            if (root == null)
            {
                if (!createIfMissing) return null;
                root = new GameObject(RootName);
                SceneManager.MoveGameObjectToScene(root, scene);
            }
            var spots = root.transform.Find(SpotsName);
            if (spots == null)
            {
                spots = new GameObject(SpotsName).transform;
                spots.SetParent(root.transform, false);
            }
            return spots;
        }
    }
}
