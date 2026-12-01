using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Editor
{
    [InitializeOnLoad]
    public static class MainCharSetupTool
    {
        private const string MainCharFbxPath = "Assets/_Project/Models/Characters/CHR_MainChar_Unity.fbx";
        private const string MainCharPrefabPath = "Assets/_Project/Prefabs/Characters/CHR_MainChar.prefab";
        private const string ControllerDir = "Assets/_Project/Animations/CharactersAnim/MainChar";
        private const string ControllerPath = ControllerDir + "/MainCharController.controller";
        private const string MaskPath = ControllerDir + "/UpperBodyMask.mask";

        private const string SecurityPrefabPath = "Assets/_Project/Prefabs/Characters/security_guard_v8.prefab";
        private const string SecurityControllerPath = "Assets/_Project/Animations/CharactersAnim/Security/SecurityController.controller";

        private const string MainScenePath = "Assets/Scenes/MainScene.unity";

        static MainCharSetupTool()
        {
            EditorApplication.delayCall += RunAutoSetupIfNeeded;
        }

        private static void RunAutoSetupIfNeeded()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            var mainCharPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainCharPrefabPath);
            var securityPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SecurityPrefabPath);

            bool needsController = controller == null || mask == null || controller.layers.Length < 2;
            bool needsMainCharPrefab = mainCharPrefab == null;
            bool needsSecurityFix = DoesSecurityPrefabNeedFix(securityPrefab);

            if (!needsController && !needsMainCharPrefab && !needsSecurityFix) return;

            SetupAll(saveSceneIfLoaded: true);
        }

        [MenuItem("Tools/MainChar/Setup Character Prefabs & Fix Security Guard")]
        public static void SetupFromMenu()
        {
            SetupAll(saveSceneIfLoaded: true);
        }

        private static bool DoesSecurityPrefabNeedFix(GameObject securityPrefab)
        {
            if (securityPrefab == null) return true;
            var anim = securityPrefab.GetComponent<Animator>();
            var col = securityPrefab.GetComponent<Collider>();
            return anim == null || anim.runtimeAnimatorController == null || anim.avatar != null || col == null;
        }

        private static void SetupAll(bool saveSceneIfLoaded)
        {
            EnsureLoopingClips();

            AvatarMask upperBodyMask = CreateOrLoadUpperBodyMask();
            AnimatorController mainCharController = RebuildController(upperBodyMask);
            if (mainCharController == null)
            {
                Debug.LogError($"[MainCharSetup] Failed to create/update AnimatorController at {ControllerPath}");
                return;
            }

            Avatar mainCharAvatar = LoadAvatar(MainCharFbxPath);
            if (mainCharAvatar == null)
            {
                Debug.LogWarning($"[MainCharSetup] No Avatar found inside {MainCharFbxPath}. Make sure Rig is set to Humanoid.");
            }

            GameObject mainCharPrefab = CreateOrUpdateMainCharPrefab(mainCharController, mainCharAvatar);
            GameObject securityPrefab = UpdateSecurityGuardPrefab();

            UpdateMainScene(mainCharPrefab, securityPrefab, saveSceneIfLoaded);
        }

        private static void EnsureLoopingClips()
        {
            var importer = AssetImporter.GetAtPath(MainCharFbxPath) as ModelImporter;
            if (importer == null) return;

            if (importer.clipAnimations != null && importer.clipAnimations.Length > 0) return;

            ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
            if (defaults == null || defaults.Length == 0) return;

            string[] loopingKeywords = { "Idle", "Walk", "Run", "HoldTool", "Sweep", "Mop" };
            bool changed = false;

            for (int i = 0; i < defaults.Length; i++)
            {
                string clipName = defaults[i].name;
                bool shouldLoop = loopingKeywords.Any(k => clipName.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
                if (shouldLoop && !defaults[i].loopTime)
                {
                    defaults[i].loopTime = true;
                    changed = true;
                }
            }

            if (changed)
            {
                importer.clipAnimations = defaults;
                importer.SaveAndReimport();
            }
        }

        private static AvatarMask CreateOrLoadUpperBodyMask()
        {
            if (!Directory.Exists(ControllerDir))
            {
                Directory.CreateDirectory(ControllerDir);
                AssetDatabase.Refresh();
            }

            var existing = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            AvatarMask mask = existing != null ? existing : new AvatarMask();

            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Root, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftLeg, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightLeg, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFootIK, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFootIK, false);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftHandIK, true);
            mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightHandIK, true);

            if (existing == null)
            {
                AssetDatabase.CreateAsset(mask, MaskPath);
            }
            else
            {
                EditorUtility.SetDirty(mask);
            }

            AssetDatabase.SaveAssets();
            return mask;
        }

        private static Avatar LoadAvatar(string fbxPath)
        {
            return AssetDatabase.LoadAllAssetsAtPath(fbxPath)
                .OfType<Avatar>()
                .FirstOrDefault();
        }

        private static Dictionary<string, AnimationClip> LoadClips()
        {
            var clips = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(MainCharFbxPath))
            {
                if (asset is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                {
                    clips[clip.name] = clip;
                }
            }
            return clips;
        }

        private static AnimationClip FindClip(Dictionary<string, AnimationClip> clips, string keyword)
        {
            if (clips.TryGetValue(keyword, out AnimationClip exact)) return exact;
            foreach (var kvp in clips)
            {
                if (kvp.Key.EndsWith("_" + keyword, StringComparison.OrdinalIgnoreCase) ||
                    kvp.Key.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return kvp.Value;
                }
            }
            return null;
        }

        private static AnimatorController RebuildController(AvatarMask upperBodyMask)
        {
            if (!Directory.Exists(ControllerDir))
            {
                Directory.CreateDirectory(ControllerDir);
                AssetDatabase.Refresh();
            }

            Dictionary<string, AnimationClip> clips = LoadClips();
            if (clips.Count == 0)
            {
                Debug.LogError($"[MainCharSetup] No AnimationClips found inside {MainCharFbxPath}");
                return null;
            }

            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
                controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
                controller.AddParameter("IsHoldingTool", AnimatorControllerParameterType.Bool);
                controller.AddParameter("Sweep", AnimatorControllerParameterType.Bool);
                controller.AddParameter("Mop", AnimatorControllerParameterType.Bool);
                controller.AddParameter("EquipBroom", AnimatorControllerParameterType.Trigger);
                controller.AddParameter("PickUp", AnimatorControllerParameterType.Trigger);
                controller.AddParameter("PushDoor1HandL", AnimatorControllerParameterType.Trigger);
                controller.AddParameter("PushDoor2Hand", AnimatorControllerParameterType.Trigger);
            }
            else
            {
                for (int i = controller.layers.Length - 1; i >= 1; i--)
                {
                    controller.RemoveLayer(i);
                }

                AnimatorStateMachine existingBaseSm = controller.layers[0].stateMachine;
                foreach (AnimatorStateTransition t in existingBaseSm.anyStateTransitions.ToArray())
                    existingBaseSm.RemoveAnyStateTransition(t);
                foreach (ChildAnimatorState s in existingBaseSm.states.ToArray())
                    existingBaseSm.RemoveState(s.state);
                foreach (ChildAnimatorStateMachine sm in existingBaseSm.stateMachines.ToArray())
                    existingBaseSm.RemoveStateMachine(sm.stateMachine);
            }

            AnimatorStateMachine baseSm = controller.layers[0].stateMachine;

            BlendTree locomotionTree;
            AnimatorState locomotionState = controller.CreateBlendTreeInController("Locomotion", out locomotionTree, 0);
            locomotionTree.blendType = BlendTreeType.Simple1D;
            locomotionTree.blendParameter = "Speed";
            locomotionTree.useAutomaticThresholds = false;

            AnimationClip idleClip = FindClip(clips, "Idle");
            AnimationClip walkClip = FindClip(clips, "Walk");
            AnimationClip runClip = FindClip(clips, "Run");

            if (idleClip != null) locomotionTree.AddChild(idleClip, 0f);
            if (walkClip != null) locomotionTree.AddChild(walkClip, 0.5f);
            if (runClip != null) locomotionTree.AddChild(runClip, 1f);

            baseSm.defaultState = locomotionState;
            locomotionState.motion = locomotionTree;

            AddTriggerState(baseSm, locomotionState, null, "PickUp", FindClip(clips, "PickUp"), "PickUp", new Vector3(320, 0, 0));

            controller.AddLayer("UpperBody");
            AnimatorControllerLayer[] layers = controller.layers;
            layers[1].avatarMask = upperBodyMask;
            layers[1].blendingMode = AnimatorLayerBlendingMode.Override;
            layers[1].defaultWeight = 1f;
            controller.layers = layers;

            AnimatorStateMachine upperSm = controller.layers[1].stateMachine;
            AnimatorState emptyState = upperSm.AddState("Empty", new Vector3(0, 0, 0));
            emptyState.motion = null;
            upperSm.defaultState = emptyState;

            AnimatorState holdToolState = AddState(upperSm, "HoldTool", FindClip(clips, "HoldTool"), new Vector3(300, 0, 0));
            if (holdToolState != null)
            {
                AddBoolTransition(emptyState, holdToolState, "IsHoldingTool", true);
                AddBoolTransition(holdToolState, emptyState, "IsHoldingTool", false);
            }

            AnimatorState sweepState = AddState(upperSm, "Sweep", FindClip(clips, "Sweep"), new Vector3(300, 100, 0));
            if (sweepState != null)
            {
                AddBoolTransition(emptyState, sweepState, "Sweep", true);
                if (holdToolState != null)
                {
                    AddBoolTransition(holdToolState, sweepState, "Sweep", true);
                    AddTwoWayExitBool(sweepState, holdToolState, emptyState, "Sweep", "IsHoldingTool");
                }
                else
                {
                    AddBoolTransition(sweepState, emptyState, "Sweep", false);
                }
            }

            AnimatorState mopState = AddState(upperSm, "Mop", FindClip(clips, "Mop"), new Vector3(300, 180, 0));
            if (mopState != null)
            {
                AddBoolTransition(emptyState, mopState, "Mop", true);
                if (holdToolState != null)
                {
                    AddBoolTransition(holdToolState, mopState, "Mop", true);
                    AddTwoWayExitBool(mopState, holdToolState, emptyState, "Mop", "IsHoldingTool");
                }
                else
                {
                    AddBoolTransition(mopState, emptyState, "Mop", false);
                }
            }

            AddTriggerState(upperSm, emptyState, holdToolState, "EquipBroom", FindClip(clips, "EquipBroom"), "EquipBroom", new Vector3(560, 0, 0));
            AddTriggerState(upperSm, emptyState, holdToolState, "PushDoor_1HandL", FindClip(clips, "PushDoor_1HandL"), "PushDoor1HandL", new Vector3(560, 80, 0));
            AddTriggerState(upperSm, emptyState, holdToolState, "PushDoor_2Hand", FindClip(clips, "PushDoor_2Hand"), "PushDoor2Hand", new Vector3(560, 160, 0));

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static GameObject CreateOrUpdateMainCharPrefab(AnimatorController controller, Avatar avatar)
        {
            GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(MainCharFbxPath);
            if (fbx == null)
            {
                Debug.LogError($"[MainCharSetup] Missing FBX at {MainCharFbxPath}");
                return null;
            }

            GameObject temp = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            try
            {
                Animator anim = temp.GetComponent<Animator>();
                if (anim == null) anim = temp.AddComponent<Animator>();
                anim.runtimeAnimatorController = controller;
                if (avatar != null) anim.avatar = avatar;
                anim.applyRootMotion = false;

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(temp, MainCharPrefabPath);
                Debug.Log($"[MainCharSetup] Saved main character prefab at {MainCharPrefabPath}.");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        private static GameObject UpdateSecurityGuardPrefab()
        {
            GameObject securityPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SecurityPrefabPath);
            if (securityPrefab == null)
            {
                Debug.LogError($"[MainCharSetup] Missing security guard prefab at {SecurityPrefabPath}");
                return null;
            }

            var securityController = AssetDatabase.LoadAssetAtPath<AnimatorController>(SecurityControllerPath);
            GameObject root = PrefabUtility.LoadPrefabContents(SecurityPrefabPath);
            try
            {
                Animator anim = root.GetComponent<Animator>();
                if (anim == null) anim = root.AddComponent<Animator>();
                if (securityController != null) anim.runtimeAnimatorController = securityController;
                // Generic Sec_Idle.anim must NOT use a Humanoid Avatar (which caused the guard to collapse underground).
                anim.avatar = null;
                anim.applyRootMotion = false;

                CapsuleCollider capsule = root.GetComponent<CapsuleCollider>();
                if (capsule == null) capsule = root.AddComponent<CapsuleCollider>();
                // Guard prefab scale is 1.7 -> local height 1.1 / radius 0.22 = ~1.87m tall, ~0.37m radius in world space.
                capsule.direction = 1;
                capsule.center = new Vector3(0f, 0.55f, 0f);
                capsule.radius = 0.22f;
                capsule.height = 1.1f;

                GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, SecurityPrefabPath);
                Debug.Log($"[MainCharSetup] Updated {SecurityPrefabPath}: assigned SecurityController, cleared Humanoid Avatar (Generic fix), added CapsuleCollider.");
                return saved;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void UpdateMainScene(GameObject mainCharPrefab, GameObject securityPrefab, bool saveScene)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            bool openedTemporarily = false;
            Scene targetScene = activeScene;

            if (!activeScene.IsValid() || activeScene.path != MainScenePath)
            {
                if (activeScene.isDirty)
                {
                    Debug.LogWarning("[MainCharSetup] Active scene has unsaved changes. Please open MainScene.unity and run Tools/MainChar/Setup Character Prefabs & Fix Security Guard.");
                    return;
                }
                targetScene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
                openedTemporarily = true;
            }

            bool sceneModified = false;

            // 1. Replace PlayerHolder/Model/CHR_MainChar_Unity with CHR_MainChar.prefab
            if (mainCharPrefab != null)
            {
                GameObject playerHolder = targetScene.GetRootGameObjects()
                    .SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                    .FirstOrDefault(t => t.name == "PlayerHolder")?.gameObject;

                Transform modelParent = playerHolder != null ? playerHolder.transform.Find("Model") : null;
                if (modelParent != null)
                {
                    Transform existing = modelParent.Find("CHR_MainChar_Unity") ?? modelParent.Find("CHR_MainChar");
                    if (existing == null || PrefabUtility.GetCorrespondingObjectFromSource(existing.gameObject) != mainCharPrefab)
                    {
                        if (existing != null) Undo.DestroyObjectImmediate(existing.gameObject);

                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(mainCharPrefab, modelParent);
                        inst.name = "CHR_MainChar";
                        // PlayerHolder CharacterController has Center=(0,0,0), Height=2 -> bottom is at localY = -1.
                        inst.transform.localPosition = new Vector3(0f, -1f, 0f);
                        inst.transform.localRotation = Quaternion.identity;
                        inst.transform.localScale = Vector3.one;
                        sceneModified = true;
                    }
                }
            }

            // 2. Replace raw FBX security_guard_v8 in scene with security_guard_v8.prefab
            if (securityPrefab != null)
            {
                var guards = targetScene.GetRootGameObjects()
                    .SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                    .Where(t => t.name == "security_guard_v8")
                    .ToList();

                foreach (Transform oldGuard in guards)
                {
                    if (PrefabUtility.GetCorrespondingObjectFromSource(oldGuard.gameObject) == securityPrefab)
                        continue;

                    Transform parent = oldGuard.parent;
                    Vector3 pos = oldGuard.localPosition;
                    Quaternion rot = oldGuard.localRotation;
                    Vector3 scale = oldGuard.localScale;
                    int siblingIndex = oldGuard.GetSiblingIndex();

                    Undo.DestroyObjectImmediate(oldGuard.gameObject);

                    var newGuard = (GameObject)PrefabUtility.InstantiatePrefab(securityPrefab, parent);
                    newGuard.name = "security_guard_v8";
                    newGuard.transform.localPosition = pos;
                    newGuard.transform.localRotation = rot;
                    newGuard.transform.localScale = scale;
                    newGuard.transform.SetSiblingIndex(siblingIndex);
                    sceneModified = true;
                }
            }

            if (sceneModified)
            {
                EditorSceneManager.MarkSceneDirty(targetScene);
                if (saveScene || openedTemporarily)
                {
                    EditorSceneManager.SaveScene(targetScene);
                }
                Debug.Log("[MainCharSetup] Updated MainScene.unity with CHR_MainChar.prefab and security_guard_v8.prefab.");
            }
        }

        private static AnimatorState AddState(AnimatorStateMachine sm, string name, AnimationClip clip, Vector3 pos)
        {
            if (clip == null) return null;
            AnimatorState state = sm.AddState(name, pos);
            state.motion = clip;
            return state;
        }

        private static void AddBoolTransition(AnimatorState from, AnimatorState to, string param, bool value)
        {
            AnimatorStateTransition t = from.AddTransition(to);
            t.hasExitTime = false;
            t.duration = 0.1f;
            t.AddCondition(value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, param);
        }

        private static void AddTwoWayExitBool(AnimatorState from, AnimatorState holdState, AnimatorState emptyState, string actionBool, string holdBool)
        {
            AnimatorStateTransition toHold = from.AddTransition(holdState);
            toHold.hasExitTime = false;
            toHold.duration = 0.1f;
            toHold.AddCondition(AnimatorConditionMode.IfNot, 0f, actionBool);
            toHold.AddCondition(AnimatorConditionMode.If, 0f, holdBool);

            AnimatorStateTransition toEmpty = from.AddTransition(emptyState);
            toEmpty.hasExitTime = false;
            toEmpty.duration = 0.1f;
            toEmpty.AddCondition(AnimatorConditionMode.IfNot, 0f, actionBool);
            toEmpty.AddCondition(AnimatorConditionMode.IfNot, 0f, holdBool);
        }

        private static void AddTriggerState(
            AnimatorStateMachine sm,
            AnimatorState defaultReturnState,
            AnimatorState holdToolState,
            string stateName,
            AnimationClip clip,
            string triggerName,
            Vector3 pos)
        {
            if (clip == null) return;
            AnimatorState state = sm.AddState(stateName, pos);
            state.motion = clip;

            AnimatorStateTransition enter = sm.AddAnyStateTransition(state);
            enter.hasExitTime = false;
            enter.duration = 0.1f;
            enter.canTransitionToSelf = false;
            enter.AddCondition(AnimatorConditionMode.If, 0f, triggerName);

            if (holdToolState != null)
            {
                AnimatorStateTransition exitToHold = state.AddTransition(holdToolState);
                exitToHold.hasExitTime = true;
                exitToHold.exitTime = 0.9f;
                exitToHold.duration = 0.1f;
                exitToHold.AddCondition(AnimatorConditionMode.If, 0f, "IsHoldingTool");

                AnimatorStateTransition exitToDefault = state.AddTransition(defaultReturnState);
                exitToDefault.hasExitTime = true;
                exitToDefault.exitTime = 0.9f;
                exitToDefault.duration = 0.1f;
                exitToDefault.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsHoldingTool");
            }
            else
            {
                AnimatorStateTransition exit = state.AddTransition(defaultReturnState);
                exit.hasExitTime = true;
                exit.exitTime = 0.9f;
                exit.duration = 0.1f;
            }
        }
    }
}
