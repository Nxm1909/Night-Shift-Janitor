using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NightShiftJanitor.AR;
using NightShiftJanitor.Gameplay;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>
    /// Night Shift > AR > Bake Area Catalog (MainScene open).
    /// For each AR area (the seven light zones of the tenth floor, same ids as the Adafruit feeds, and six
    /// schoolyard zones around the campus buildings):
    /// cut the floor's meshes to the zone, drop ceilings, cut walls at 3 m, merge per material and save
    /// a prefab with a collider; collect trash spots (the PC game's TrashItems inside the zone, or
    /// generated AR-only spots) into Assets/_Project/AR/Areas/ArAreaCatalog.asset.
    /// </summary>
    public static class ArAreaBaker
    {
        public const string Folder = "Assets/_Project/AR/Areas";
        public const string CatalogPath = Folder + "/ArAreaCatalog.asset";
        const float WallCut = 3f;        // tenth floor: rooms are seen from above
        const float YardWallCut = 6f;    // campus ground floors sit up to 2.4 m above the yard and the first-floor slabs at ~7 m

        public const string TenthFloorGroup = "tang-10";
        public const string YardGroup = "san-truong";

        // Tenth floor: id, display name, light switch that defines the zone, padding (m) around its lights
        // (lights hang mid-corridor: the padding must reach the walls, which stand ~4 m either side).
        static readonly (string id, string name, string light, float pad)[] FloorAreas =
        {
            ("phong-hoc-north-b", "Phòng học North B", "North_B Switch", 5f),
            ("sanh-giua", "Sảnh giữa", "Gallery Switch", 4.5f),
            ("hanh-lang-ngang-gan", "Hành lang ngang gần thang máy", "Lower_Cross Switch", 4.5f),
            ("hanh-lang-ngang-xa", "Hành lang ngang cuối tầng", "Upper_Cross Switch", 4.5f),
            ("hanh-lang-doc-thang-may", "Hành lang dọc phía thang máy", "Main Switch", 4.5f),
            ("hanh-lang-doc-xa", "Hành lang dọc phía xa", "West_High Switch", 4.5f),
            ("nha-ve-sinh", "Nhà vệ sinh", "Restroom Switch", 4f),
        };

        // Schoolyard (IUH campus): id, display name, centre x/z, size x/z (m), floor height (NaN = the campus ground).
        // Each zone surrounds the hand-picked QR spots of one place (ArQrSpotTool), so the phone shows that place.
        static readonly (string id, string name, float x, float z, float w, float d, float floor)[] YardAreas =
        {
            ("san-toa-xv", "Sảnh tòa XV", -15f, -170f, 50f, 40f, 2.4f),          // lobby on the raised ground floor
            ("san-toa-e", "Sân sau tòa E", 11f, -112f, 60f, 34f, float.NaN),
            ("bai-xe", "Bãi xe", 16f, -54f, 60f, 22f, float.NaN),
            ("san-toa-h", "Sảnh tòa H (AHB)", 88f, -56f, 30f, 30f, 0.87f),     // lobby on the tower plinth
        };

        struct Zone
        {
            public string Id, Name, Group;
            public Rect Box;
            public float FloorY;
            public MeshRenderer[] Renderers;
        }

        [MenuItem("Night Shift/AR/Bake Area Catalog")]
        public static void BakeMenu() => Debug.Log(Bake());

        public static string Bake()
        {
            var log = new StringBuilder();
            Scene scene = SceneManager.GetSceneByPath("Assets/Scenes/MainScene.unity");
            if (!scene.IsValid() || !scene.isLoaded) throw new InvalidOperationException("Open Assets/Scenes/MainScene.unity first.");
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
            Transform floor = all.FirstOrDefault(t => t.name.StartsWith("tenth_floor", StringComparison.Ordinal) && t.parent == null)
                              ?? all.First(t => t.name.StartsWith("tenth_floor", StringComparison.Ordinal));
            Transform campus = all.FirstOrDefault(t => t.parent == null && t.name.StartsWith("IUH_Campus", StringComparison.Ordinal));
            var switches = all.Select(t => t.GetComponent<LightSwitchInteract>()).Where(s => s != null).ToArray();
            Transform trashRoot = all.FirstOrDefault(t => t.name == "TrashItems");
            Directory.CreateDirectory(Folder);
            Directory.CreateDirectory(Folder + "/Trash");
            Physics.SyncTransforms();

            var trashVisuals = BakeTrashVisuals(trashRoot);
            var catalog = AssetDatabase.LoadAssetAtPath<ArAreaCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ArAreaCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.areas.Clear();
            catalog.defaultTrashVisual = trashVisuals.Values.FirstOrDefault();

            MeshRenderer[] RenderersOf(Transform root) => root == null ? Array.Empty<MeshRenderer>() : root.GetComponentsInChildren<MeshRenderer>(false)
                .Where(r => r.enabled && r.GetComponent<MeshFilter>()?.sharedMesh != null && !r.name.Contains("Outline")).ToArray();
            var floorRenderers = RenderersOf(floor);
            var campusRenderers = RenderersOf(campus);

            var zones = new List<Zone>();
            foreach (var (id, name, lightName, pad) in FloorAreas)
            {
                var sw = switches.FirstOrDefault(s => s.name == lightName);
                if (sw == null) { log.AppendLine($"skip {id}: no switch '{lightName}'"); continue; }
                Bounds lights = LightBounds(sw);
                float floorY = FloorHeight(lights.center, floor.position.y);
                zones.Add(new Zone
                {
                    Id = id, Name = name, Group = TenthFloorGroup, Renderers = floorRenderers,
                    FloorY = floorY,
                    Box = ReachEndWalls(new Rect(lights.min.x - pad, lights.min.z - pad, lights.size.x + 2 * pad, lights.size.z + 2 * pad),
                        lights, floorY),
                });
            }
            if (campus == null) log.AppendLine("skip schoolyard: no IUH_Campus root");
            else
                foreach (var (id, name, x, z, w, d, level) in YardAreas)
                    zones.Add(new Zone
                    {
                        Id = id, Name = name, Group = YardGroup, Renderers = campusRenderers,
                        FloorY = float.IsNaN(level) ? YardGround(x, z, w, d, campus.position.y) : level,
                        Box = new Rect(x - w / 2f, z - d / 2f, w, d),
                    });

            foreach (var zone in zones)
            {
                string id = zone.Id;
                var box = zone.Box;
                float floorY = zone.FloorY;
                var origin = new Vector3(box.center.x, floorY, box.center.y);

                float cut = zone.Group == YardGroup ? YardWallCut : WallCut;
                Mesh mesh = CutMesh(zone.Renderers, box, floorY, cut, origin, out Material[] materials);
                mesh.name = id + "_mesh";
                string meshPath = $"{Folder}/{id}_mesh.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (existing != null)
                {
                    // Overwrite in place: deleting and recreating would leave loaded prefabs pointing at a dead mesh.
                    EditorUtility.CopySerialized(mesh, existing);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    mesh = existing;
                    EditorUtility.SetDirty(mesh);
                }
                else AssetDatabase.CreateAsset(mesh, meshPath);
                var root = new GameObject("Area " + id);
                var map = new GameObject("Map");
                map.transform.SetParent(root.transform, false);
                map.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = map.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                map.AddComponent<MeshCollider>().sharedMesh = mesh;
                string prefabPath = $"{Folder}/{id}.prefab";
                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                UnityEngine.Object.DestroyImmediate(root);
                // Reload from disk: a prefab already in memory may still point at the previous mesh object.
                AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);

                var area = new ArAreaDefinition
                {
                    id = id,
                    displayName = zone.Name,
                    group = zone.Group,
                    prefab = prefab,
                    walkableSize = new Vector2(box.width - 1.2f, box.height - 1.2f),
                };
                area.janitorStart = ClearSpot(origin, box, origin) - origin;
                area.worldOrigin = origin;
                int pcTrash = 0;
                if (trashRoot != null)
                    foreach (Transform item in trashRoot)
                    {
                        Vector3 p = item.position;
                        if (!item.gameObject.activeSelf || !box.Contains(new Vector2(p.x, p.z)) || Mathf.Abs(p.y - floorY) > 2f) continue;
                        area.trash.Add(new ArTrashPoint
                        {
                            id = SceneId(item),
                            localPosition = new Vector3(p.x, floorY, p.z) - origin,
                            fromPcGame = true,
                            visual = trashVisuals.TryGetValue(BaseName(item.name), out var v) ? v : null,
                        });
                        pcTrash++;
                    }
                if (area.trash.Count == 0) AddGeneratedTrash(area, box, origin, trashVisuals.Values.ToArray(), id);
                catalog.areas.Add(area);
                log.AppendLine($"[{zone.Group}] {id}: box {box.width:0.0}x{box.height:0.0} m, floor y {floorY:0.00}, cut {cut:0.0} m, {mesh.vertexCount} verts, " +
                               $"{materials.Length} materials, trash {area.trash.Count} ({pcTrash} from PC)");
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        /// <summary>
        /// The lights stop short of the corridor ends: stretch the zone along its long axis to the end walls
        /// (a ray from each end of the light row, at chest height), so the end walls belong to the zone.
        /// </summary>
        static Rect ReachEndWalls(Rect box, Bounds lights, float floorY)
        {
            bool alongX = lights.size.x >= lights.size.z;
            Vector3 axis = alongX ? Vector3.right : Vector3.forward;
            float y = floorY + 1.5f;
            foreach (float sign in new[] { -1f, 1f })
            {
                Vector3 start = new Vector3(lights.center.x, y, lights.center.z) + axis * sign * (alongX ? lights.extents.x : lights.extents.z);
                if (!Physics.Raycast(start, axis * sign, out var hit, 25f, ~0, QueryTriggerInteraction.Ignore)) continue;
                float end = (alongX ? hit.point.x : hit.point.z) + sign * 0.6f;
                if (alongX) { if (sign < 0) box.xMin = Mathf.Min(box.xMin, end); else box.xMax = Mathf.Max(box.xMax, end); }
                else { if (sign < 0) box.yMin = Mathf.Min(box.yMin, end); else box.yMax = Mathf.Max(box.yMax, end); }
            }
            return box;
        }

        static Bounds LightBounds(LightSwitchInteract sw)
        {
            var groups = new SerializedObject(sw).FindProperty("controlledLightGroups");
            var lights = new List<Light>();
            for (int i = 0; i < groups.arraySize; i++)
                if (groups.GetArrayElementAtIndex(i).objectReferenceValue is GameObject g) lights.AddRange(g.GetComponentsInChildren<Light>(true));
            if (lights.Count == 0) return new Bounds(sw.transform.position, Vector3.one * 4f);
            var b = new Bounds(lights[0].transform.position, Vector3.zero);
            foreach (var l in lights) b.Encapsulate(l.transform.position);
            return b;
        }

        /// <summary>
        /// Indoors: the highest upward surface just below the lights (the floor slab, not the slab's underside).
        /// Outdoors (<paramref name="lowest"/>): the lowest one, so car roofs, plinths and benches are not taken for the ground.
        /// Only fixed scenery counts (no triggers, no rigidbodies, no interactables such as the QR codes).
        /// </summary>
        /// <summary>Campus ground level of a yard zone: the centre, else an inset corner that lands on the ground mesh.</summary>
        static float YardGround(float x, float z, float w, float d, float fallback)
        {
            foreach (var (dx, dz) in new[] { (0f, 0f), (-0.4f, -0.4f), (0.4f, -0.4f), (-0.4f, 0.4f), (0.4f, 0.4f), (-0.5f, 0f), (0.5f, 0f), (0f, -0.5f), (0f, 0.5f) })
            {
                var at = new Vector3(x + dx * w, 0f, z + dz * d);
                foreach (var h in Physics.RaycastAll(new Vector3(at.x, fallback + 2.5f, at.z), Vector3.down, 8f, ~0, QueryTriggerInteraction.Ignore))
                    if (h.normal.y > 0.7f && h.collider.name.StartsWith("IUH_", StringComparison.Ordinal)) return h.point.y;
            }
            return FloorHeight(new Vector3(x, 0f, z), fallback, lowest: true);
        }

        static float FloorHeight(Vector3 at, float fallback, bool lowest = false)
        {
            var hits = Physics.RaycastAll(new Vector3(at.x, fallback + 2.5f, at.z), Vector3.down, lowest ? 8f : 6f, ~0, QueryTriggerInteraction.Ignore);
            float best = lowest ? float.PositiveInfinity : float.NegativeInfinity;
            foreach (var h in hits)
            {
                if (h.normal.y <= 0.7f || h.collider.attachedRigidbody != null ||
                    h.collider.GetComponentInParent<NightShiftJanitor.Core.Interfaces.IInteractable>() != null) continue;
                // Outdoors the campus ground mesh wins (a basement car park below it is not the yard).
                if (lowest && h.collider.name.StartsWith("IUH_", StringComparison.Ordinal)) return h.point.y;
                if (lowest ? h.point.y < best : h.point.y > best) best = h.point.y;
            }
            return float.IsInfinity(best) ? fallback : best;
        }

        /// <summary>Keeps the triangles whose centre lies in the box below the wall cut; walls are flattened at the cut.</summary>
        static Mesh CutMesh(MeshRenderer[] renderers, Rect box, float floorY, float cut, Vector3 origin, out Material[] materials)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var byMaterial = new Dictionary<Material, List<int>>();
            float top = floorY + cut;
            var expanded = new Bounds(new Vector3(box.center.x, floorY, box.center.y), new Vector3(box.width, 40f, box.height));
            foreach (var renderer in renderers)
            {
                if (!renderer.bounds.Intersects(expanded)) continue;
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var matrix = renderer.transform.localToWorldMatrix;
                var normalMatrix = matrix.inverse.transpose;
                var srcVertices = mesh.vertices;
                var srcNormals = mesh.normals;
                var srcUvs = mesh.uv;
                var world = new Vector3[srcVertices.Length];
                for (int i = 0; i < world.Length; i++) world[i] = matrix.MultiplyPoint3x4(srcVertices[i]);
                var mats = renderer.sharedMaterials;
                var polygon = new List<Vert>(8);
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var material = mats.Length > 0 ? mats[Mathf.Min(sub, mats.Length - 1)] : null;
                    if (material == null) continue;
                    var tris = mesh.GetTriangles(sub);
                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        polygon.Clear();
                        for (int k = 0; k < 3; k++)
                        {
                            int src = tris[t + k];
                            polygon.Add(new Vert
                            {
                                P = world[src],
                                N = srcNormals.Length > src ? normalMatrix.MultiplyVector(srcNormals[src]).normalized : Vector3.up,
                                Uv = srcUvs.Length > src ? srcUvs[src] : Vector2.zero,
                            });
                        }
                        // Large floor / wall triangles cross several zones: clip them to the zone's rectangle.
                        Clip(polygon, v => v.P.x - box.xMin);
                        Clip(polygon, v => box.xMax - v.P.x);
                        Clip(polygon, v => v.P.z - box.yMin);
                        Clip(polygon, v => box.yMax - v.P.z);
                        Clip(polygon, v => top - v.P.y);   // walls are cut flat at WallCut so the zone can be seen from above
                        if (polygon.Count < 3) continue;
                        float centreY = 0f;
                        foreach (var v in polygon) centreY += v.P.y;
                        centreY /= polygon.Count;
                        if (centreY < floorY - 0.6f) continue;   // the floor slab's underside
                        if (!byMaterial.TryGetValue(material, out var list)) byMaterial[material] = list = new List<int>();
                        int first = vertices.Count;
                        foreach (var v in polygon)
                        {
                            vertices.Add(v.P - origin);
                            normals.Add(v.N);
                            uvs.Add(v.Uv);
                        }
                        for (int k = 1; k + 1 < polygon.Count; k++)
                        {
                            list.Add(first);
                            list.Add(first + k);
                            list.Add(first + k + 1);
                        }
                    }
                }
            }
            var result = new Mesh { name = "AR area", indexFormat = IndexFormat.UInt32 };
            result.SetVertices(vertices);
            result.SetNormals(normals);
            result.SetUVs(0, uvs);
            materials = byMaterial.Keys.ToArray();
            result.subMeshCount = materials.Length;
            for (int i = 0; i < materials.Length; i++) result.SetTriangles(byMaterial[materials[i]], i);
            result.RecalculateBounds();
            return result;
        }

        struct Vert
        {
            public Vector3 P;
            public Vector3 N;
            public Vector2 Uv;

            public static Vert Lerp(Vert a, Vert b, float t) => new Vert
            {
                P = Vector3.Lerp(a.P, b.P, t),
                N = Vector3.Lerp(a.N, b.N, t).normalized,
                Uv = Vector2.Lerp(a.Uv, b.Uv, t),
            };
        }

        static readonly List<Vert> ClipScratch = new List<Vert>(16);

        /// <summary>Sutherland–Hodgman against one half-plane: keeps the part where inside(v) >= 0.</summary>
        static void Clip(List<Vert> polygon, Func<Vert, float> inside)
        {
            if (polygon.Count == 0) return;
            ClipScratch.Clear();
            for (int i = 0; i < polygon.Count; i++)
            {
                Vert current = polygon[i], next = polygon[(i + 1) % polygon.Count];
                float dc = inside(current), dn = inside(next);
                if (dc >= 0f) ClipScratch.Add(current);
                if ((dc >= 0f) != (dn >= 0f)) ClipScratch.Add(Vert.Lerp(current, next, dc / (dc - dn)));
            }
            polygon.Clear();
            polygon.AddRange(ClipScratch);
        }

        static Vector3 ClearSpot(Vector3 preferred, Rect box, Vector3 origin)
        {
            for (float radius = 0f; radius < Mathf.Max(box.width, box.height); radius += 0.75f)
                for (int k = 0; k < Mathf.Max(1, (int)(radius * 8)); k++)
                {
                    float angle = k * Mathf.PI * 2f / Mathf.Max(1, (int)(radius * 8));
                    var p = preferred + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                    if (!box.Contains(new Vector2(p.x, p.z))) continue;
                    if (IsClear(p, origin.y)) return p;
                }
            return preferred;
        }

        static bool IsClear(Vector3 p, float floorY) =>
            !Physics.CheckCapsule(new Vector3(p.x, floorY + 0.6f, p.z), new Vector3(p.x, floorY + 1.6f, p.z), 0.45f, ~0, QueryTriggerInteraction.Ignore);

        static void AddGeneratedTrash(ArAreaDefinition area, Rect box, Vector3 origin, GameObject[] visuals, string id)
        {
            var random = new System.Random(id.GetHashCode());
            int wanted = Mathf.Clamp(Mathf.RoundToInt(box.width * box.height / 60f), 4, 8);
            var chosen = new List<Vector3>();
            for (int attempt = 0; attempt < 400 && chosen.Count < wanted; attempt++)
            {
                var p = new Vector3(box.xMin + 1f + (float)random.NextDouble() * (box.width - 2f), origin.y,
                    box.yMin + 1f + (float)random.NextDouble() * (box.height - 2f));
                if (!IsClear(p, origin.y) || chosen.Any(q => Vector3.Distance(q, p) < 3.5f)) continue;
                chosen.Add(p);
            }
            for (int i = 0; i < chosen.Count; i++)
                area.trash.Add(new ArTrashPoint
                {
                    id = $"ar:{id}:{i}",
                    localPosition = chosen[i] - origin,
                    fromPcGame = false,
                    visual = visuals.Length > 0 ? visuals[random.Next(visuals.Length)] : null,
                });
        }

        /// <summary>Visual-only copies (mesh + material) of each kind of PC trash, as prefabs.</summary>
        static Dictionary<string, GameObject> BakeTrashVisuals(Transform trashRoot)
        {
            var visuals = new Dictionary<string, GameObject>();
            if (trashRoot == null) return visuals;
            foreach (Transform item in trashRoot)
            {
                string key = BaseName(item.name);
                if (visuals.ContainsKey(key)) continue;
                var copy = new GameObject(key);
                foreach (var source in item.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var filter = source.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    var part = new GameObject(source.name);
                    part.transform.SetParent(copy.transform, false);
                    part.transform.localPosition = item.InverseTransformPoint(source.transform.position);
                    part.transform.localRotation = Quaternion.Inverse(item.rotation) * source.transform.rotation;
                    part.transform.localScale = source.transform.lossyScale;
                    part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    part.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
                }
                visuals[key] = PrefabUtility.SaveAsPrefabAsset(copy, $"{Folder}/Trash/{key}.prefab");
                UnityEngine.Object.DestroyImmediate(copy);
            }
            return visuals;
        }

        static string BaseName(string name)
        {
            int paren = name.IndexOf(" (", StringComparison.Ordinal);
            return (paren > 0 ? name.Substring(0, paren) : name).Trim();
        }

        /// <summary>Same id as NightShiftJanitor.Save.PersistentWorldObject builds for scene objects.</summary>
        static string SceneId(Transform target)
        {
            var path = new StringBuilder(target.gameObject.scene.path);
            var segments = new Stack<string>();
            for (var current = target; current != null; current = current.parent)
                segments.Push(current.GetSiblingIndex() + ":" + current.name);
            while (segments.Count > 0) path.Append('/').Append(segments.Pop());
            return "s:" + path;
        }
    }
}
