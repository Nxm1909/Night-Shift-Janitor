using System.Collections;
using NightShiftJanitor.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    public sealed class PlayerEffectManagerTests
    {
        [UnityTest]
        public IEnumerator ColaRefreshesDurationWithoutStackingAndRestoresBaseSpeed()
        {
            // Run in an empty scene: MainScene's own menu and systems change time scale and effects.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();

            GameObject player = new("EffectTestPlayer");
            player.AddComponent<CharacterController>();
            PlayerMovement movement = player.AddComponent<PlayerMovement>();
            PlayerEffectManager effects = player.AddComponent<PlayerEffectManager>();
            yield return null;

            effects.ApplyCola(1.25f, 0.15f);
            Assert.That(effects.SpeedMultiplier, Is.EqualTo(1.25f).Within(0.001f));
            Assert.That(movement.ExternalSpeedMultiplier, Is.EqualTo(1.25f).Within(0.001f));

            effects.ApplyCola(1.25f, 0.15f);
            Assert.That(effects.SpeedMultiplier, Is.EqualTo(1.25f).Within(0.001f), "A second Cola refreshes time; it does not multiply speed again.");

            yield return new WaitForSeconds(0.2f);
            Assert.That(effects.SpeedMultiplier, Is.EqualTo(1f).Within(0.001f));
            Assert.That(movement.ExternalSpeedMultiplier, Is.EqualTo(1f).Within(0.001f));

            Object.Destroy(player);
            yield return new ExitPlayMode();
        }
    }
}
