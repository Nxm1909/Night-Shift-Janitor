using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Integrations.Adafruit.EditorTests
{
    public sealed class AdafruitLightBridgeTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                if (_createdObjects[i] != null) UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
            }
            _createdObjects.Clear();
        }

        [TestCase("1", true)]
        [TestCase(" 1\n", true)]
        [TestCase("0", false)]
        [TestCase("\t0 ", false)]
        public void StatePayloadAcceptsOnlyTrimmedZeroOrOne(string payload, bool expected)
        {
            Assert.That(TryParseStatePayload(payload, out bool state), Is.True);
            Assert.That(state, Is.EqualTo(expected));
        }

        [Test]
        public void StatePayloadRejectsWordsAndOtherNumbers()
        {
            string[] invalidPayloads = { null, "", "true", "false", "2", "01", "on" };
            foreach (string payload in invalidPayloads)
            {
                Assert.That(TryParseStatePayload(payload, out _), Is.False, payload ?? "null");
            }
        }

        [Test]
        public void FeedTopicUsesTheAccountAndFeedKeyPath()
        {
            const string groupedFeedKey = "iot-cloud-night-shift-janitor.x10-entry-left";
            Assert.That(
                BuildFeedTopic("janitor-user", groupedFeedKey),
                Is.EqualTo("janitor-user/feeds/" + groupedFeedKey));
            Assert.That(IsValidFeedKey(groupedFeedKey), Is.True);
            Assert.That(IsValidFeedKey("group..feed"), Is.False);
        }

        [Test]
        public void MqttTls12MappingRemainsSupportedAndSsl3IsRejected()
        {
            Assert.That(uPLibrary.Networking.M2Mqtt.MqttSslUtility.ToSslPlatformEnum(
                uPLibrary.Networking.M2Mqtt.MqttSslProtocols.TLSv1_2),
                Is.EqualTo(System.Security.Authentication.SslProtocols.Tls12));
            Assert.Throws<ArgumentException>(() => uPLibrary.Networking.M2Mqtt.MqttSslUtility.ToSslPlatformEnum(
                uPLibrary.Networking.M2Mqtt.MqttSslProtocols.SSLv3));
        }

        [Test]
        public void SampleSceneHasSevenExpectedBindingsAndExcludesAdjacentSwitch()
        {
            const string scenePath = "Assets/Scenes/SampleScene.unity";
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);

            try
            {
                List<AdafruitLightBridge> bridges = new List<AdafruitLightBridge>();
                foreach (GameObject root in scene.GetRootGameObjects())
                    bridges.AddRange(root.GetComponentsInChildren<AdafruitLightBridge>(true));
                Assert.That(bridges, Has.Count.EqualTo(1));

                AdafruitLightBridge bridge = bridges[0];
                Assert.That(bridge.gameObject.name, Is.EqualTo("AdafruitLightBridge"));
                IList bindings = (IList)typeof(AdafruitLightBridge)
                    .GetField("bindings", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(bridge);

                string[] expectedLabels =
                {
                    "Entry cross corridor", "Entry left", "Entry right", "Entry back corridor",
                    "Hallway 1", "Hallway 2", "X10.07 classroom"
                };
                string[] expectedFeedKeys =
                {
                    "iot-cloud-night-shift-janitor.x10-entry-cross",
                    "iot-cloud-night-shift-janitor.x10-entry-left",
                    "iot-cloud-night-shift-janitor.x10-entry-right",
                    "iot-cloud-night-shift-janitor.x10-entry-back",
                    "iot-cloud-night-shift-janitor.x10-hallway-1",
                    "iot-cloud-night-shift-janitor.x10-hallway-2",
                    "iot-cloud-night-shift-janitor.x10-07-lights"
                };
                long[] expectedSwitchIds =
                {
                    1402735932, 1578639152, 373037439, 821724422, 214754517, 1758525522, 1772735351
                };
                Assert.That(bindings, Has.Count.EqualTo(expectedFeedKeys.Length));
                HashSet<long> actualSwitchIds = new HashSet<long>();
                HashSet<string> actualFeedKeys = new HashSet<string>();

                for (int i = 0; i < bindings.Count; i++)
                {
                    object binding = bindings[i];
                    Type bindingType = binding.GetType();
                    string label = (string)bindingType.GetProperty("Label").GetValue(binding);
                    string feedKey = (string)bindingType.GetProperty("FeedKey").GetValue(binding);
                    LightSwitchInteract target = (LightSwitchInteract)bindingType.GetProperty("Switch").GetValue(binding);

                    Assert.That(label, Is.EqualTo(expectedLabels[i]));
                    Assert.That(feedKey, Is.EqualTo(expectedFeedKeys[i]));
                    Assert.That(IsValidFeedKey(feedKey), Is.True, feedKey);
                    Assert.That(target, Is.Not.Null);
                    long componentId = (long)GlobalObjectId.GetGlobalObjectIdSlow(target).targetObjectId;
                    Assert.That(componentId, Is.EqualTo(expectedSwitchIds[i]));
                    Assert.That(actualSwitchIds.Add(componentId), Is.True);
                    Assert.That(actualFeedKeys.Add(feedKey), Is.True);
                }

                Assert.That(actualSwitchIds.Contains(1034962848L), Is.False);
                AssertReferenceId(bridge, "bootstrapper", 2116133371);
                AssertReferenceId(bridge, "stressEffects", 3100000104);
                AssertReferenceId(bridge, "dayTransition", 1247630933);
                AssertReferenceId(bridge, "smillyChase", 161729181);
                AssertReferenceId(bridge, "marceGame", 369272692);
                var marceConfiguration = new SerializedObject(GetPrivateField<MarceLittleGame>(bridge, "marceGame"));
                Assert.That(marceConfiguration.FindProperty("deathVideo").objectReferenceValue,
                    Is.Not.Null, "Marce death cutscene must resolve its existing video asset.");
                Assert.That(marceConfiguration.FindProperty("deathVideoMaterial").objectReferenceValue,
                    Is.Not.Null, "Marce death cutscene must resolve its green-screen material.");
                AssertReferenceId(bridge, "missionSystem", 39880699);
                Assert.That(GetPrivateField<string>(bridge, "smillyTriggerFeedKey"), Is.EqualTo("iot-cloud-night-shift-janitor.smilly-chase-trigger"));
                Assert.That(GetPrivateField<string>(bridge, "marceTriggerFeedKey"), Is.EqualTo("iot-cloud-night-shift-janitor.marce-trigger"));
                Assert.That(GetPrivateField<string>(bridge, "weepingAngelTriggerFeedKey"), Is.EqualTo("iot-cloud-night-shift-janitor.weeping-angel-trigger"));
                Assert.That(GetPrivateField<WeepingAngelEncounter>(bridge, "weepingAngel"), Is.Not.Null);
                Assert.That(GetPrivateField<string>(bridge, "dayProgressFeedKey"), Is.EqualTo("iot-cloud-night-shift-janitor.day-progress"));
                Assert.That(GetPrivateField<string>(bridge, "campaignProgressFeedKey"), Is.EqualTo("iot-cloud-night-shift-janitor.campaign-progress"));

                AbnormalEvent[] lightEvents = (AbnormalEvent[])typeof(AdafruitLightBridge)
                    .GetField("lightEffectEvents", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(bridge);
                Assert.That(lightEvents, Has.Length.EqualTo(2));
                Assert.That((long)GlobalObjectId.GetGlobalObjectIdSlow(lightEvents[0]).targetObjectId, Is.EqualTo(3100000301));
                Assert.That((long)GlobalObjectId.GetGlobalObjectIdSlow(lightEvents[1]).targetObjectId, Is.EqualTo(3100000305));
            }
            finally
            {
                if (openedForTest) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test]
        public void CloudStateChangesOnlyTheBoundSwitchWithoutSfxOrMissionProgress()
        {
            GameObject lightObject = new GameObject("Test light");
            _createdObjects.Add(lightObject);
            Light light = lightObject.AddComponent<Light>();

            GameObject switchObject = new GameObject("Test switch");
            switchObject.SetActive(false);
            _createdObjects.Add(switchObject);
            LightSwitchInteract lightSwitch = switchObject.AddComponent<LightSwitchInteract>();
            SetPrivateField(lightSwitch, "controlledLightGroups", new[] { lightObject });
            SetPrivateField(lightSwitch, "objectiveId", ObjectiveId.TurnOffLights);
            AudioClip switchClip = AudioClip.Create("Test switch sound", 128, 1, 44100, false);
            _createdObjects.Add(switchClip);
            SetPrivateField(lightSwitch, "switchSfx", switchClip);
            InvokePrivateMethod(lightSwitch, "ResolveControlledLights");
            switchObject.SetActive(true);

            List<ObjectiveProgressEvent> progressEvents = new List<ObjectiveProgressEvent>();
            MissionEvents.ProgressReported += progressEvents.Add;
            try
            {
                ApplyCloudState(lightSwitch, false);

                Assert.That(lightSwitch.LightsOn, Is.False);
                Assert.That(light.enabled, Is.False);
                Assert.That(lightSwitch.InteractionPrompt, Is.Not.Empty);
                Assert.That(switchObject.GetComponent<AudioSource>(), Is.Null);
                Assert.That(progressEvents, Is.Empty);

                ApplyCloudState(lightSwitch, true);
                Assert.That(lightSwitch.LightsOn, Is.True);
                Assert.That(light.enabled, Is.True);
                Assert.That(progressEvents, Is.Empty);
            }
            finally
            {
                MissionEvents.ProgressReported -= progressEvents.Add;
            }
        }

        [Test]
        public void PauseAndLightAbnormalKeepOnlyTheLatestCloudCommandUntilSafeToApply()
        {
            GameObject lightObject = new GameObject("Deferred test light");
            _createdObjects.Add(lightObject);
            Light light = lightObject.AddComponent<Light>();

            GameObject switchObject = new GameObject("Deferred test switch");
            _createdObjects.Add(switchObject);
            LightSwitchInteract lightSwitch = switchObject.AddComponent<LightSwitchInteract>();
            SetPrivateField(lightSwitch, "controlledLightGroups", new[] { lightObject });
            SetPrivateField(lightSwitch, "objectiveId", ObjectiveId.TurnOffLights);
            InvokePrivateMethod(lightSwitch, "ResolveControlledLights");
            lightSwitch.SetLights(true);

            GameObject bootstrapperObject = new GameObject("Deferred test bootstrapper");
            _createdObjects.Add(bootstrapperObject);
            DayBootstrapper bootstrapper = bootstrapperObject.AddComponent<DayBootstrapper>();
            SetPrivateField(bootstrapper, "_paused", true);

            GameObject abnormalObject = new GameObject("Deferred light abnormal");
            _createdObjects.Add(abnormalObject);
            AbnormalEvent abnormalEvent = abnormalObject.AddComponent<AbnormalEvent>();
            SetPrivateField(abnormalEvent, "_isActive", true);

            GameObject bridgeObject = new GameObject("Deferred test bridge");
            _createdObjects.Add(bridgeObject);
            AdafruitLightBridge bridge = bridgeObject.AddComponent<AdafruitLightBridge>();
            AdafruitLightBridge.LightBinding binding = new AdafruitLightBridge.LightBinding();
            SetPrivateField(binding, "label", "Deferred test switch");
            SetPrivateField(binding, "feedKey", "deferred-test");
            SetPrivateField(binding, "lightSwitch", lightSwitch);
            SetPrivateField(bridge, "bindings", new List<AdafruitLightBridge.LightBinding> { binding });
            SetPrivateField(bridge, "bootstrapper", bootstrapper);
            SetPrivateField(bridge, "lightEffectEvents", new[] { abnormalEvent });
            SetPrivateField(bridge, "_gameplaySessionActive", true);
            SetPrivateField(bridge, "_sessionReady", true);
            SetPrivateField(bridge, "_pendingRemoteCommands", new[] { false });
            SetPrivateField(bridge, "_pendingRemoteStates", new[] { false });
            SetPrivateField(bridge, "_dirtyLocalStates", new[] { false });
            SetPrivateField(bridge, "_localPublishQueued", new[] { false });

            List<ObjectiveProgressEvent> progressEvents = new List<ObjectiveProgressEvent>();
            MissionEvents.ProgressReported += progressEvents.Add;
            try
            {
                InvokePrivateMethod(bridge, "ProcessFeedPayload", 0, "1");
                InvokePrivateMethod(bridge, "ProcessFeedPayload", 0, "0");
                Assert.That(lightSwitch.LightsOn, Is.True);
                Assert.That(light.enabled, Is.True);

                SetPrivateField(bootstrapper, "_paused", false);
                InvokePrivateMethod(bridge, "ApplyPendingRemoteCommands");
                Assert.That(lightSwitch.LightsOn, Is.True, "The active light abnormal must defer the latest command.");
                Assert.That(light.enabled, Is.True);

                SetPrivateField(abnormalEvent, "_isActive", false);
                InvokePrivateMethod(bridge, "ApplyPendingRemoteCommands");
                Assert.That(lightSwitch.LightsOn, Is.False);
                Assert.That(light.enabled, Is.False);
                Assert.That(progressEvents, Is.Empty);
                Assert.That(switchObject.GetComponent<AudioSource>(), Is.Null);
            }
            finally
            {
                MissionEvents.ProgressReported -= progressEvents.Add;
            }
        }

        [Test]
        public void BothAbnormalFeedsApplyLatestOffAndHideTheirCharacters()
        {
            var bridgeObject = new GameObject("Abnormal toggle bridge");
            _createdObjects.Add(bridgeObject);
            var bridge = bridgeObject.AddComponent<AdafruitLightBridge>();
            var bootstrapperObject = new GameObject("Abnormal toggle bootstrapper");
            _createdObjects.Add(bootstrapperObject);
            var bootstrapper = bootstrapperObject.AddComponent<DayBootstrapper>();
            var chaseObject = new GameObject("Abnormal toggle chase");
            _createdObjects.Add(chaseObject);
            var chase = chaseObject.AddComponent<SmillyChaseEncounter>();
            var actor = new GameObject("Active chase actor");
            _createdObjects.Add(actor);
            SetPrivateField(chase, "chaser", actor);
            SetPrivateField(chase, "_phase", SmillyChaseEncounter.ChasePhase.Chasing);
            var marceObject = new GameObject("Abnormal toggle Marce");
            _createdObjects.Add(marceObject);
            var marce = marceObject.AddComponent<MarceLittleGame>();
            var characters = new GameObject[7];
            for (int i = 0; i < characters.Length; i++)
            {
                characters[i] = new GameObject("Visible cloud Marce " + i);
                _createdObjects.Add(characters[i]);
            }
            SetPrivateField(marce, "characters", characters);
            SetPrivateField(marce, "_state", new MarceGameSaveData
            {
                started = true, angry = true, cloudTriggered = true, lightsUnlocked = true,
                visibleIndices = new List<int> { 0, 1, 2, 3, 4, 5, 6 }, completed = true
            });
            SetPrivateField(bridge, "bootstrapper", bootstrapper);
            SetPrivateField(bridge, "smillyChase", chase);
            SetPrivateField(bridge, "marceGame", marce);
            SetPrivateField(bridge, "_username", "toggle-user");
            SetPrivateField(bridge, "_gameplaySessionActive", true);
            SetPrivateField(bridge, "_sessionReady", true);
            InvokePrivateMethod(bridge, "BuildTopicLookup");
            foreach (string feed in new[] { "smilly-chase-trigger", "marce-trigger" })
            {
                QueueAbnormalMessage(bridge, feed, "1");
                QueueAbnormalMessage(bridge, feed, "0");
            }
            InvokePrivateMethod(bridge, "DrainInboundMessages");
            Assert.That(chase.IsActive, Is.True);
            Assert.That(marce.IsCloudAbnormalActive, Is.True);
            InvokePrivateMethod(bridge, "ApplyPendingTriggerCommands");
            Assert.That(chase.IsActive, Is.False);
            Assert.That(actor.activeSelf, Is.False);
            Assert.That(marce.IsCloudAbnormalActive, Is.False);
            foreach (GameObject character in characters) Assert.That(character.activeSelf, Is.False);
        }

        private static void QueueAbnormalMessage(AdafruitLightBridge bridge, string feed, string payload)
        {
            Type signalType = typeof(AdafruitLightBridge).GetNestedType("BridgeSignal", BindingFlags.NonPublic);
            object signal = Activator.CreateInstance(signalType, true);
            signalType.GetField("Topic").SetValue(signal, "toggle-user/feeds/iot-cloud-night-shift-janitor." + feed);
            signalType.GetField("Payload").SetValue(signal, payload);
            signalType.GetField("SessionGeneration").SetValue(signal, GetPrivateField<int>(bridge, "_sessionGeneration"));
            object queue = GetPrivateField<object>(bridge, "_incomingMessages");
            queue.GetType().GetMethod("Enqueue").Invoke(queue, new[] { signal });
        }

        private static void SetPrivateField<T>(object target, string fieldName, T value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(target, value);
        }

        private static bool TryParseStatePayload(string payload, out bool state)
        {
            object[] arguments = { payload, false };
            MethodInfo method = typeof(AdafruitLightBridge).GetMethod(
                "TryParseStatePayload", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            bool accepted = (bool)method.Invoke(null, arguments);
            state = (bool)arguments[1];
            return accepted;
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            return (T)field.GetValue(target);
        }

        private static string BuildFeedTopic(string username, string feedKey)
        {
            MethodInfo method = typeof(AdafruitLightBridge).GetMethod(
                "BuildFeedTopic", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (string)method.Invoke(null, new object[] { username, feedKey });
        }

        private static bool IsValidFeedKey(string feedKey)
        {
            MethodInfo method = typeof(AdafruitLightBridge).GetMethod(
                "IsValidFeedKey", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(null, new object[] { feedKey });
        }

        private static void ApplyCloudState(LightSwitchInteract target, bool desiredState)
        {
            MethodInfo method = typeof(AdafruitLightBridge).GetMethod(
                "ApplyCloudState", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(null, new object[] { target, desiredState });
        }

        private static void InvokePrivateMethod(object target, string methodName, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, methodName);
            method.Invoke(target, arguments);
        }

        private static void AssertReferenceId(object target, string fieldName, long expectedId)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            UnityEngine.Object reference = field.GetValue(target) as UnityEngine.Object;
            Assert.That(reference, Is.Not.Null, fieldName);
            long actualId = (long)GlobalObjectId.GetGlobalObjectIdSlow(reference).targetObjectId;
            Assert.That(actualId, Is.EqualTo(expectedId), fieldName);
        }
    }
}
