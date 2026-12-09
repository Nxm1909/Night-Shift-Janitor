using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Editor.Mobile
{
    /// <summary>
    /// Android game build only: static-batches the campus and building geometry while the scene is built, so the
    /// phone draws the environment in far fewer batches. Most of the environment is not flagged static in the
    /// scene, and flagging it there would touch thousands of objects in the shared MainScene; doing it here leaves
    /// the scene file and the PC build unchanged.
    /// A renderer is combined only if nothing can move it: no rigidbody, animator, animation, agent, timeline or
    /// script on it or its parents, not referenced by any script in the scene (the elevator, gates, doors and
    /// cutscene props are), and not inactive.
    /// </summary>
    public sealed class MobileStaticBatching : IProcessSceneWithReport
    {
        public int callbackOrder => 0;
        private const string EnvironmentRoot = "--------ENVIRONMENTS-----";

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || report.summary.platform != BuildTarget.Android) return;   // play mode or another platform
            if (scene.path != "Assets/Scenes/MainScene.unity") return;                       // the AR app has its own scene

            List<GameObject> combine = Collect(scene);
            if (combine.Count == 0) return;
            StaticBatchingUtility.Combine(combine.ToArray(), null);
            Debug.Log($"[Mobile] Static-batched {combine.Count} environment renderers for Android.");
        }

        /// <summary>The environment renderers that can safely be combined (also used for a dry run in the Editor).</summary>
        public static List<GameObject> Collect(Scene scene)
        {
            var referenced = CollectScriptReferences(scene);
            var combine = new List<GameObject>();
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != EnvironmentRoot) continue;
                foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    GameObject go = renderer.gameObject;
                    if (GameObjectUtility.AreStaticEditorFlagsSet(go, StaticEditorFlags.BatchingStatic)) continue;   // Unity batches it already
                    if (!renderer.enabled || !go.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                    if (CanMove(go.transform, referenced)) continue;
                    string path = AnimationUtility.CalculateTransformPath(go.transform, null);
                    if (path.IndexOf("door", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("elevator", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        path.IndexOf("cabin", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;   // be conservative with movers
                    combine.Add(go);
                }
            }
            return combine;
        }

        private static bool CanMove(Transform transform, HashSet<Transform> referenced)
        {
            for (Transform t = transform; t != null; t = t.parent)
            {
                if (referenced.Contains(t)) return true;
                if (t.parent == null) break;   // the environment root itself is only a folder
                foreach (Component component in t.GetComponents<Component>())
                {
                    switch (component)
                    {
                        case null: continue;
                        case Rigidbody or Animator or Animation or NavMeshAgent or PlayableDirector or Joint or Cloth: return true;
                        case MonoBehaviour behaviour when NonMovingScripts.Contains(behaviour.GetType().Name): continue;
                        case MonoBehaviour: return true;   // any other gameplay script may move it
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Scripts that only read or hide what they reference (never move it): the lighting controller collects the
        /// indoor/outdoor roots to switch whole areas off, the light-layer tools tag renderers.
        /// </summary>
        private static readonly HashSet<string> ReadOnlyReferences = new HashSet<string>
        {
            "LightingModeController", "RoomLightLayerSetup", "IndoorShadowBake", "CeilingBounceLighting",
        };

        /// <summary>
        /// Scripts that sit on a building root but only light it (rendering layers, ambient probes, light switching);
        /// they never move the geometry below them.
        /// </summary>
        private static readonly HashSet<string> NonMovingScripts = new HashSet<string>
        {
            "RoomLightingRegions", "LightingModeController", "CeilingBounceLighting", "SnatcherPowerOutage",
            "IndoorShadowBake", "RoomLightLayerSetup",
        };

        /// <summary>A reference to a whole floor or campus area is a search root (find doors, lights...), not a mover.</summary>
        private const int ContainerRendererCount = 150;

        /// <summary>Every Transform that a script in the scene points at (directly or through a component or object).</summary>
        private static HashSet<Transform> CollectScriptReferences(Scene scene)
        {
            var referenced = new HashSet<Transform>();
            var containers = new Dictionary<Transform, bool>();
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || ReadOnlyReferences.Contains(behaviour.GetType().Name)) continue;
                var so = new SerializedObject(behaviour);
                SerializedProperty property = so.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object value = property.objectReferenceValue;
                    Transform target = value switch
                    {
                        GameObject go => go.transform,
                        Component component => component.transform,
                        _ => null,
                    };
                    if (target == null || target.gameObject.scene != scene || target == behaviour.transform) continue;
                    if (!containers.TryGetValue(target, out bool container))
                        containers[target] = container = target.GetComponentsInChildren<Renderer>(true).Length >= ContainerRendererCount;
                    if (!container) referenced.Add(target);
                }
            }
            return referenced;
        }
    }
}
