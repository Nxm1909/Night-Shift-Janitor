using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressSceneWiringTests
    {
        [Test]
        public void SampleSceneHasSixStandardStressEmitterTargetsAndBleedingController()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEmitter"), Is.EqualTo(6));
            Assert.That(CountEmitterTargets(scene, "1568236650"), Is.EqualTo(6));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.BleedingEventController"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.BleedingEventZone"),
                Is.EqualTo(0));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.AbnormalEvent\n"),
                Is.EqualTo(7));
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
        public void SampleSceneHasDirectorAndPhaseThreeEventWiring()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity").Replace("\r\n", "\n");

            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressEventAnimationDriver"),
                Is.EqualTo(0));
            Assert.That(
                Count(scene, "m_MethodName: PlayIfCooldownReady"),
                Is.EqualTo(0));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.AbnormalEventDirector"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.ShiftStressProgression"),
                Is.EqualTo(1));
            Assert.That(scene, Does.Contain("baselineStressPercentPerShift: 40\n  highStressThreshold: 70\n  highStressRateMultiplier: 0.75\n  darknessGraceSeconds: 3\n  darknessExtraRate: 0.25"));
            Assert.That(scene, Does.Contain("darknessEvent: {fileID: 3100000305}"));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.AbnormalEvent\n"),
                Is.EqualTo(7));
            Assert.That(scene, Does.Contain("     - {fileID: 2201000003}\n     areas: []"));
            Assert.That(scene, Does.Contain("surfaceRegions:\n  - stableId: X10.07-Bleeding-Surface"));
            Assert.That(scene, Does.Contain("earliestGameHour: 20\n  latestGameHour: 23\n  requireStressRange: 1\n  minimumStress: 70\n  maximumStress: 99\n  triggerMode: 1\n  selectionWeight: 0.5\n  activeDuration: 35\n  localCooldown: 45\n  maxActivationsPerShift: 1"));
            Assert.That(scene, Does.Contain("cooldownDuration: 0\n  surfaceRegions:"));
            Assert.That(scene, Does.Contain("player: {fileID: 35779171}"));
            Assert.That(scene, Does.Contain("missionSystem: {fileID: 39880699}"));
            Assert.That(scene, Does.Contain("shiftTimeManager: {fileID: 942546432}"));
            Assert.That(scene, Does.Contain("stressSystem: {fileID: 1568236650}"));
            Assert.That(Count(scene, "m_Name: ActivationPoint"), Is.EqualTo(5));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StressTriggerZone"),
                Is.EqualTo(2));
            Assert.That(scene, Does.Not.Contain("m_GameObject: {fileID: 1773299013}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n  m_Script: {fileID: 11500000, guid: 9889802c8c2b3ee4db4a6c32a6a111ce"));
            Assert.That(scene, Does.Not.Contain("m_GameObject: {fileID: 1497806421}\n  m_Enabled: 1\n  m_EditorHideFlags: 0\n  m_Script: {fileID: 11500000, guid: 9889802c8c2b3ee4db4a6c32a6a111ce"));
            Assert.That(scene, Does.Not.Contain("--- !u!114 &1114850553"));
            Assert.That(scene, Does.Not.Contain("--- !u!114 &2143225725"));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.LightFlickerAnimation"),
                Is.GreaterThanOrEqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.InsideDarknessAnimation"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.FallingClockAnimation"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.MovingTableAnimation"),
                Is.EqualTo(1));
            Assert.That(
                Count(scene, "m_EditorClassIdentifier: Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.FleetingEntityAnimation"),
                Is.EqualTo(1));
            Assert.That(scene, Does.Contain("- {fileID: 3100000303}\n  - {fileID: 3100000304}"));
            Assert.That(scene, Does.Contain("requirePosition: 0\n  activationAnchor: {fileID: 0}\n  activationRadius: 2.5\n  requireMissionProgress: 1\n  requiredObjectiveId: 1\n  minimumMissionProgress: 2"));
            Assert.That(scene, Does.Contain("activationAnchor: {fileID: 797587830}\n  activationRadius: 2\n  requireMissionProgress: 0"));
            Assert.That(scene, Does.Contain("requirePosition: 0\n  activationAnchor: {fileID: 0}\n  activationRadius: 2\n  requireMissionProgress: 0\n  requiredObjectiveId: 0\n  minimumMissionProgress: 1\n  requireTimeWindow: 1\n  earliestGameHour: 19\n  latestGameHour: 23\n  requireStressRange: 0"));
            Assert.That(scene, Does.Contain("earliestGameHour: 19\n  latestGameHour: 23\n  requireStressRange: 1\n  minimumStress: 25\n  maximumStress: 99"));
            Assert.That(scene, Does.Contain("requirePosition: 0\n  activationAnchor: {fileID: 0}\n  activationRadius: 0\n  requireMissionProgress: 0\n  requiredObjectiveId: 0\n  minimumMissionProgress: 1\n  requireTimeWindow: 1\n  earliestGameHour: 19\n  latestGameHour: 23\n  requireStressRange: 1\n  minimumStress: 25\n  maximumStress: 99"));
            Assert.That(scene, Does.Contain("requirePosition: 0\n  activationAnchor: {fileID: 0}\n  activationRadius: 2\n  requireMissionProgress: 0\n  requiredObjectiveId: 0\n  minimumMissionProgress: 1\n  requireTimeWindow: 1\n  earliestGameHour: 21.5\n  latestGameHour: 23\n  requireStressRange: 1\n  minimumStress: 55\n  maximumStress: 99"));
            Assert.That(scene, Does.Not.Contain("--- !u!1 &2143225723"));
            Assert.That(scene, Does.Not.Contain("fileID: 2143225724"));
            Assert.That(scene, Does.Contain("targetAudio: {fileID: 694542414}\n  leftEarAnchor: {fileID: 3100000502}\n  rightEarAnchor: {fileID: 3100000504}"));
            Assert.That(scene, Does.Contain("m_Name: LeftEarAudioPoint"));
            Assert.That(scene, Does.Contain("m_Name: RightEarAudioPoint"));
            Assert.That(scene, Does.Contain("stressEmitter: {fileID: 0}\n  presentationBehaviour: {fileID: 1069586610}"));
            Assert.That(scene, Does.Contain("stressEmitter: {fileID: 0}\n  presentationBehaviour: {fileID: 1114850556}"));
            Assert.That(scene, Does.Contain("darknessRegions: []\n  rampDurationMinimum: 0.4\n  rampDurationMaximum: 0.8"));
            Assert.That(scene, Does.Contain("activeDuration: 10\n  localCooldown: 30\n  maxActivationsPerShift: 2"));
            Assert.That(scene, Does.Contain("activeDuration: 2\n  localCooldown: 25\n  maxActivationsPerShift: 2"));
            Assert.That(scene, Does.Contain("activeDuration: 12\n  localCooldown: 30\n  maxActivationsPerShift: 2"));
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
        public void SampleSceneClockAnimationUsesAValidLandingColliderAndConfiguredSlide()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity").Replace("\r\n", "\n");

            Assert.That(scene, Does.Contain("visualTarget: {fileID: 15314672}"));
            Match landingSurface = Regex.Match(scene, @"landingSurface: \{fileID: (\d+)\}");
            Assert.That(landingSurface.Success, Is.True);
            string landingSurfaceId = Regex.Escape(landingSurface.Groups[1].Value);
            Assert.That(Regex.IsMatch(scene, $@"--- !u!(64|65|135|136) &{landingSurfaceId}\r?\n"), Is.True);
            Assert.That(scene, Does.Contain("m_Name: floor"));
            Assert.That(scene, Does.Not.Contain("landingSurface: {fileID: 1987343316}"));
            Assert.That(scene, Does.Contain("slideDistance: 0.35"));
            Assert.That(scene, Does.Contain("slideDuration: 0.2"));
            Assert.That(scene, Does.Contain("useControlledLandingVariation: 1\n  controlledDelayMinimum: 0\n  controlledDelayMaximum: 0.3"));
            Assert.That(scene, Does.Contain("controlledSlideDistanceMinimum: 0.15\n  controlledSlideDistanceMaximum: 0.35"));
            Assert.That(scene, Does.Contain("authoredSafeSlideDirections:"));
            Assert.That(scene, Does.Contain("localRotationOffset: {x: -90, y: 0, z: 0}"));
            Assert.That(scene, Does.Contain("resetOnlyAfterLookAway: 1\n  visionDetector: {fileID: 35779178}\n  playerCamera: {fileID: 330585545}"));
            Assert.That(scene, Does.Contain("eventAudioSource: {fileID: 3100000401}"));
        }

        [Test]
        public void SampleSceneHasDedicatedAudioSourcesForAllDirectorEvents()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity").Replace("\r\n", "\n");

            Assert.That(Count(scene, "eventAudioSource: {fileID: 310000040"), Is.EqualTo(6));
            Assert.That(Count(scene, "--- !u!82 &310000040"), Is.EqualTo(6));
            Assert.That(Count(scene, "activationSfx: {fileID: 0}\n  sfxVolume: 1\n  loopSfxWhileActive: 0\n  sfxFadeOutSeconds: 0.25"), Is.EqualTo(6));
            Assert.That(scene, Does.Contain("--- !u!82 &3100000405"));
            Assert.That(scene, Does.Contain("--- !u!82 &3100000406"));
            Assert.That(Count(scene, "Pan2D: 0"), Is.GreaterThanOrEqualTo(2));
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
