using System.Collections.Generic;
using NightShiftJanitor.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace NightShiftJanitor.EditorTools
{
    /// <summary>
    /// Builds the security guard's Walk clip (Sec_Walk) on his own generic rig, from gait measurements of a normal adult
    /// walk scaled to this model (leg 1.30 units at his 1.7 scale, about 1.47 units per real metre):
    /// - a brisk 128 steps/min (0.94 s cycle) with a 1.22 unit step, i.e. ~1.75 m/s real; the clip covers
    ///   <see cref="GuardPresentation.WalkClipSpeed"/> per second, so playback at that ground speed cannot slide;
    /// - each foot lands on the heel (toes up 14°), rolls flat, lifts the heel from 34% of the cycle and pushes off the
    ///   toes (40°) at 60% (stance), then swings forward with ~70° of knee bend, the foot lifted 0.15 units early in the swing;
    /// - the feet are placed by IK on a floor moving back at that speed, the stance foot planted (no skating);
    /// - the hips dip at double support and rise over the stance leg (0.08 units, ~5 cm real), sway toward the stance leg, turn ±5°
    ///   with the forward leg and drop ±3° on the swing side; the chest turns the other way and leans 4° into the walk;
    /// - the head stays level (gaze stable);
    /// - the arms hang relaxed and swing opposite the legs, 18° forward to 14° back, the elbow bending a little more as
    ///   the arm comes forward, a beat behind the legs.
    /// The left (.L) leg lands at 0 and the right at 0.5, which the guard's footstep audio listens for.
    /// </summary>
    public static class GuardWalkClipBuilder
    {
        private const string ModelPath = "Assets/_Project/Models/Characters/security_guard_v8.fbx";
        private const string ClipPath = "Assets/_Project/Animations/CharactersAnim/Security/Sec_Walk.anim";
        private const float GuardScale = 1.7f;
        private const int Samples = 32;

        private const float CycleSeconds = .94f;
        private const float DutyFactor = .6f, HeelOff = .34f, HeelRocker = .08f;
        private const float HeelStrikePitch = 14f, PushOffPitch = 40f, FootLift = .15f, StepWidth = .9f;
        /// <summary>How far ahead of the hip joint the ankle lands, and the stance knee's least bend (as reach).</summary>
        private const float HeelStrikeAhead = .52f, StanceReach = .985f;
        private const float PelvisYaw = 5f, PelvisList = 3f, PelvisSway = .035f, TorsoCounter = 1.8f, TorsoLean = 4f;
        private const float ArmForward = 18f, ArmBack = 14f, ArmAbduction = 5f, ElbowBack = 12f, ElbowForward = 28f, ArmLag = .04f;

        // The relaxed hanging arm (UpperArm, Forearm, Hand local rotations, under the bind-pose shoulder): the model's
        // bind pose has the arms crossed, so the twist of a hanging arm (palms to the thighs) is kept here.
        private static readonly Quaternion[] HangL =
        {
            new Quaternion(-0.5354404f, -0.401968271f, 0.3769784f, 0.6400097f),
            new Quaternion(-0.136356682f, -0.0667286962f, -0.0206305329f, 0.988194644f),
            new Quaternion(0.0114708636f, -0.07163615f, 0.002680945f, 0.997361243f),
        };
        private static readonly Quaternion[] HangR =
        {
            new Quaternion(-0.49090296f, 0.410839f, -0.373883843f, 0.6711457f),
            new Quaternion(-0.127697587f, 0.07768325f, 0.05207734f, 0.987393856f),
            new Quaternion(0.0105750449f, 0.07109792f, -0.00518876873f, 0.9973998f),
        };

        private static readonly string[] Keyed =
        {
            "Hips", "Spine", "Chest", "Neck", "Head", "Shoulder.L", "Shoulder.R", "UpperArm.L", "Forearm.L", "Hand.L",
            "UpperArm.R", "Forearm.R", "Hand.R", "Thigh.L", "Shin.L", "Foot.L", "Thigh.R", "Shin.R", "Foot.R",
        };

        [MenuItem("Tools/Night Shift Janitor/Animation/Build Guard Walk Clip")]
        public static void BuildFromMenu() => Debug.Log(Build());

        public static string Build()
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (clip == null || model == null) return "Missing " + (clip == null ? ClipPath : ModelPath);
            Scene scene = EditorSceneManager.NewPreviewScene();
            var rig = (GameObject)Object.Instantiate(model);
            try
            {
                SceneManager.MoveGameObjectToScene(rig, scene);
                rig.transform.localScale = Vector3.one * GuardScale;
                var gait = new Gait(rig.transform);
                var frames = gait.Build();
                Write(clip, rig.transform, gait, frames);
                return $"Built {ClipPath}: {CycleSeconds:F2}s cycle, {GuardPresentation.WalkClipSpeed:F2} units/s, " +
                       $"hips bob {gait.Bob:F3}, worst foot miss {gait.WorstMiss:F3}.";
            }
            finally
            {
                Object.DestroyImmediate(rig);
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void Write(AnimationClip clip, Transform root, Gait gait, List<Dictionary<Transform, (Vector3, Quaternion)>> frames)
        {
            clip.ClearCurves();
            clip.frameRate = 30f;
            float dt = CycleSeconds / Samples;
            foreach (string name in Keyed)
            {
                Transform bone = gait.Bone(name);
                string path = AnimationUtility.CalculateTransformPath(bone, root);
                var rotation = new Vector4[Samples];
                Quaternion previous = frames[0][bone].Item2;
                for (int i = 0; i < Samples; i++)
                {
                    Quaternion q = frames[i][bone].Item2;
                    if (Quaternion.Dot(q, previous) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    previous = q;
                    rotation[i] = new Vector4(q.x, q.y, q.z, q.w);
                }
                // Keep the loop seam on the same quaternion hemisphere as the first key.
                if (Vector4.Dot(rotation[Samples - 1], rotation[0]) < 0f)
                    for (int i = 0; i < Samples; i++) rotation[i] = -rotation[i];
                string[] axes = { "x", "y", "z", "w" };
                for (int a = 0; a < 4; a++)
                    SetLoop(clip, path, "m_LocalRotation." + axes[a], i => rotation[i][a], dt);
                if (name == "Hips")
                    for (int a = 0; a < 3; a++)
                    {
                        int axis = a;
                        SetLoop(clip, path, "m_LocalPosition." + axes[a], i => frames[i][bone].Item1[axis], dt);
                    }
            }
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.stopTime = CycleSeconds;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            clip.EnsureQuaternionContinuity();
            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssets();
        }

        /// <summary>A looping curve with Catmull-Rom slopes that wrap around the seam (no hitch at the loop).</summary>
        private static void SetLoop(AnimationClip clip, string path, string property, System.Func<int, float> value, float dt)
        {
            var keys = new Keyframe[Samples + 1];
            for (int i = 0; i <= Samples; i++)
            {
                float v = value(i % Samples);
                float slope = (value((i + 1) % Samples) - value((i + Samples - 1) % Samples)) / (2f * dt);
                keys[i] = new Keyframe(i * dt, v, slope, slope);
            }
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), property), new AnimationCurve(keys));
        }

        private sealed class Gait
        {
            private readonly Dictionary<string, Transform> bones = new();
            private readonly Dictionary<Transform, (Vector3, Quaternion)> bind = new();
            private readonly Leg[] legs;
            private readonly float stride = GuardPresentation.WalkClipSpeed * CycleSeconds;
            private readonly Vector3 hipsBind;
            private readonly Quaternion neckBind, headBind, hipsRotationBind;
            public float Bob { get; private set; }
            public float WorstMiss { get; private set; }

            private sealed class Leg
            {
                public Transform Thigh, Shin, Foot, Toe;
                public float Side, Phase, Upper, Lower, AnkleX, AnkleHeight, X0;
                public Vector3 HeelToAnkle, ToeToAnkle, FootDirection;
            }

            public Gait(Transform root)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    bones[t.name] = t;
                    bind[t] = (t.localPosition, t.localRotation);
                }
                hipsBind = Bone("Hips").position;
                hipsRotationBind = Bone("Hips").rotation;
                neckBind = Bone("Neck").rotation;
                headBind = Bone("Head").rotation;
                legs = new[] { MakeLeg("L", 0f), MakeLeg("R", .5f) };
            }

            public Transform Bone(string name) => bones[name];

            private Leg MakeLeg(string side, float phase)
            {
                Transform thigh = Bone("Thigh." + side), shin = Bone("Shin." + side), foot = Bone("Foot." + side);
                Vector3 ankle = foot.position, toe = Bone("Foot." + side + "_end").position;
                // The sole: the toe tip's height; the heel sits under and a little behind the ankle.
                Vector3 heel = new Vector3(ankle.x, toe.y, ankle.z - .07f);
                var leg = new Leg
                {
                    Thigh = thigh, Shin = shin, Foot = foot, Toe = Bone("Foot." + side + "_end"), Phase = phase,
                    Side = Mathf.Sign(ankle.x),
                    Upper = Vector3.Distance(thigh.position, shin.position),
                    Lower = Vector3.Distance(shin.position, ankle),
                    AnkleX = ankle.x, AnkleHeight = ankle.y,
                    HeelToAnkle = ankle - heel,
                    ToeToAnkle = ankle - toe,
                    FootDirection = (toe - ankle).normalized,
                };
                // The heel lands with the ankle HeelStrikeAhead in front of the hip joint.
                leg.X0 = thigh.position.z + HeelStrikeAhead - Pitch(leg.HeelToAnkle, HeelStrikePitch).z;
                return leg;
            }

            /// <summary>Rotates about the character's right axis; positive lifts the toes.</summary>
            private static Vector3 Pitch(Vector3 v, float degrees) => Quaternion.AngleAxis(-degrees, Vector3.right) * v;

            private static float Smooth(float t) => t * t * (3f - 2f * Mathf.Clamp01(t));

            /// <summary>The planted foot: heel strike, flat, heel rise onto the toes. The floor moves back one stride per cycle.</summary>
            private (Vector3 ankle, float pitch) Stance(Leg leg, float q)
            {
                float ground = leg.X0 - stride * q;
                var heel = new Vector3(leg.AnkleX, leg.AnkleHeight - leg.HeelToAnkle.y, ground);
                if (q < HeelRocker)
                {
                    float pitch = HeelStrikePitch * (1f - Smooth(q / HeelRocker));
                    return (heel + Pitch(leg.HeelToAnkle, pitch), pitch);
                }
                if (q < HeelOff) return (heel + leg.HeelToAnkle, 0f);
                // Toes stay where the flat foot put them while the heel comes up.
                Vector3 toe = heel + leg.HeelToAnkle - leg.ToeToAnkle;
                float t = (q - HeelOff) / (DutyFactor - HeelOff);
                float rise = -PushOffPitch * t * t;
                return (toe + Pitch(leg.ToeToAnkle, rise), rise);
            }

            private (Vector3 ankle, float pitch) Target(Leg leg, float phase)
            {
                float q = Mathf.Repeat(phase - leg.Phase, 1f);
                (Vector3 ankle, float pitch) pose;
                if (q <= DutyFactor) pose = Stance(leg, q);
                else
                {
                    var from = Stance(leg, DutyFactor);
                    var to = Stance(leg, 0f);
                    float s = (q - DutyFactor) / (1f - DutyFactor);
                    float travel = s * s * s * (10f - 15f * s + 6f * s * s);
                    // Minimum-jerk travel forward; the lift peaks early so the toes clear the floor after push-off.
                    var ankle = new Vector3(from.ankle.x, Mathf.Lerp(from.ankle.y, to.ankle.y, s) + FootLift * Mathf.Sin(Mathf.PI * Mathf.Pow(s, .75f)),
                        Mathf.Lerp(from.ankle.z, to.ankle.z, travel));
                    pose = (ankle, Mathf.Lerp(from.pitch, to.pitch, Smooth(Mathf.Clamp01(s / .6f))));
                }
                pose.ankle.x *= StepWidth;
                return pose;
            }

            private void Reset()
            {
                foreach (var pair in bind) pair.Key.SetLocalPositionAndRotation(pair.Value.Item1, pair.Value.Item2);
            }

            private void PosePelvis(float phase, float drop)
            {
                float a = phase * Mathf.PI * 2f, side = legs[0].Side;
                Transform hips = Bone("Hips");
                // The forward leg's hip comes forward; the swing side drops; the weight shifts over the stance foot.
                float yaw = -side * PelvisYaw * Mathf.Cos(a), list = side * PelvisList * Mathf.Sin(a);
                hips.SetPositionAndRotation(hipsBind + new Vector3(side * PelvisSway * Mathf.Sin(a), drop, 0f),
                    Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(list, Vector3.forward) * hipsRotationBind);
                // Shoulders turn against the hips, the torso leans into the walk and stays level.
                foreach (string name in new[] { "Spine", "Chest" })
                {
                    Transform t = Bone(name);
                    t.rotation = Quaternion.AngleAxis(-yaw * TorsoCounter * .5f, Vector3.up) *
                                 Quaternion.AngleAxis(-list * .5f, Vector3.forward) *
                                 Quaternion.AngleAxis(TorsoLean * .5f, Vector3.right) * t.rotation;
                }
                // A walker keeps the gaze level: the neck takes up half the torso's motion, the head the rest.
                Bone("Neck").rotation = Quaternion.Slerp(Bone("Neck").rotation, neckBind, .5f);
                Bone("Head").rotation = headBind;
            }

            /// <summary>Lowest the hip joints must sit for every planted foot to reach the floor with a slightly bent knee.</summary>
            private float RequiredDrop(float phase)
            {
                Reset();
                PosePelvis(phase, 0f);
                float drop = 0f;
                foreach (var leg in legs)
                {
                    float q = Mathf.Repeat(phase - leg.Phase, 1f);
                    if (q > HeelOff) continue;   // on the toes the knee bends to let the heel rise
                    Vector3 joint = leg.Thigh.position, ankle = Target(leg, phase).ankle;
                    float reach = (leg.Upper + leg.Lower) * StanceReach;
                    float across = Vector3.ProjectOnPlane(ankle - joint, Vector3.up).magnitude;
                    float height = ankle.y + Mathf.Sqrt(Mathf.Max(0f, reach * reach - across * across));
                    drop = Mathf.Min(drop, height - joint.y);
                }
                return drop;
            }

            public List<Dictionary<Transform, (Vector3, Quaternion)>> Build()
            {
                var drops = new float[Samples];
                for (int i = 0; i < Samples; i++) drops[i] = RequiredDrop(i / (float)Samples);
                // The hips ride a smooth arc: lowest as each heel lands (both feet down), highest over the stance leg.
                float top = drops[Samples / 4], bottom = Mathf.Min(drops[0], drops[Samples / 2]);
                for (int i = 0; i < Samples; i++)
                {
                    float arc = top - (top - bottom) * (.5f + .5f * Mathf.Cos(i / (float)Samples * Mathf.PI * 4f));
                    drops[i] = Mathf.Min(drops[i], arc);
                }
                float high = float.MinValue, low = float.MaxValue;
                foreach (float d in drops) { high = Mathf.Max(high, d); low = Mathf.Min(low, d); }
                Bob = high - low;

                var frames = new List<Dictionary<Transform, (Vector3, Quaternion)>>();
                for (int i = 0; i < Samples; i++)
                {
                    float phase = i / (float)Samples;
                    Reset();
                    PosePelvis(phase, drops[i]);
                    foreach (var leg in legs)
                    {
                        var target = Target(leg, phase);
                        SolveLeg(leg, target.ankle);
                        WorstMiss = Mathf.Max(WorstMiss, Vector3.Distance(leg.Foot.position, target.ankle));
                        leg.Foot.rotation = Quaternion.FromToRotation(leg.Toe.position - leg.Foot.position,
                            Pitch(leg.FootDirection, target.pitch)) * leg.Foot.rotation;
                    }
                    PoseArm("L", HangL, phase);
                    PoseArm("R", HangR, phase);
                    var frame = new Dictionary<Transform, (Vector3, Quaternion)>();
                    foreach (string name in Keyed) frame[Bone(name)] = (Bone(name).localPosition, Bone(name).localRotation);
                    frames.Add(frame);
                }
                return frames;
            }

            private static void SolveLeg(Leg leg, Vector3 goal)
            {
                Vector3 origin = leg.Thigh.position, delta = goal - origin;
                float a = leg.Upper, b = leg.Lower;
                float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + .001f, a + b - .001f);
                Vector3 direction = delta.normalized;
                // The knee bends forward and a touch outward, over the foot.
                Vector3 bend = Vector3.ProjectOnPlane(Vector3.forward + Vector3.right * (leg.Side * .1f), direction).normalized;
                float along = (a * a + distance * distance - b * b) / (2f * distance);
                Vector3 knee = origin + direction * along + bend * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
                leg.Thigh.rotation = Quaternion.FromToRotation(leg.Shin.position - origin, knee - origin) * leg.Thigh.rotation;
                leg.Shin.rotation = Quaternion.FromToRotation(leg.Foot.position - leg.Shin.position, goal - leg.Shin.position) * leg.Shin.rotation;
            }

            private void PoseArm(string side, Quaternion[] hang, float phase)
            {
                Transform upper = Bone("UpperArm." + side), fore = Bone("Forearm." + side), hand = Bone("Hand." + side);
                upper.localRotation = hang[0];
                fore.localRotation = hang[1];
                hand.localRotation = hang[2];
                // The arm swings back as the same-side leg comes forward (it lands at its leg's phase), a beat late.
                float legPhase = side == "L" ? legs[0].Phase : legs[1].Phase;
                float swing = Mathf.Cos((phase - legPhase - ArmLag) * Mathf.PI * 2f);   // 1 = fully back
                float angle = Mathf.Lerp(ArmForward, -ArmBack, (swing + 1f) * .5f);
                float outward = Mathf.Sign(upper.position.x - Bone("Chest").position.x);
                Vector3 arm = Vector3.RotateTowards(Vector3.down, angle >= 0f ? Vector3.forward : Vector3.back, Mathf.Abs(angle) * Mathf.Deg2Rad, 0f);
                arm = Vector3.RotateTowards(arm, Vector3.right * outward, ArmAbduction * Mathf.Deg2Rad, 0f);
                upper.rotation = Quaternion.FromToRotation(fore.position - upper.position, arm) * upper.rotation;
                float elbow = Mathf.Lerp(ElbowForward, ElbowBack, (swing + 1f) * .5f);
                Vector3 forearm = Vector3.RotateTowards(arm, Vector3.forward, elbow * Mathf.Deg2Rad, 0f);
                fore.rotation = Quaternion.FromToRotation(hand.position - fore.position, forearm) * fore.rotation;
            }
        }
    }
}
