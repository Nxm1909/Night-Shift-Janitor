using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Gameplay.TimeShift.Editor
{
    /// <summary>
    /// One-click scene setup: finds every ElevatorTeleporter in the active scene,
    /// adds ElevatorDoorController + Animator, assigns the ElevatorDoor controller
    /// asset, and wires ElevatorButtonInteract references.
    ///
    /// Menu: Night Shift Janitor ▸ Setup Elevator Scene
    /// </summary>
    public static class ConfigureElevatorScene
    {
        const string ControllerAssetPath =
            "Assets/AddressableAssetsData/_Project/Animations/ElevatorDoor.controller";

        [MenuItem("Night Shift Janitor/Setup Elevator Scene")]
        public static void Setup()
        {
            // ── 0. Pre-check: AnimatorController must exist ─────────────────
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerAssetPath);
            if (controller == null)
            {
                Debug.LogError(
                    "[Elevator Scene] AnimatorController not found at " + ControllerAssetPath +
                    ".\nRun  Night Shift Janitor ▸ Setup Elevator Animator  first.");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            var allTransforms = scene.GetRootGameObjects()
                .SelectMany(go => go.GetComponentsInChildren<Transform>(true))
                .ToArray();

            // ── 1. Find all ElevatorTeleporter components ───────────────────
            var teleporters = allTransforms
                .Select(t => t.GetComponent<ElevatorTeleporter>())
                .Where(t => t != null)
                .ToArray();

            if (teleporters.Length == 0)
            {
                Debug.LogWarning("[Elevator Scene] No ElevatorTeleporter found in scene.");
                return;
            }

            Debug.Log($"[Elevator Scene] Found {teleporters.Length} ElevatorTeleporter(s).");
            int configured = 0;

            foreach (var teleporter in teleporters)
            {
                GameObject elevatorGo = teleporter.gameObject;

                // ── 2. Find or add Animator ─────────────────────────────────
                // Prefer an Animator on a child that has door meshes (FBX root).
                Animator animator = FindBestAnimator(elevatorGo);
                if (animator == null)
                {
                    // Find the FBX root: look for a child containing door transforms.
                    Transform fbxRoot = FindFbxDoorRoot(elevatorGo.transform);
                    if (fbxRoot != null)
                    {
                        animator = fbxRoot.gameObject.AddComponent<Animator>();
                        Debug.Log($"  [{elevatorGo.name}] Added Animator to FBX root '{fbxRoot.name}'.");
                    }
                    else
                    {
                        animator = elevatorGo.AddComponent<Animator>();
                        Debug.Log($"  [{elevatorGo.name}] Added Animator to elevator root (no door children found).");
                    }
                }

                // Assign controller.
                if (animator.runtimeAnimatorController != controller)
                {
                    animator.runtimeAnimatorController = controller;
                    animator.applyRootMotion = false;
                    EditorUtility.SetDirty(animator);
                    Debug.Log($"  [{elevatorGo.name}] Assigned ElevatorDoor controller to Animator on '{animator.gameObject.name}'.");
                }

                // ── 3. Add ElevatorDoorController ───────────────────────────
                var doorCtrl = elevatorGo.GetComponent<ElevatorDoorController>();
                if (doorCtrl == null)
                {
                    doorCtrl = elevatorGo.AddComponent<ElevatorDoorController>();
                    Debug.Log($"  [{elevatorGo.name}] Added ElevatorDoorController.");
                }

                // Wire the Animator reference via SerializedObject.
                var doorSo = new SerializedObject(doorCtrl);
                var animProp = doorSo.FindProperty("doorAnimator");
                if (animProp != null && animProp.objectReferenceValue != animator)
                {
                    animProp.objectReferenceValue = animator;
                    doorSo.ApplyModifiedPropertiesWithoutUndo();
                    Debug.Log($"  [{elevatorGo.name}] Wired doorAnimator → '{animator.gameObject.name}'.");
                }

                // ── 4. Wire ElevatorButtonInteract ──────────────────────────
                // Find all button interacts that reference this teleporter.
                var buttons = allTransforms
                    .Select(t => t.GetComponent<ElevatorButtonInteract>())
                    .Where(b => b != null)
                    .ToArray();

                foreach (var button in buttons)
                {
                    var btnSo = new SerializedObject(button);
                    var elevProp = btnSo.FindProperty("elevator");

                    // Only wire buttons that belong to this teleporter.
                    if (elevProp.objectReferenceValue != teleporter) continue;

                    var doorProp = btnSo.FindProperty("doorController");
                    if (doorProp != null && doorProp.objectReferenceValue != doorCtrl)
                    {
                        doorProp.objectReferenceValue = doorCtrl;
                        btnSo.ApplyModifiedPropertiesWithoutUndo();
                        Debug.Log($"  [{button.gameObject.name}] Wired doorController → '{elevatorGo.name}'.");
                    }
                }

                configured++;
            }

            // ── 5. Report call buttons ──────────────────────────────────────
            var callButtons = allTransforms
                .Select(t => t.GetComponent<ElevatorCallButtonInteract>())
                .Where(b => b != null)
                .ToArray();

            if (callButtons.Length == 0)
            {
                Debug.Log(
                    "[Elevator Scene] ⚠ No ElevatorCallButtonInteract found.\n" +
                    "  To add a call button:\n" +
                    "  1. Create a GameObject near each elevator entrance.\n" +
                    "  2. Add a Collider (for interaction raycast).\n" +
                    "  3. Add component: ElevatorCallButtonInteract.\n" +
                    "  4. Assign its Door Controller field to the elevator's ElevatorDoorController.");
            }
            else
            {
                // Auto-wire call buttons that have no doorController set.
                foreach (var cb in callButtons)
                {
                    var cbSo = new SerializedObject(cb);
                    var dcProp = cbSo.FindProperty("doorController");
                    if (dcProp != null && dcProp.objectReferenceValue == null)
                    {
                        // Find nearest elevator's door controller.
                        var nearest = teleporters
                            .OrderBy(t => Vector3.Distance(t.transform.position, cb.transform.position))
                            .FirstOrDefault();
                        if (nearest != null)
                        {
                            var nearDoor = nearest.GetComponent<ElevatorDoorController>();
                            if (nearDoor != null)
                            {
                                dcProp.objectReferenceValue = nearDoor;
                                cbSo.ApplyModifiedPropertiesWithoutUndo();
                                Debug.Log($"  [{cb.gameObject.name}] Auto-wired doorController → '{nearest.gameObject.name}' (nearest elevator).");
                            }
                        }
                    }
                }
            }

            // ── 6. Save scene ───────────────────────────────────────────────
            EditorSceneManager.MarkSceneDirty(scene);

            Debug.Log("══════════════════════════════════════════════════════════════");
            Debug.Log($"[Elevator Scene] ✓ Setup complete! Configured {configured} elevator(s).");
            Debug.Log("  Each elevator now has:");
            Debug.Log("    • Animator with ElevatorDoor controller");
            Debug.Log("    • ElevatorDoorController (auto-open 2s / auto-close 15s)");
            Debug.Log("    • ElevatorButtonInteract wired to door controller");
            Debug.Log("  Remember to save the scene (Ctrl+S).");
            Debug.Log("══════════════════════════════════════════════════════════════");
        }

        /// <summary>Find an existing Animator on the GO or its children.</summary>
        static Animator FindBestAnimator(GameObject root)
        {
            // Prefer child Animator that is near door meshes.
            var animators = root.GetComponentsInChildren<Animator>(true);
            foreach (var a in animators)
            {
                if (HasDoorChildren(a.transform)) return a;
            }
            return animators.FirstOrDefault();
        }

        /// <summary>
        /// Searches children for a transform whose subtree contains objects
        /// with "Door" in the name — the likely FBX root.
        /// </summary>
        static Transform FindFbxDoorRoot(Transform root)
        {
            // Check direct children first (common: FBX instance as child of the elevator wrapper).
            foreach (Transform child in root)
            {
                if (HasDoorChildren(child)) return child;
            }

            // Check root itself.
            if (HasDoorChildren(root)) return root;

            // Deeper search.
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child != root && HasDoorChildren(child) && child.parent == root)
                    return child;
            }

            return null;
        }

        static bool HasDoorChildren(Transform t)
        {
            foreach (Transform child in t)
            {
                if (child.name.IndexOf("Door", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
