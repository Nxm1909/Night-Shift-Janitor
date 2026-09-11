using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressSceneWiringTests
    {
        [Test]
        public void SampleSceneHasNineDirectStressEmitterTargets()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEmitter"), Is.EqualTo(9));
            Assert.That(CountEmitterTargets(scene, "1568236650"), Is.EqualTo(9));
            Assert.That(scene, Does.Not.Contain("eventChannel:"));
        }

        [Test]
        public void SampleSceneHasAnimationDriversForPrototypeEvents()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEventAnimationDriver"),
                Is.EqualTo(3));
            Assert.That(
                Count(scene, "m_MethodName: PlayIfCooldownReady"),
                Is.GreaterThanOrEqualTo(3));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.LightFlickerAnimation"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.FallingClockAnimation"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.MovingTableAnimation"),
                Is.EqualTo(1));
        }

        [Test]
        public void SampleSceneClockAnimationUsesPlaneAndConfiguredSlide()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(scene, Does.Contain("visualTarget: {fileID: 15314672}"));
            Assert.That(scene, Does.Contain("landingSurface: {fileID: 1987343316}"));
            Assert.That(scene, Does.Contain("slideDistance: 0.35"));
            Assert.That(scene, Does.Contain("slideDuration: 0.2"));
            Assert.That(scene, Does.Contain("localRotationOffset: {x: -90, y: 0, z: 0}"));
        }

        [Test]
        public void StressSystemTestSceneHasTenDirectStressEmitterTargets()
        {
            string scene = File.ReadAllText("Assets/Scenes/StressSystemTestScene.unity");

            Assert.That(Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEmitter"), Is.EqualTo(10));
            Assert.That(CountEmitterTargets(scene, "579087694"), Is.EqualTo(10));
            Assert.That(scene, Does.Not.Contain("eventChannel:"));
        }

        [Test]
        public void RemovedChannelAssetsAreNotPresent()
        {
            Assert.That(File.Exists("Assets/_Project/Scripts/Gameplay/Stress/StressEventChannel.cs"), Is.False);
            Assert.That(File.Exists("Assets/_Project/Settings/Stress/StressEventChannel.asset"), Is.False);
        }

        private static int Count(string value, string fragment)
        {
            return Regex.Matches(value, Regex.Escape(fragment)).Count;
        }

        private static int CountEmitterTargets(string scene, string fileId)
        {
            string pattern =
                $@"m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEmitter\r?\n\s+stressSystem: \{{fileID: {fileId}\}}";
            return Regex.Matches(scene, pattern).Count;
        }
    }
}
