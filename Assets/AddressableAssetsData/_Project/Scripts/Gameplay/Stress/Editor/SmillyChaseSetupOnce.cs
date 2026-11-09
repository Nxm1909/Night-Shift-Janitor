using System;
using System.IO;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[InitializeOnLoad]
public static class SmillyChaseSetupOnce
{
    static SmillyChaseSetupOnce()
    {
        EditorApplication.delayCall += RepairNavigationAssetName;
        EditorApplication.update += Run;
    }

    public static void RepairNavigationAssetName()
    {
        const string path = "Assets/AddressableAssetsData/_Project/Settings/Stress/SmillyChaseNavigation.asset";
        NavMeshData data = AssetDatabase.LoadAssetAtPath<NavMeshData>(path);
        if (data == null || data.name == Path.GetFileNameWithoutExtension(path)) return;
        data.name = Path.GetFileNameWithoutExtension(path);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssetIfDirty(data);
        Debug.Log("[Smilly Chase] Repaired navigation asset name without rebuilding its baked data.");
    }
    private static void Run()
    {
        if (Application.isBatchMode || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode || SessionState.GetBool("SmillyChaseSetup.7", false)) return;
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != "Assets/Scenes/SampleScene.unity") return;
        var all = scene.GetRootGameObjects().SelectMany(t => t.GetComponentsInChildren<Transform>(true)).ToArray();
        var first = all.Select(t => t.GetComponent<SmillyFirstEntryEncounter>()).FirstOrDefault(t => t != null);
        if (first == null) return;
        SessionState.SetBool("SmillyChaseSetup.7", true);
        EditorApplication.update -= Run;
        try
        {
            var firstSettings = new SerializedObject(first);
            GameObject ceilingVisual = (GameObject)firstSettings.FindProperty("smilly").objectReferenceValue;
            Transform visual = all.FirstOrDefault(t => t.name.IndexOf("chase", StringComparison.OrdinalIgnoreCase) >= 0 &&
                t.GetComponent<SmillyChaseEncounter>() == null && t.GetComponent<NavMeshAgent>() == null &&
                (t.name.IndexOf("smil", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("shia", StringComparison.OrdinalIgnoreCase) >= 0) &&
                t.GetComponentInChildren<Renderer>(true) != null);
            if (visual == null)
                visual = all.FirstOrDefault(t => t.gameObject != ceilingVisual &&
                    PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject) &&
                    AssetDatabase.AssetPathToGUID(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject)) == "8df2cf82d016f504f8a2741a015c7946");
            if (visual == null)
                throw new InvalidOperationException("Cannot find the authored smily-chase model. Save it in SampleScene, then retry.");
            var eventParent = all.First(t => t.name == "Events");
            Transform eventTransform = eventParent.Find("Smilly Chase Event");
            if (eventTransform == null) { eventTransform = new GameObject("Smilly Chase Event").transform; eventTransform.SetParent(eventParent, false); }
            var chase = eventTransform.GetComponent<SmillyChaseEncounter>();
            if (chase == null) chase = eventTransform.gameObject.AddComponent<SmillyChaseEncounter>();
            Transform carrier = eventTransform.Find("Smilly Chase Body");
            if (carrier == null)
            {
                carrier = new GameObject("Smilly Chase Body").transform;
                carrier.SetParent(eventTransform, false);
                carrier.SetPositionAndRotation(visual.position, Quaternion.Euler(0, visual.eulerAngles.y, 0));
                visual.SetParent(carrier, true);
                if (PrefabUtility.IsPartOfPrefabInstance(visual)) PrefabUtility.RecordPrefabInstancePropertyModifications(visual);
            }
            carrier.gameObject.SetActive(true);
            visual.gameObject.SetActive(true);
            var animator = visual.GetComponent<Animator>();
            if (animator == null) animator = visual.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(AssetDatabase.GUIDToAssetPath("16c05a495ea54fa4cbfc8b37663107c2"));
            animator.applyRootMotion = false;
            var legacyAnimation = visual.GetComponent<Animation>();
            if (legacyAnimation != null) legacyAnimation.enabled = false;
            if (PrefabUtility.IsPartOfPrefabInstance(animator)) PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
            var agent = carrier.GetComponent<NavMeshAgent>();
            if (agent == null) agent = carrier.gameObject.AddComponent<NavMeshAgent>();
            agent.enabled = false;
            agent.radius = 0.35f;
            agent.height = 1.6f;
            agent.baseOffset = 0;
            agent.speed = 4.2f;
            agent.acceleration = 12;
            agent.angularSpeed = 420;
            agent.stoppingDistance = 0.3f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            var audio = eventTransform.GetComponent<AudioSource>();
            if (audio == null) audio = eventTransform.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 0;
            var music = eventTransform.GetComponents<AudioSource>().FirstOrDefault(a => a != audio);
            if (music == null) music = eventTransform.gameObject.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.spatialBlend = 0;
            music.loop = true;
            music.volume = 0.65f;
            var player = all.Select(t => t.GetComponent<PlayerController>()).First(t => t != null);
            Camera playerCamera = player.GetComponentInChildren<Camera>(true);
            Transform cameraTransform = eventTransform.Find("Smilly Introduction Camera");
            if (cameraTransform == null) { cameraTransform = new GameObject("Smilly Introduction Camera").transform; cameraTransform.SetParent(eventTransform, false); }
            var intro = cameraTransform.GetComponent<Camera>();
            if (intro == null) intro = cameraTransform.gameObject.AddComponent<Camera>();
            intro.CopyFrom(playerCamera);
            intro.enabled = false;
            var zone = first.GetComponent<BoxCollider>();
            var lights = all.Select(t => t.GetComponent<LightSwitchInteract>()).Where(t => t != null &&
                Mathf.Abs(t.transform.position.y - zone.bounds.min.y) < 4f &&
                new SerializedObject(t).FindProperty("objectiveId").enumValueIndex == (int)ObjectiveId.TurnOffLights).ToArray();
            var settings = new SerializedObject(chase);
            Set(settings, "chaser", carrier.gameObject); Set(settings, "agent", agent); Set(settings, "player", player);
            Set(settings, "playerCamera", playerCamera); Set(settings, "introductionCamera", intro); Set(settings, "classroomZone", zone);
            Set(settings, "chaseMusicSource", music);
            Set(settings, "chaseMusic", AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/AddressableAssetsData/_Project/Audio/SFX/u_5ygm5n2qgy-chase-120950.mp3"));
            Set(settings, "mission", all.Select(t => t.GetComponent<MissionSystem>()).First(t => t != null));
            Set(settings, "shift", all.Select(t => t.GetComponent<ShiftTimeManager>()).First(t => t != null));
            Set(settings, "bootstrapper", all.Select(t => t.GetComponent<DayBootstrapper>()).First(t => t != null));
            Set(settings, "stress", all.Select(t => t.GetComponent<StressSystem>()).First(t => t != null));
            Set(settings, "source", audio);
            Set(settings, "scream", AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/AddressableAssetsData/_Project/Audio/SFX/chasing-scary-scream-401725.mp3"));
            var lightArray = settings.FindProperty("requiredLights"); lightArray.arraySize = lights.Length;
            for (int i = 0; i < lights.Length; i++) lightArray.GetArrayElementAtIndex(i).objectReferenceValue = lights[i];
            settings.ApplyModifiedPropertiesWithoutUndo();
            int descending = 0;
            foreach (var elevator in all.Select(t => t.GetComponent<ElevatorTeleporter>()).Where(t => t != null))
            {
                var elevatorSettings = new SerializedObject(elevator);
                var destination = (ElevatorTeleporter)elevatorSettings.FindProperty("destinationElevator").objectReferenceValue;
                if (destination != null && destination.transform.position.y < elevator.transform.position.y - 0.5f)
                { Set(elevatorSettings, "chaseGate", chase); elevatorSettings.ApplyModifiedPropertiesWithoutUndo(); descending++; }
            }
            if (descending == 0 || lights.Length == 0)
            {
                string reason = descending == 0
                    ? "no descending elevator found (need at least one ElevatorTeleporter whose destination is lower)"
                    : "no mission light switches with ObjectiveId.TurnOffLights found near the classroom zone";
                Debug.LogWarning("[Smilly Chase] Setup deferred: " + reason + ". Will retry on next editor restart.");
                return;
            }
            var canvas = all.Select(t => t.GetComponent<StressHudUI>()).First(t => t != null).GetComponentInParent<Canvas>(true).rootCanvas;
            TMP_FontAsset font = all.Select(t => t.GetComponent<TMP_Text>()).First(t => t != null && t.font != null).font;
            Transform uiRoot = canvas.transform.Find("Smilly Chase UI");
            if (uiRoot == null) { uiRoot = new GameObject("Smilly Chase UI", typeof(RectTransform)).transform; uiRoot.SetParent(canvas.transform, false); }
            var uiRect = (RectTransform)uiRoot; uiRect.anchorMin = Vector2.zero; uiRect.anchorMax = Vector2.one; uiRect.offsetMin = uiRect.offsetMax = Vector2.zero;
            uiRoot.SetAsLastSibling();
            var ui = uiRoot.GetComponent<SmillyChaseUI>(); if (ui == null) ui = uiRoot.gameObject.AddComponent<SmillyChaseUI>();
            var banner = Text(uiRoot, "Chase Banner", "CHẠY NHƯNG ĐỪNG QUÊN TẮT ĐÈN!!!", new Vector2(0.5f, 1), new Vector2(0, -70), font);
            var warning = Text(uiRoot, "Elevator Warning", "Xin hãy tắt tất cả các đèn", new Vector2(0.5f, 0.5f), new Vector2(0, 35), font);
            Transform black = uiRoot.Find("Black Flash");
            if (black == null) { black = new GameObject("Black Flash", typeof(RectTransform)).transform; black.SetParent(uiRoot, false); }
            var blackRect = (RectTransform)black; blackRect.anchorMin = Vector2.zero; blackRect.anchorMax = Vector2.one; blackRect.offsetMin = blackRect.offsetMax = Vector2.zero;
            var blackImage = black.GetComponent<Image>(); if (blackImage == null) blackImage = black.gameObject.AddComponent<Image>();
            blackImage.color = Color.black; blackImage.raycastTarget = false;
            var flash = black.GetComponent<CanvasGroup>(); if (flash == null) flash = black.gameObject.AddComponent<CanvasGroup>();
            flash.alpha = 0; flash.blocksRaycasts = false;
            var uiSettings = new SerializedObject(ui); Set(uiSettings, "encounter", chase); Set(uiSettings, "banner", banner); Set(uiSettings, "warning", warning); Set(uiSettings, "blackFlash", flash); uiSettings.ApplyModifiedPropertiesWithoutUndo();
            NavMeshData data = SmillyChaseNavigation.Build(carrier.gameObject);
            if (data == null) throw new InvalidOperationException("Navigation build failed.");
            var instance = NavMesh.AddNavMeshData(data);
            int reachable = 0;
            var reachableLights = new System.Collections.Generic.List<LightSwitchInteract>();
            string report = "Visual=" + visual.name + "; original position=" + carrier.position + "\n";
            try
            {
                Vector3 probe = carrier.position; probe.y = zone.bounds.min.y + 0.1f;
                if (!NavMesh.SamplePosition(probe, out var spawn, 3f, NavMesh.AllAreas)) throw new InvalidOperationException("Chase spawn cannot reach a walkable floor.");
                carrier.position = spawn.position;
                foreach (var light in lights)
                {
                    Vector3 target = light.transform.position; target.y = spawn.position.y;
                    var path = new NavMeshPath();
                    bool sampled = NavMesh.SamplePosition(target, out var hit, 3f, NavMesh.AllAreas);
                    bool connected = sampled && NavMesh.CalculatePath(spawn.position, hit.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
                    if (connected) { reachable++; reachableLights.Add(light); }
                    report += light.name + "; world=" + light.transform.position + "; sampled=" + sampled + "; nav=" + hit.position + "; path=" + path.status + "; connected=" + connected + "\n";
                    if (!connected && sampled)
                    {
                        var reverse = new NavMeshPath();
                        NavMesh.CalculatePath(hit.position, spawn.position, NavMesh.AllAreas, reverse);
                        report += "Forward corners: " + string.Join(";", path.corners.Select(p => p.ToString())) + "\nReverse corners: " + string.Join(";", reverse.corners.Select(p => p.ToString())) + "\n";
                        if (path.corners.Length > 0 && reverse.corners.Length > 0)
                        {
                            Vector3 a = path.corners.Last(), b = reverse.corners.Last();
                            var region = new Bounds((a+b)*0.5f + Vector3.up * 0.7f, new Vector3(Mathf.Abs(a.x-b.x)+1f, 1.2f, Mathf.Abs(a.z-b.z)+1f));
                            foreach (var obstacle in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
                                if (!obstacle.isTrigger && obstacle.bounds.Intersects(region)) report += "Blocker: " + obstacle.name + "; bounds=" + obstacle.bounds + "; layer=" + obstacle.gameObject.layer + "\n";
                        }
                    }
                }
                File.WriteAllText("Temp/SmillyChaseNavigationReport.txt", report);
                var missionSystem = (MissionSystem)settings.FindProperty("mission").objectReferenceValue;
                var missionDefinition = new SerializedObject(missionSystem).FindProperty("missionOnDayOne").objectReferenceValue as MissionDefinitionSO;
                int requiredCount = missionDefinition.objectives.First(o => o.ObjectiveId == ObjectiveId.TurnOffLights).TargetAmount;
                if (reachable != requiredCount) throw new InvalidOperationException("Reachable switches " + reachable + " do not match the mission target " + requiredCount + ".");
                lightArray.arraySize = reachableLights.Count;
                for (int i = 0; i < reachableLights.Count; i++) lightArray.GetArrayElementAtIndex(i).objectReferenceValue = reachableLights[i];
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
            finally { instance.Remove(); }
            const string navPath = "Assets/AddressableAssetsData/_Project/Settings/Stress/SmillyChaseNavigation.asset";
            NavMeshData existing = AssetDatabase.LoadAssetAtPath<NavMeshData>(navPath);
            if (existing == null) { AssetDatabase.CreateAsset(data, navPath); existing = data; }
            else { EditorUtility.CopySerialized(data, existing); UnityEngine.Object.DestroyImmediate(data); EditorUtility.SetDirty(existing); }
            Set(settings, "navigationData", existing);
            settings.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(existing);
            carrier.gameObject.SetActive(false);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Scene save failed.");
            File.WriteAllText("Temp/SmillyChaseSetup.txt", "Saved. Visual=" + visual.name + "; spawn=" + carrier.position + "; reachable lights=" + reachable + "/" + lights.Length + "; descending elevators=" + descending);
            var api = ScriptableObject.CreateInstance<TestRunnerApi>(); api.RegisterCallbacks(new Results(api));
            api.Execute(new ExecutionSettings(new Filter { testMode = TestMode.EditMode, testNames = new[] { "NightShiftJanitor.Gameplay.Stress.Editor.SmillyChaseTests", "NightShiftJanitor.Gameplay.Stress.Editor.SmillyChaseSceneTests" } }));
        }
        catch (Exception error) { Debug.LogException(error); File.WriteAllText("Temp/SmillyChaseSetup.txt", error.ToString()); }
    }
    private static void Set(SerializedObject target, string property, UnityEngine.Object value) { target.FindProperty(property).objectReferenceValue = value; }
    private static CanvasGroup Text(Transform parent, string name, string message, Vector2 anchor, Vector2 position, TMP_FontAsset font)
    {
        Transform target = parent.Find(name); if (target == null) { target = new GameObject(name, typeof(RectTransform)).transform; target.SetParent(parent, false); }
        var rect = (RectTransform)target; rect.anchorMin = rect.anchorMax = anchor; rect.pivot = new Vector2(0.5f, 0.5f); rect.anchoredPosition = position; rect.sizeDelta = new Vector2(1100, 70);
        var text = target.GetComponent<TextMeshProUGUI>(); if (text == null) text = target.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font; text.fontSize = 30; text.color = Color.white; text.alignment = TextAlignmentOptions.Center; text.text = message; text.raycastTarget = false;
        var group = target.GetComponent<CanvasGroup>(); if (group == null) group = target.gameObject.AddComponent<CanvasGroup>(); group.alpha = 0; group.blocksRaycasts = false;
        return group;
    }
    private sealed class Results : ICallbacks
    {
        private readonly TestRunnerApi api; public Results(TestRunnerApi value) { api = value; }
        public void RunStarted(ITestAdaptor test) { } public void TestStarted(ITestAdaptor test) { } public void TestFinished(ITestResultAdaptor result) { }
        public void RunFinished(ITestResultAdaptor result)
        {
            TestRunnerApi.SaveResultToFile(result, "Temp/SmillyChaseTests.xml");
            UnityEngine.Object.DestroyImmediate(api);
            AssetDatabase.DeleteAsset("Assets/AddressableAssetsData/_Project/Scripts/Gameplay/Stress/Editor/SmillyChaseSetupOnce.cs");
        }
    }
}
