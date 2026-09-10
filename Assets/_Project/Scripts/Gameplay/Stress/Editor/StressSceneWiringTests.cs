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
