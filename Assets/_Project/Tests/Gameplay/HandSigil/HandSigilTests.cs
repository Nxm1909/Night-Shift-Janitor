using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.AR.Gestures;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.HandSigil;
using NightShiftJanitor.Gameplay.Items;
using NUnit.Framework;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Editor
{
    public sealed class HandSigilTests
    {
        // ── recognizer ────────────────────────────────────────────────────────

        static readonly SigilShape[] Shapes = { SigilShape.Circle, SigilShape.Square, SigilShape.Diamond, SigilShape.CirclePentagon };

        /// <summary>A hand-like copy of a template: wobble, tilt, stretched axes, any direction, circles sometimes in two strokes.</summary>
        static List<List<Vector2>> HandDrawn(SigilShape shape, System.Random rng, float jitter, float tilt, float stretch, bool reverse, bool split)
        {
            float N() => (float)(rng.NextDouble() * 2 - 1);
            float r = N() * tilt * Mathf.Deg2Rad, sx = 1 + N() * stretch, sy = 1 + N() * stretch;
            var strokes = new List<List<Vector2>>();
            foreach (var template in PointCloudRecognizer.TemplateStrokes(shape))
            {
                var line = new List<Vector2>();
                for (int i = 1; i < template.Count; i++)
                    for (int k = 0; k < 8; k++)
                    {
                        Vector2 p = Vector2.Lerp(template[i - 1], template[i], k / 8f);
                        p = new Vector2(p.x * sx, p.y * sy);
                        p = new Vector2(p.x * Mathf.Cos(r) - p.y * Mathf.Sin(r), p.x * Mathf.Sin(r) + p.y * Mathf.Cos(r));
                        line.Add(p * 0.2f + new Vector2(0.5f, 0.5f) + new Vector2(N(), N()) * jitter * 0.2f);
                    }
                if (reverse) line.Reverse();
                if (split && shape == SigilShape.Circle)
                {
                    strokes.Add(line.GetRange(0, line.Count / 2));
                    strokes.Add(line.GetRange(line.Count / 2, line.Count - line.Count / 2));
                }
                else strokes.Add(line);
            }
            return strokes;
        }

        [Test]
        public void TemplatesRecogniseThemselves()
        {
            foreach (var shape in Shapes)
            {
                var match = PointCloudRecognizer.Recognize(PointCloudRecognizer.TemplateStrokes(shape));
                Assert.That(match.Shape, Is.EqualTo(shape));
                Assert.That(match.Distance, Is.LessThan(0.5f), shape.ToString());
            }
        }

        [Test]
        public void HandDrawnSigilsAreRecognisedWithinTheAcceptanceDistance()
        {
            var rng = new System.Random(7);
            foreach (var shape in Shapes)
                for (int t = 0; t < 60; t++)
                {
                    var match = PointCloudRecognizer.Recognize(HandDrawn(shape, rng, 0.04f, 8f, 0.15f, t % 2 == 0, t % 5 == 0));
                    Assert.That(match.Shape == shape && match.Distance <= PointCloudRecognizer.DefaultMaxDistance, Is.True,
                        $"{shape} #{t}: read as {match.Shape} {match.Distance:0.00}");
                }
        }

        [Test]
        public void SquareAndDiamondNeverPassForEachOther()
        {
            var rng = new System.Random(11);
            for (int t = 0; t < 40; t++)
            {
                Assert.That(PointCloudRecognizer.Matches(HandDrawn(SigilShape.Square, rng, 0.04f, 10f, 0.15f, false, false), SigilShape.Diamond), Is.False);
                Assert.That(PointCloudRecognizer.Matches(HandDrawn(SigilShape.Diamond, rng, 0.04f, 10f, 0.15f, false, false), SigilShape.Square), Is.False);
            }
        }

        [Test]
        public void APlainCircleIsNotTheRingedPentagonAndViceVersa()
        {
            var rng = new System.Random(3);
            for (int t = 0; t < 30; t++)
            {
                Assert.That(PointCloudRecognizer.Matches(HandDrawn(SigilShape.Circle, rng, 0.04f, 8f, 0.15f, false, t % 2 == 0), SigilShape.CirclePentagon), Is.False);
                Assert.That(PointCloudRecognizer.Matches(HandDrawn(SigilShape.CirclePentagon, rng, 0.04f, 8f, 0.15f, false, false), SigilShape.Circle), Is.False);
            }
        }

        [Test]
        public void ScribblesAndOtherShapesAreRejected()
        {
            var rng = new System.Random(5);
            for (int t = 0; t < 40; t++)
            {
                var line = new List<Vector2>();
                var p = new Vector2(0.5f, 0.5f);
                for (int i = 0; i < 60; i++)
                {
                    p += new Vector2((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)) * 0.05f;
                    line.Add(p);
                }
                foreach (var shape in Shapes)
                    Assert.That(PointCloudRecognizer.Matches(new[] { line }, shape), Is.False, $"scribble #{t} accepted as {shape}");
            }
            var triangle = new List<Vector2>();
            Vector2[] corners = { new(0.3f, 0.3f), new(0.7f, 0.3f), new(0.5f, 0.65f), new(0.3f, 0.3f) };
            for (int i = 1; i < corners.Length; i++)
                for (int k = 0; k < 10; k++) triangle.Add(Vector2.Lerp(corners[i - 1], corners[i], k / 10f));
            foreach (var shape in Shapes)
                Assert.That(PointCloudRecognizer.Matches(new[] { triangle }, shape), Is.False, "triangle accepted as " + shape);
            Assert.That(PointCloudRecognizer.Recognize(new List<List<Vector2>>()).Valid, Is.False, "no ink");
        }

        [Test]
        public void CornerCountSeparatesTheRingFromThePentagon()
        {
            var ringed = PointCloudRecognizer.TemplateStrokes(SigilShape.CirclePentagon);
            Assert.That(PointCloudRecognizer.CountCorners(ringed[0]), Is.EqualTo(0), "ring");
            Assert.That(PointCloudRecognizer.CountCorners(ringed[1]), Is.EqualTo(5), "pentagon");
        }

        // ── circle reward: one cleanup objective ──────────────────────────────

        private readonly List<Object> _owned = new();
        private MissionSystem _enabledMission;

        [TearDown]
        public void TearDown()
        {
            if (_enabledMission != null) Invoke(_enabledMission, "OnDisable");
            _enabledMission = null;
            foreach (var item in _owned) if (item != null) Object.DestroyImmediate(item);
            _owned.Clear();
        }

        private MissionSystem CreateMission()
        {
            var definition = ScriptableObject.CreateInstance<MissionDefinitionSO>();
            _owned.Add(definition);
            definition.objectives = new List<MissionObjectiveDefinition>
            {
                new() { ObjectiveId = ObjectiveId.CollectCan, TargetAmount = 3 },
                new() { ObjectiveId = ObjectiveId.CleanPuddle, TargetAmount = 1 },
                new() { ObjectiveId = ObjectiveId.SweepTrash, TargetAmount = 8 },
                new() { ObjectiveId = ObjectiveId.TurnOffLights, TargetAmount = 8 },
                new() { ObjectiveId = ObjectiveId.CleanBlood, TargetAmount = 1, HiddenUntilActivated = true, Optional = true }
            };
            var host = new GameObject("HandSigilMissionTest");
            host.SetActive(false);
            _owned.Add(host);
            var mission = host.AddComponent<MissionSystem>();
            typeof(MissionSystem).GetField("missionOnDayOne", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(mission, definition);
            Invoke(mission, "Awake");
            Invoke(mission, "OnEnable");
            _enabledMission = mission;
            return mission;
        }

        private static void Invoke(MissionSystem mission, string method) =>
            typeof(MissionSystem).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mission, null);

        private static MissionObjectiveState State(MissionSystem mission, ObjectiveId id) =>
            ((List<MissionObjectiveState>)mission.ObjectiveStates).Find(s => s.Defintion.ObjectiveId == id);

        [Test]
        public void CircleRewardTakesTheCleanupObjectiveWithMostWorkLeft()
        {
            var mission = CreateMission();
            Assert.That(HandSigilWall.CleanupTarget(mission), Is.Null, "nothing before the shift note is accepted");
            mission.AcceptMission();
            MissionEvents.ReportProgress(ObjectiveId.SweepTrash, 7f);
            Assert.That(HandSigilWall.CleanupTarget(mission).Defintion.ObjectiveId, Is.EqualTo(ObjectiveId.CollectCan), "3 cans left beat 1 trash left");

            Assert.That(mission.CompleteObjective(ObjectiveId.CollectCan), Is.True);
            Assert.That(State(mission, ObjectiveId.CollectCan).IsCompleted, Is.True);
            Assert.That(State(mission, ObjectiveId.CleanPuddle).IsCompleted, Is.False, "only one objective is paid");
            MissionEvents.ReportProgress(ObjectiveId.CollectCan, 1f);
            Assert.That(State(mission, ObjectiveId.CollectCan).CurrentProgress, Is.EqualTo(3f), "later pickups no longer count");

            MissionEvents.ReportProgress(ObjectiveId.SweepTrash, 1f);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, 1f);
            Assert.That(HandSigilWall.CleanupTarget(mission), Is.Null, "only lights remain: the circle sigil is not useful");
        }

        [Test]
        public void CompleteObjectiveRefusesLightsAndRaisesCompletionOnlyWhenEverythingIsDone()
        {
            var mission = CreateMission();
            int completed = 0;
            mission.AllObjectivesCompleted += () => completed++;
            Assert.That(mission.CompleteObjective(ObjectiveId.CollectCan), Is.False, "not accepted yet");
            mission.AcceptMission();
            Assert.That(mission.CompleteObjective(ObjectiveId.TurnOffLights), Is.False, "lights follow the switches");

            MissionEvents.ReportProgress(ObjectiveId.CollectCan, 3f);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, 1f);
            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, 8f);
            Assert.That(completed, Is.EqualTo(0));
            Assert.That(mission.CompleteObjective(ObjectiveId.SweepTrash), Is.True);
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(mission.CompleteObjective(ObjectiveId.SweepTrash), Is.False, "already complete");

            var data = new GameplayMissionSaveData();
            mission.CaptureSaveData(data);
            var restored = CreateMission();
            Assert.That(restored.RestoreSaveData(data), Is.True);
            Assert.That(State(restored, ObjectiveId.SweepTrash).IsCompleted, Is.True, "saved like any completed objective");
        }

        // ── cola split ────────────────────────────────────────────────────────

        // Edit mode on purpose: switching scenes from a test prompts to save the open scene and blocks the Editor.
        [Test]
        public void ColaAppliesMoveAndItemUseSpeedSeparatelyAndOldSavesKeepOneMultiplier()
        {
            var player = new GameObject("ColaSplitPlayer");
            _owned.Add(player);
            player.AddComponent<CharacterController>();
            var movement = player.AddComponent<PlayerMovement>();
            var effects = player.AddComponent<PlayerEffectManager>();
            var link = new SerializedObject(effects);
            link.FindProperty("movement").objectReferenceValue = movement;
            link.ApplyModifiedPropertiesWithoutUndo();

            effects.ApplyCola(1f, 2f, 5f);   // the shop can
            Assert.That(movement.ExternalSpeedMultiplier, Is.EqualTo(1f).Within(0.001f), "no run boost");
            Assert.That(effects.InteractionSpeedMultiplier, Is.EqualTo(2f).Within(0.001f));

            var data = new GameplayEffectSaveData();
            effects.CaptureSaveData(data);
            Assert.That(data.interactionSpeedMultiplier, Is.EqualTo(2f).Within(0.001f));

            var old = new GameplayEffectSaveData { captured = true, speedMultiplier = 10f, colaRemainingSeconds = 5f };   // pre-split save
            Assert.That(effects.RestoreSaveData(old), Is.True);
            Assert.That(effects.SpeedMultiplier, Is.EqualTo(10f).Within(0.001f));
            Assert.That(effects.InteractionSpeedMultiplier, Is.EqualTo(10f).Within(0.001f), "old saves used one multiplier for both");
        }

        [Test]
        public void ColaCansCarryTheApprovedBalance()
        {
            var shop = AssetDatabase.LoadAssetAtPath<ItemDataSO>("Assets/_Project/Settings/Items/Buyables/ColaCan.asset").UseSettings;
            var special = AssetDatabase.LoadAssetAtPath<ItemDataSO>("Assets/_Project/Settings/Items/UsableItems/SpecialColaCan.asset");
            Assert.That(shop.ColaSpeedMultiplier, Is.EqualTo(1f).Within(0.001f));
            Assert.That(shop.ColaInteractionMultiplier, Is.EqualTo(2f).Within(0.001f));
            Assert.That(special.ItemId, Is.EqualTo("cola-special"));
            Assert.That(special.UseSettings.Kind, Is.EqualTo(ItemUseKind.ColaSpeed));
            Assert.That(special.UseSettings.ColaSpeedMultiplier, Is.EqualTo(5f).Within(0.001f));
            Assert.That(special.UseSettings.ColaInteractionMultiplier, Is.EqualTo(5f).Within(0.001f));
        }

        // ── webcam pen: confirm, then pinch ───────────────────────────────────

        /// <summary>A right hand, palm to the camera (0..1, y up): index raised, other fingers curled, thumb at
        /// <paramref name="thumbTip"/> (hand size, wrist to middle knuckle, is 0.2).</summary>
        static Vector2[] PenHand(Vector2 thumbTip) => new[]
        {
            new Vector2(0.5f, 0.2f),                                                                    // 0 wrist
            new Vector2(0.42f, 0.25f), new Vector2(0.38f, 0.3f), new Vector2(0.4f, 0.35f), thumbTip,    // thumb
            new Vector2(0.45f, 0.4f), new Vector2(0.45f, 0.48f), new Vector2(0.45f, 0.53f), new Vector2(0.45f, 0.58f), // index
            new Vector2(0.5f, 0.4f), new Vector2(0.5f, 0.46f), new Vector2(0.51f, 0.42f), new Vector2(0.5f, 0.38f),     // middle
            new Vector2(0.55f, 0.39f), new Vector2(0.55f, 0.45f), new Vector2(0.555f, 0.41f), new Vector2(0.55f, 0.37f), // ring
            new Vector2(0.6f, 0.37f), new Vector2(0.6f, 0.42f), new Vector2(0.6f, 0.39f), new Vector2(0.6f, 0.36f),     // little
        };

        static readonly Vector2[] Pointing = PenHand(new Vector2(0.45f, 0.36f));   // thumb tucked: gap 1.1 hands
        static readonly Vector2[] Pinched = PenHand(new Vector2(0.46f, 0.57f));    // tips touching: gap 0.07
        static readonly Vector2[] Loose = PenHand(new Vector2(0.45f, 0.49f));      // opening: gap 0.45 (firm < 0.4 < exit)

        static SigilPenGesture.Change Feed(SigilPenGesture pen, Vector2[] hand, ref float time, int frames = 1)
        {
            var change = SigilPenGesture.Change.None;
            for (int i = 0; i < frames; i++)
            {
                time += 1f / 30f;
                var step = pen.Observe(hand, 1f, time);
                if (step != SigilPenGesture.Change.None) change = step;
            }
            return change;
        }

        static SigilPenGesture ReadyPen(ref float time)
        {
            var pen = new SigilPenGesture();
            Feed(pen, Pointing, ref time, 15);
            Assert.That(pen.Phase, Is.EqualTo(PenPhase.Ready), "a raised index held ~0.35 s confirms the pen");
            return pen;
        }

        [Test]
        public void PenPinchWithoutConfirmationNeverDraws()
        {
            var pen = new SigilPenGesture();
            float time = 0f;
            Assert.That(Feed(pen, Pinched, ref time, 60), Is.EqualTo(SigilPenGesture.Change.None));
            Assert.That(pen.Phase, Is.EqualTo(PenPhase.Idle));
        }

        [Test]
        public void PenRaisedIndexThenPinchStartsAFirmStroke()
        {
            float time = 0f;
            var pen = ReadyPen(ref time);
            Assert.That(Feed(pen, Pinched, ref time, 2), Is.EqualTo(SigilPenGesture.Change.StrokeStarted));
            Assert.That(pen.Phase, Is.EqualTo(PenPhase.Drawing));
            Assert.That(pen.Firm, Is.True);
        }

        [Test]
        public void PenOpeningEndsTheStrokeAtOnceAndNeedsANewConfirmation()
        {
            float time = 0f;
            var pen = ReadyPen(ref time);
            Feed(pen, Pinched, ref time, 5);
            Assert.That(Feed(pen, Pointing, ref time), Is.EqualTo(SigilPenGesture.Change.StrokeEnded), "one open frame lifts the pen");
            Assert.That(pen.Phase, Is.Not.EqualTo(PenPhase.Drawing));
            Assert.That(Feed(pen, Pinched, ref time, 10), Is.EqualTo(SigilPenGesture.Change.None), "no stroke without a new confirmation");
        }

        [Test]
        public void PenLoosePinchKeepsNoInkAndSoonEndsTheStroke()
        {
            float time = 0f;
            var pen = ReadyPen(ref time);
            Feed(pen, Pinched, ref time, 5);
            Assert.That(Feed(pen, Loose, ref time), Is.EqualTo(SigilPenGesture.Change.None));
            Assert.That(pen.Firm, Is.False, "ink taken while the fingers open is not kept");
            Assert.That(Feed(pen, Loose, ref time, 8), Is.EqualTo(SigilPenGesture.Change.StrokeEnded));
        }

        [Test]
        public void PenLosingTheHandEndsTheStroke()
        {
            float time = 0f;
            var pen = ReadyPen(ref time);
            Feed(pen, Pinched, ref time, 3);
            Assert.That(pen.ObserveNoHand(time + 0.1f), Is.EqualTo(SigilPenGesture.Change.None), "a short dropout is bridged");
            Assert.That(pen.ObserveNoHand(time + 0.5f), Is.EqualTo(SigilPenGesture.Change.StrokeEnded));
        }

        // ── held-item sway ────────────────────────────────────────────────────

        [Test]
        public void SoftLimitIsLinearThenEasesIntoTheLimitWithoutAKink()
        {
            Assert.That(SwayMath.SoftLimit(2f, 8f), Is.EqualTo(2f).Within(1e-5f));
            Assert.That(SwayMath.SoftLimit(-3f, 8f), Is.EqualTo(-3f).Within(1e-5f));
            Assert.That(SwayMath.SoftLimit(100f, 8f), Is.InRange(7.99f, 8f));
            float previous = 0f, previousSlope = 1f;
            for (float x = 0.05f; x < 30f; x += 0.05f)
            {
                float y = SwayMath.SoftLimit(x, 8f);
                float slope = (y - previous) / 0.05f;
                Assert.That(y, Is.GreaterThanOrEqualTo(previous), "monotonic");
                Assert.That(previousSlope - slope, Is.LessThan(0.05f), $"no sudden drop in slope at {x}");
                previous = y;
                previousSlope = slope;
            }
        }

        // ── GPU frame sampling ────────────────────────────────────────────────

        /// <summary>
        /// The GPU crop (HandImageSample.compute) must feed the hand models the same tensor as the CPU crop used on the
        /// phone. Drives HandLandmarkDetector.Sample directly: awaiting model readbacks does not complete in edit mode.
        /// </summary>
        [Test]
        public void GpuFrameSamplingMatchesTheCpuPath()
        {
            if (!SystemInfo.supportsComputeShaders) Assert.Ignore("No compute shaders on this device.");
            var detectorAsset = AssetDatabase.LoadAssetAtPath<ModelAsset>("Assets/_Project/AR/Models/hand_detector.onnx");
            var landmarkerAsset = AssetDatabase.LoadAssetAtPath<ModelAsset>("Assets/_Project/AR/Models/hand_landmarks_detector.onnx");
            var anchors = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/_Project/AR/Models/hand_anchors.csv");
            var sampler = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/_Project/Shaders/HandImageSample.compute");

            const int w = 320, h = 240, size = 224;
            var texture = new Texture2D(w, h, TextureFormat.RGB24, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var rgb = new byte[w * h * 3];
            var rgba = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    byte r = (byte)(128 + 100 * Mathf.Sin(x * 0.05f)), g = (byte)(128 + 100 * Mathf.Cos(y * 0.07f)), b = (byte)((x * 3 + y) % 256);
                    rgb[3 * i] = r; rgb[3 * i + 1] = g; rgb[3 * i + 2] = b;
                    rgba[4 * i] = r; rgba[4 * i + 1] = g; rgba[4 * i + 2] = b; rgba[4 * i + 3] = 255;
                }
            texture.LoadRawTextureData(rgb);
            texture.Apply(false);

            // A rotated, scaled crop that also reaches outside the frame (must come out black).
            float angle = 0.5f, scale = 1.4f, c = Mathf.Cos(angle) * scale, s = Mathf.Sin(angle) * scale;
            var m = new Unity.Mathematics.float2x3(c, -s, 120f, s, c, -40f);

            var detector = new HandLandmarkDetector(detectorAsset, landmarkerAsset, anchors, BackendType.GPUCompute, sampler);
            var gpuTensor = new Tensor<float>(new TensorShape(1, size, size, 3));
            var cpuTensor = new Tensor<float>(new TensorShape(1, size, size, 3));
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(HandLandmarkDetector);
            MethodInfo sample = type.GetMethod("Sample", flags);
            try
            {
                type.GetField("_width", flags).SetValue(detector, w);
                type.GetField("_height", flags).SetValue(detector, h);
                type.GetField("_texture", flags).SetValue(detector, texture);
                sample.Invoke(detector, new object[] { gpuTensor, new float[size * size * 3], size, m });
                type.GetField("_texture", flags).SetValue(detector, null);
                type.GetField("_rgba", flags).SetValue(detector, rgba);
                sample.Invoke(detector, new object[] { cpuTensor, new float[size * size * 3], size, m });

                using var gpu = gpuTensor.ReadbackAndClone();
                using var cpu = cpuTensor.ReadbackAndClone();
                float worst = 0f;
                int black = 0;
                for (int i = 0; i < size * size * 3; i++)
                {
                    worst = Mathf.Max(worst, Mathf.Abs(gpu[i] - cpu[i]));
                    if (cpu[i] == 0f) black++;
                }
                Assert.That(black, Is.GreaterThan(1000), "the crop should reach outside the frame");
                Assert.That(worst, Is.LessThan(0.02f), "largest GPU/CPU difference (0..1 colour)");
            }
            finally
            {
                gpuTensor.Dispose();
                cpuTensor.Dispose();
                detector.Dispose();
                Object.DestroyImmediate(texture);
            }
        }
    }
}
