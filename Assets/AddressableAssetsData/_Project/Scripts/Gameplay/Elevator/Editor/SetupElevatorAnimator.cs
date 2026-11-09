using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift.Editor
{
    /// <summary>
    /// One-time editor utility: extracts door animations from Elevator.fbx,
    /// merges left/right door curves into combined Open &amp; Close clips,
    /// and builds an AnimatorController with a four-state machine.
    /// Run via menu: Night Shift Janitor ▸ Setup Elevator Animator.
    /// </summary>
    public static class SetupElevatorAnimator
    {
        const string FbxPath =
            "Assets/AddressableAssetsData/_Project/Prefabs/Buidlings/elevators/Elevator.fbx";
        const string ControllerPath =
            "Assets/AddressableAssetsData/_Project/Animations/ElevatorDoor.controller";
        const string OpenClipPath =
            "Assets/AddressableAssetsData/_Project/Animations/ElevatorDoorOpen.anim";
        const string CloseClipPath =
            "Assets/AddressableAssetsData/_Project/Animations/ElevatorDoorClose.anim";

        [MenuItem("Night Shift Janitor/Setup Elevator Animator")]
        public static void Setup()
        {
            // ── 1. Configure FBX importer to extract clips from all takes ───────
            var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[Elevator Animator] Cannot load ModelImporter for " + FbxPath);
                return;
            }

            var takes = importer.importedTakeInfos;
            if (takes == null || takes.Length == 0)
            {
                Debug.LogError("[Elevator Animator] No animation takes found in Elevator.fbx.");
                return;
            }

            Debug.Log($"[Elevator Animator] Found {takes.Length} takes in FBX:");
            foreach (var t in takes)
                Debug.Log($"  '{t.name}'  start={t.startTime:F3}  stop={t.stopTime:F3}  rate={t.sampleRate}");

            bool needReimport = importer.clipAnimations == null || importer.clipAnimations.Length == 0;
            if (needReimport)
            {
                var defs = new ModelImporterClipAnimation[takes.Length];
                for (int i = 0; i < takes.Length; i++)
                {
                    defs[i] = new ModelImporterClipAnimation
                    {
                        name      = SanitizeName(takes[i].name),
                        takeName  = takes[i].name,
                        firstFrame = 0,
                        lastFrame  = Mathf.Max(1, Mathf.RoundToInt(
                            (takes[i].stopTime - takes[i].startTime) * takes[i].sampleRate)),
                        loopTime  = false
                    };
                }
                importer.clipAnimations = defs;
                importer.SaveAndReimport();
                Debug.Log("[Elevator Animator] FBX reimported with clip definitions.");
            }

            // ── 2. Load imported clips ──────────────────────────────────────────
            var allClips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__"))
                .ToList();

            Debug.Log($"[Elevator Animator] Loaded {allClips.Count} clips:");
            foreach (var c in allClips)
            {
                var bindings = AnimationUtility.GetCurveBindings(c);
                Debug.Log($"  '{c.name}'  length={c.length:F3}s  curves={bindings.Length}");
                foreach (var b in bindings.Take(8))
                    Debug.Log($"    path={b.path}  prop={b.propertyName}");
                if (bindings.Length > 8)
                    Debug.Log($"    ... and {bindings.Length - 8} more bindings");
            }

            if (allClips.Count == 0)
            {
                Debug.LogError("[Elevator Animator] No animation clips found after import.");
                return;
            }

            // ── 3. Pick the best clips for left and right doors ─────────────────
            // In Blender FBX export each take is Object|Action.
            // "Own action" clips:  Door-Left.001|Door-Left.001Action.*
            //                      Door-Right.001|Door-Right.001Action.*
            AnimationClip leftClip  = PickOwnClip(allClips, "Left");
            AnimationClip rightClip = PickOwnClip(allClips, "Right");

            // ── 4. Build combined Open clip ─────────────────────────────────────
            var openClip = new AnimationClip { name = "ElevatorDoorOpen" };
            AnimationUtility.SetAnimationClipSettings(openClip,
                new AnimationClipSettings { loopTime = false, stopTime = 0 });

            if (leftClip != null && rightClip != null && leftClip != rightClip)
            {
                // Merge: from left clip take Left-door curves, from right clip take Right-door curves
                CopyCurvesFiltered(leftClip,  openClip, "Left");
                CopyCurvesFiltered(rightClip, openClip, "Right");
                // Also copy any curves that don't match either filter (shared transforms)
                CopyCurvesExcluding(leftClip, openClip, new[] { "Right" });
                Debug.Log("[Elevator Animator] Merged left + right door clips into combined Open clip.");
            }
            else
            {
                // Fallback: use whatever we have (might already animate both doors)
                var source = leftClip ?? rightClip ?? allClips[0];
                CopyAllCurves(source, openClip);
                Debug.Log($"[Elevator Animator] Using single clip '{source.name}' as Open animation.");
            }

            // Fix settings after curves are assigned
            var openSettings = AnimationUtility.GetAnimationClipSettings(openClip);
            openSettings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(openClip, openSettings);

            // ── 5. Build Close clip (time-reversed Open) ────────────────────────
            var closeClip = CreateReversedClip(openClip, "ElevatorDoorClose");

            // ── 6. Save clip assets ─────────────────────────────────────────────
            SaveClipAsset(openClip,  OpenClipPath);
            SaveClipAsset(closeClip, CloseClipPath);

            // Reload from disk so references are to persistent assets
            openClip  = AssetDatabase.LoadAssetAtPath<AnimationClip>(OpenClipPath);
            closeClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(CloseClipPath);

            // ── 7. Create Animator Controller ───────────────────────────────────
            // Destroy existing first to avoid leftover state
            if (AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("Open",  AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Close", AnimatorControllerParameterType.Trigger);

            var sm = controller.layers[0].stateMachine;

            // ── States (all with Write Defaults OFF to hold final pose) ─────────
            var closed  = AddState(sm, "Closed",      null,      new Vector3(250,   0, 0));
            var opening = AddState(sm, "DoorOpening", openClip,  new Vector3(500, -80, 0));
            var opened  = AddState(sm, "Opened",      null,      new Vector3(750,   0, 0));
            var closing = AddState(sm, "DoorClosing", closeClip, new Vector3(500,  80, 0));

            sm.defaultState = closed;

            // ── Transitions ─────────────────────────────────────────────────────
            // Closed ─[Open trigger]──▸ DoorOpening
            AddTriggerTransition(closed, opening, "Open");
            // DoorOpening ─[exit time]──▸ Opened
            AddExitTimeTransition(opening, opened);
            // Opened ─[Close trigger]──▸ DoorClosing
            AddTriggerTransition(opened, closing, "Close");
            // DoorClosing ─[exit time]──▸ Closed
            AddExitTimeTransition(closing, closed);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log("══════════════════════════════════════════════════════════════");
            Debug.Log("[Elevator Animator] ✓ Setup complete!");
            Debug.Log($"  Controller : {ControllerPath}");
            Debug.Log($"  Open clip  : {OpenClipPath}  ({openClip.length:F3}s)");
            Debug.Log($"  Close clip : {CloseClipPath} ({closeClip.length:F3}s)");
            Debug.Log("  States: Closed → DoorOpening → Opened → DoorClosing → Closed");
            Debug.Log("  Parameters: Open (Trigger), Close (Trigger)");
            Debug.Log("══════════════════════════════════════════════════════════════");
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        static string SanitizeName(string takeName) =>
            takeName.Replace("|", "__").Replace(" ", "_");

        static AnimationClip PickOwnClip(List<AnimationClip> clips, string doorSide)
        {
            // Prefer clip whose name contains both "Door-{side}" fragments
            // e.g. "Door-Left.001__Door-Left.001Action.002"
            return clips.FirstOrDefault(c =>
            {
                string lower = c.name.ToLowerInvariant();
                string side  = doorSide.ToLowerInvariant();
                int first    = lower.IndexOf("door-" + side);
                return first >= 0 && lower.IndexOf("door-" + side, first + 1) >= 0;
            });
        }

        static void CopyAllCurves(AnimationClip src, AnimationClip dst)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(src))
                AnimationUtility.SetEditorCurve(dst, b, AnimationUtility.GetEditorCurve(src, b));
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(src))
                AnimationUtility.SetObjectReferenceCurve(dst, b, AnimationUtility.GetObjectReferenceCurve(src, b));
        }

        static void CopyCurvesFiltered(AnimationClip src, AnimationClip dst, string pathContains)
        {
            string filter = pathContains.ToLowerInvariant();
            foreach (var b in AnimationUtility.GetCurveBindings(src))
                if (b.path.ToLowerInvariant().Contains(filter))
                    AnimationUtility.SetEditorCurve(dst, b, AnimationUtility.GetEditorCurve(src, b));
        }

        static void CopyCurvesExcluding(AnimationClip src, AnimationClip dst, string[] excludePathContains)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(src))
            {
                string lower = b.path.ToLowerInvariant();
                bool excluded = excludePathContains.Any(e => lower.Contains(e.ToLowerInvariant()));
                // Only copy if not already present and not excluded
                if (!excluded && AnimationUtility.GetEditorCurve(dst, b) == null)
                    AnimationUtility.SetEditorCurve(dst, b, AnimationUtility.GetEditorCurve(src, b));
            }
        }

        static AnimationClip CreateReversedClip(AnimationClip source, string name)
        {
            var reversed = new AnimationClip { name = name };
            float duration = source.length;

            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                var srcCurve = AnimationUtility.GetEditorCurve(source, binding);
                var keys     = srcCurve.keys;
                var newKeys  = new Keyframe[keys.Length];

                for (int i = 0; i < keys.Length; i++)
                {
                    var original = keys[keys.Length - 1 - i];
                    newKeys[i] = new Keyframe(
                        duration - original.time,
                        original.value,
                        -original.outTangent,
                        -original.inTangent);
                }

                AnimationUtility.SetEditorCurve(reversed, binding, new AnimationCurve(newKeys));
            }

            var settings = AnimationUtility.GetAnimationClipSettings(reversed);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(reversed, settings);
            return reversed;
        }

        static void SaveClipAsset(AnimationClip clip, string path)
        {
            string dir = System.IO.Path.GetDirectoryName(path)?.Replace("\\", "/");
            if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
            {
                string parent = System.IO.Path.GetDirectoryName(dir)?.Replace("\\", "/");
                string folder = System.IO.Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(parent))
                    AssetDatabase.CreateFolder(parent, folder);
            }

            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
            }
            else
            {
                AssetDatabase.CreateAsset(clip, path);
            }
        }

        static AnimatorState AddState(AnimatorStateMachine sm, string name,
            AnimationClip motion, Vector3 position)
        {
            var state = sm.AddState(name, position);
            state.motion = motion;
            state.writeDefaultValues = false;
            return state;
        }

        static void AddTriggerTransition(AnimatorState from, AnimatorState to, string trigger)
        {
            var t = from.AddTransition(to);
            t.AddCondition(AnimatorConditionMode.If, 0, trigger);
            t.hasExitTime      = false;
            t.duration         = 0f;
            t.hasFixedDuration = true;
        }

        static void AddExitTimeTransition(AnimatorState from, AnimatorState to)
        {
            var t = from.AddTransition(to);
            t.hasExitTime      = true;
            t.exitTime         = 1f;
            t.duration         = 0f;
            t.hasFixedDuration = true;
        }
    }
}
