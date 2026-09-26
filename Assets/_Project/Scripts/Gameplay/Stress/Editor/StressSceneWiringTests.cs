using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressSceneWiringTests
    {
        [Test]
        public void SampleSceneHasEightStandardStressEmitterTargetsAndBleedingController()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEmitter"), Is.EqualTo(8));
            Assert.That(CountEmitterTargets(scene, "1568236650"), Is.EqualTo(8));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.BleedingEventController"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.BleedingEventZone"),
                Is.EqualTo(1));
        }

        [Test]
        public void SampleSceneBleedingVisualsAndOverlayAreWiredWithoutRedLight()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(scene, Does.Not.Contain("m_Name: BloodBleeding"));
            Assert.That(scene, Does.Not.Contain("m_Color: {r: 1, g: 0, b: 0, a: 1}"));
            Assert.That(scene, Does.Contain("m_Name: BleedingScreenOverlay"));
            Assert.That(scene, Does.Contain("m_Alpha: 0"));
            Assert.That(scene, Does.Contain("m_RaycastTarget: 0"));
            Assert.That(scene, Does.Contain("m_BlocksRaycasts: 0"));
            Assert.That(scene, Does.Contain("guid: 5c9ad276297be2b439e2cd157a539e67"));
            Assert.That(scene, Does.Contain("guid: 6ca3674c228ab5e468f9614def3d5c02"));
            Assert.That(scene, Does.Contain("escalatedStressDefinition: {fileID: 11400000, guid: dd03054b2a7d434d9700151372a73b09, type: 2}"));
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
                Is.GreaterThanOrEqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.FallingClockAnimation"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.MovingTableAnimation"),
                Is.EqualTo(1));
        }

        [Test]
        public void SampleSceneWiresStressPresentationAndSeparateGameOverCanvas()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEffectsController"),
                Is.EqualTo(1));
            Assert.That(scene, Does.Contain("m_Name: StressAudio"));
            Assert.That(scene, Does.Contain("breathingAudioSource: {fileID: 3100000102}"));
            Assert.That(scene, Does.Contain("heartbeatAudioSource: {fileID: 3100000103}"));
            Assert.That(scene, Does.Contain("stressSystem: {fileID: 1568236650}"));
            Assert.That(scene, Does.Contain("playerCamera: {fileID: 330585545}"));
            Assert.That(scene, Does.Contain("playerController: {fileID: 35779171}"));
            Assert.That(scene, Does.Contain("playerInputs: {fileID: 35779174}"));
            Assert.That(scene, Does.Contain("m_Name: GameOverCanvas"));
            Assert.That(scene, Does.Contain("m_Name: BlinkOverlay"));
            Assert.That(scene, Does.Contain("m_Name: GameOverPanel"));
            Assert.That(scene, Does.Contain("m_text: GAME OVER"));
            Assert.That(scene, Does.Contain("m_SortingOrder: 20"));
            Assert.That(scene, Does.Contain("guid: f1feffb618cb64545be373ec657d3a40, type: 3}"));
            Assert.That(scene, Does.Contain("guid: 65188c9827f7bb842b2626bd616e4380, type: 3}"));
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
