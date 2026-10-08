using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift.Editor
{
    public sealed class SkyLightingTests
    {
        [TestCase(18f, SkyPreset.SUNSET, SkyPreset.NIGHT, 0f)]
        [TestCase(18.25f, SkyPreset.SUNSET, SkyPreset.NIGHT, 0.25f)]
        [TestCase(18.5f, SkyPreset.SUNSET, SkyPreset.NIGHT, 0.5f)]
        [TestCase(19f, SkyPreset.NIGHT, SkyPreset.NIGHT, 0f)]
        [TestCase(22f, SkyPreset.NIGHT, SkyPreset.NIGHT, 0f)]
        public void ClockProvidesContinuousDuskAndHoldsNight(float hour, SkyPreset expectedFrom,
            SkyPreset expectedTo, float expectedBlend)
        {
            var config = ScriptableObject.CreateInstance<ShiftConfig>();
            try
            {
                config.GetSkyBlendForHour(hour, out var from, out var to, out float blend);
                Assert.That(from, Is.EqualTo(expectedFrom));
                Assert.That(to, Is.EqualTo(expectedTo));
                Assert.That(blend, Is.EqualTo(expectedBlend).Within(0.0001f));
            }
            finally { Object.DestroyImmediate(config); }
        }

        [Test]
        public void DuskDarkensEarlyAndIsMonotonicWithExactEndpoints()
        {
            Assert.That(SkyRenderer.EvaluateDuskBlend(0f, 2.4f), Is.EqualTo(0f));
            Assert.That(SkyRenderer.EvaluateDuskBlend(1f, 2.4f), Is.EqualTo(1f));
            Assert.That(SkyRenderer.EvaluateDuskBlend(0.25f, 2.4f), Is.GreaterThan(0.49f));
            Assert.That(SkyRenderer.EvaluateDuskBlend(0.5f, 2.4f), Is.GreaterThan(0.80f));
            float previous = 0f;
            for (int i = 0; i <= 60; i++)
            {
                float next = SkyRenderer.EvaluateDuskBlend(i / 60f, 2.4f);
                Assert.That(next, Is.GreaterThanOrEqualTo(previous));
                previous = next;
            }
        }
    }
}
