using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using NightShiftJanitor.Gameplay.Interactables;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class MissingToolsFakeTaskInteractionTests
    {
        [Test]
        public void DeferredInteractableUsesThePrototypeHoldDefault()
        {
            GameObject interactionObject = new("DeferredInteractionTest");
            interactionObject.AddComponent<BoxCollider>();
            DeferredJumpscareInteractable interaction =
                interactionObject.AddComponent<DeferredJumpscareInteractable>();

            Assert.That(interaction.HoldDuration, Is.EqualTo(1.4f).Within(0.0001f));
            Assert.That(interaction.InteractionPrompt, Is.EqualTo("[E] Tương tác"));

            Object.DestroyImmediate(interactionObject);
        }

        [Test]
        public void RushOverlayUsesTheInstantOneSecondPrototypeDefaults()
        {
            GameObject overlayObject = new("RushOverlayTest");
            overlayObject.AddComponent<Image>();
            overlayObject.AddComponent<CanvasGroup>();
            RushJumpscareOverlay overlay = overlayObject.AddComponent<RushJumpscareOverlay>();

            Assert.That(overlay.DisplayDuration, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(overlay.FadeOutDuration, Is.Zero);
            Assert.That(overlay.IsPlaying, Is.False);

            Object.DestroyImmediate(overlayObject);
        }

        [Test]
        public void SampleSceneUsesInteractionPointsWithoutLegacyZoneActivation()
        {
            string scene = File.ReadAllText("Assets/Scenes/MainScene.unity");
            string normalizedScene = NormalizeSceneText(scene);

            Assert.That(Count(scene, "Assembly-CSharp::NightShiftJanitor.Gameplay.Interactables.DeferredJumpscareInteractable"), Is.EqualTo(1));
            Assert.That(Count(scene, "Assembly-CSharp::NightShiftJanitor.UI.RushJumpscareOverlay"), Is.EqualTo(1));
            Assert.That(normalizedScene, Does.Contain("Giữ E để kiểm tra dụng cụ bị thiếu"));
            Assert.That(scene, Does.Contain("stressEmitter: {fileID: 1472845941}"));
            Assert.That(scene.Contains("stressEmitter: {fileID: 1474339582}"), Is.False, "The deleted fake-task cube must not retain an interaction emitter reference.");
            Assert.That(scene, Does.Contain("guid: 93348de5fe228b142aef7d63ab578f37"));
            Assert.That(GameObjectBlock(scene, "3100000001"), Does.Contain("m_Layer: 6"));
            Assert.That(GameObjectBlock(scene, "3100000005"), Is.Empty);
            Assert.That(Count(scene, "Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressTriggerZone"), Is.Zero);
            Assert.That(MonoBehaviourBlock(scene, "1515654618"), Is.Empty);
            Assert.That(MonoBehaviourBlock(scene, "193119178"), Is.Empty);
        }

        [UnityTest]
        public IEnumerator SampleSceneInteractionsShowRushBeforeApplyingStress()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            SceneManager.LoadScene("Assets/Scenes/MainScene.unity");
            yield return WaitForFrames(3);

            StressSystem stressSystem = Object.FindFirstObjectByType<StressSystem>();
            RushJumpscareOverlay overlay = Object.FindFirstObjectByType<RushJumpscareOverlay>();
            DeferredJumpscareInteractable[] interactions =
                Object.FindObjectsByType<DeferredJumpscareInteractable>(FindObjectsSortMode.None);

            Assert.That(stressSystem, Is.Not.Null);
            Assert.That(overlay, Is.Not.Null);
            Assert.That(interactions, Has.Length.EqualTo(1), "Only the missing-tools point remains; FakeTask-Event was removed.");
            Assert.That(stressSystem.CurrentStress, Is.Zero, "Entering the scene must not trigger either event.");

            var overlaySettings = new SerializedObject(overlay);
            overlaySettings.FindProperty("displayDuration").floatValue = 0.05f;
            overlaySettings.FindProperty("fadeOutDuration").floatValue = 0f;
            overlaySettings.ApplyModifiedPropertiesWithoutUndo();

            foreach (DeferredJumpscareInteractable interaction in interactions)
            {
                stressSystem.SetStress(0, stressSystem);
                interaction.ResetInteractionForDebug();
                interaction.Interact(null);
                yield return null;

                Assert.That(overlay.IsPlaying, Is.True, $"{interaction.name} must start the Rush overlay.");
                Assert.That(overlay.GetComponent<Image>().enabled, Is.True);
                Assert.That(overlay.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
                Assert.That(stressSystem.CurrentStress, Is.Zero, "Stress must wait until Rush is hidden.");

                yield return WaitForFrames(8);
                Assert.That(overlay.IsPlaying, Is.False);
                Assert.That(stressSystem.CurrentStress, Is.GreaterThan(0));
            }

            Time.captureFramerate = 0;
            yield return new ExitPlayMode();
        }

        private static int Count(string value, string fragment)
        {
            return Regex.Matches(value, Regex.Escape(fragment)).Count;
        }

        private static IEnumerator WaitForFrames(int frameCount)
        {
            for (int index = 0; index < frameCount; index++)
            {
                yield return null;
            }
        }

        private static string NormalizeSceneText(string scene)
        {
            string normalized = scene
                .Replace("\\u1EEF", "ữ")
                .Replace("\\u0111", "đ")
                .Replace("\\u1EC3", "ể")
                .Replace("\\u1EE5", "ụ")
                .Replace("\\u1ECB", "ị")
                .Replace("\\u1EC7", "ệ")
                .Replace("\\u1EBF", "ế")
                .Replace("\\xE0", "à")
                .Replace("\\xF4", "ô");
            return Regex.Replace(normalized, @"\r?\n\s+", " ");
        }

        private static string GameObjectBlock(string scene, string fileId)
        {
            return Block(scene, $"--- !u!1 &{fileId}");
        }

        private static string MonoBehaviourBlock(string scene, string fileId)
        {
            return Block(scene, $"--- !u!114 &{fileId}");
        }

        private static string Block(string scene, string header)
        {
            Match match = Regex.Match(
                scene,
                Regex.Escape(header) + @"[\s\S]*?(?=--- !u!|\z)");
            return match.Success ? match.Value : string.Empty;
        }
    }
}
