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
