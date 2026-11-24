using System.Collections;
using System.Reflection;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    public sealed class SleepyBlurControllerTests
    {
        [UnityTest]
        public IEnumerator BlurStrengthTransitionsAndResets()
        {
            yield return new EnterPlayMode();

            GameObject player = new("SleepyBlurTestPlayer");
            PlayerEffectManager effects = player.AddComponent<PlayerEffectManager>();
            SleepyBlurController controller = player.AddComponent<SleepyBlurController>();
            SetPrivateField(controller, "blurTransitionSeconds", 0.05f);
            yield return null;

            Assert.That(Shader.GetGlobalFloat("_SleepyBlurMaxRadiusPixels"), Is.EqualTo(24f).Within(0.001f));

            effects.StartSleepy(0.35f, 0.1f);
            yield return null;
            float start = Shader.GetGlobalFloat("_SleepyBlurStrength");

            yield return new WaitForSeconds(0.06f);
            float peak = Shader.GetGlobalFloat("_SleepyBlurStrength");
            Assert.That(peak, Is.GreaterThan(start));

            effects.ResetEffects();
            yield return new WaitForSeconds(0.1f);
            Assert.That(Shader.GetGlobalFloat("_SleepyBlurStrength"), Is.EqualTo(0f).Within(0.001f));
            Assert.That(controller.CurrentStrength, Is.EqualTo(0f).Within(0.001f));

            effects.StartSleepy(0.35f, 0.1f);
            yield return null;
            player.SetActive(false);
            yield return null;
            Assert.That(Shader.GetGlobalFloat("_SleepyBlurStrength"), Is.EqualTo(0f).Within(0.001f));

            Object.Destroy(player);
            yield return new ExitPlayMode();
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing serialized field '{fieldName}'.");
            field.SetValue(target, value);
        }
    }
}
