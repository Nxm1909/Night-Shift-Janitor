using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NightShiftJanitor.EditorTools
{
    /// <summary>
    /// Builds the main character's crouch and cart-push clips on his own rig, and adds them to his controller.
    /// The clips are posed bone by bone on the model, then stored as humanoid muscles like the imported clips.
    ///
    /// Crouch, measured against the model's own clips: the deepest PickUp frame bends the knees to ~100° and the
    /// hips to ~100° with the torso 44° forward. The crouch goes a little deeper in the legs and stays more upright:
    /// thighs 88° forward (near level), knees bent 120° more than standing, torso 22° forward with the head brought
    /// back level, so the eyes come down about a third and the capsule shrinks to 2.0 from 3.06.
    /// Cart push: the held two-hand PushDoor pose (arms forward, torso leaning in); hand IK finishes it on the handle.
    /// </summary>
    public static class MainCharPoseClipBuilder
    {
        private const string FbxPath = "Assets/_Project/Models/Characters/CHR_MainChar_Unity.fbx";
        private const string Folder = "Assets/_Project/Animations/CharactersAnim/MainChar";
        private const string ControllerPath = Folder + "/MainCharController.controller";
        private const string CrouchIdlePath = Folder + "/AN_MainChar_CrouchIdle.anim";
        private const string CrouchWalkPath = Folder + "/AN_MainChar_CrouchWalk.anim";
        private const string PushCartPath = Folder + "/AN_MainChar_PushCart.anim";

        private const float CrouchThigh = 88f, CrouchKnee = 120f, CrouchLean = 22f;
        private const float WalkCycleSeconds = 1.1f, WalkArmSwing = 10f;
        /// <summary>Half a step (foot ahead of / behind its crouch spot), swing foot clearance and the hips' dip, in model units.</summary>
        private const float WalkHalfStride = .28f, WalkFootLift = .1f, WalkHipsDip = .025f;
        /// <summary>Animator "Speed" (planar speed / 7) of a crouch walk: walk 4 × 0.45.</summary>
        private const float CrouchWalkSpeedParam = 4f * .45f / 7f;

        [MenuItem("Tools/Night Shift Janitor/Animation/Build Crouch and Cart Push Clips")]
        public static void BuildFromMenu() => Debug.Log(Build());

        public static string Build()
        {
            var rig = new Rig();
            try
            {
                AnimationClip idle = rig.Clip("AN_MainChar_Idle");
                AnimationClip pickUp = rig.Clip("AN_MainChar_PickUp");
                AnimationClip pushDoor = rig.Clip("AN_MainChar_PushDoor_2Hand");
                if (idle == null || pickUp == null || pushDoor == null) return "Missing source clips on " + FbxPath;
                HashSet<string> bindings = new(AnimationUtility.GetCurveBindings(idle).Select(b => b.propertyName));

                // Crouch idle: the held crouch with a slow breath in the chest.
                var idleKeys = new List<(float, HumanPose)>();
                for (int k = 0; k <= 2; k++)
                {
                    rig.Reset(idle);
                    PoseCrouch(rig, false, 0f, k == 1 ? 1.5f : 0f);
                    idleKeys.Add((k * 1.5f, rig.Capture()));
                }
                AnimationClip crouchIdle = WriteClip(CrouchIdlePath, "AN_MainChar_CrouchIdle", idleKeys, bindings, pickUp, true);

                // Crouch walk: left foot lands at 0, right at 0.5 (the footstep audio listens at those phases).
                // The hips keep the still crouch's height; each knee bends just enough for its foot to reach the floor.
                rig.Reset(idle);
                PoseCrouch(rig, false, 0f, 0f);
                rig.CrouchHips = rig.Bone(HumanBodyBones.Hips).position;
                rig.CrouchFootForward = Vector3.Dot(rig.Bone(HumanBodyBones.LeftFoot).position - rig.CrouchHips, rig.Forward);
                var walkKeys = new List<(float, HumanPose)>();
                const int steps = 12;
                for (int k = 0; k <= steps; k++)
                {
                    rig.Reset(idle);
                    PoseCrouch(rig, true, k % steps / (float)steps, 0f);
                    walkKeys.Add((WalkCycleSeconds * k / steps, rig.Capture()));
                }
                AnimationClip crouchWalk = WriteClip(CrouchWalkPath, "AN_MainChar_CrouchWalk", walkKeys, bindings, pickUp, true);

                // Cart push: the two-hand door push at its fullest reach, held.
                float best = 0f, reach = float.MinValue;
                for (float t = 0f; t <= pushDoor.length; t += 1f / 30f)
                {
                    rig.Reset(pushDoor, t);
                    float r = Vector3.Dot(rig.Bone(HumanBodyBones.LeftHand).position + rig.Bone(HumanBodyBones.RightHand).position -
                                          2f * rig.Bone(HumanBodyBones.Chest).position, rig.Forward);
                    if (r > reach) { reach = r; best = t; }
                }
                var pushKeys = new List<(float, HumanPose)>();
                for (int k = 0; k <= 2; k++)
                {
                    rig.Reset(pushDoor, best);
                    // A little more weight into the handle, breathing with the effort.
                    // The handle sits at the hands' hanging height for this tall rig, so he bends over it and
                    // reaches down; head brought back up to look where the cart goes.
                    rig.Bend(HumanBodyBones.Spine, 10f + (k == 1 ? 1.5f : 0f));
                    rig.Bend(HumanBodyBones.Chest, 8f);
                    rig.Bend(HumanBodyBones.Neck, -8f);
                    rig.Raise(HumanBodyBones.LeftUpperArm, -35f);
                    rig.Raise(HumanBodyBones.RightUpperArm, -35f);
                    pushKeys.Add((k * 1f, rig.Capture()));
                }
                AnimationClip pushCart = WriteClip(PushCartPath, "AN_MainChar_PushCart", pushKeys, bindings, pickUp, true);

                string controller = WireController(crouchIdle, crouchWalk, pushCart);
                AssetDatabase.SaveAssets();
                return $"Built crouch idle/walk and cart push (door push pose at {best:F2}s). {controller}";
            }
            finally { rig.Dispose(); }
        }

        /// <param name="phase">Walk cycle 0..1 (ignored for the still crouch).</param>
        private static void PoseCrouch(Rig rig, bool walking, float phase, float breath)
        {
            float a = phase * Mathf.PI * 2f;
            if (walking)
            {
                // Lowest just after each foot lands, back up as it passes under the hips.
                rig.Bone(HumanBodyBones.Hips).position = rig.CrouchHips + Vector3.down * (WalkHipsDip * .5f * (1f + Mathf.Cos(2f * a)));
                rig.Twist(HumanBodyBones.Hips, 4f * Mathf.Cos(a));
                rig.Twist(HumanBodyBones.Spine, -3f * Mathf.Cos(a));
                // Each foot slides from ahead to behind on the floor, then swings forward lifted; the left lands at 0.
                rig.LegTo(true, rig.CrouchFootForward + WalkHalfStride * Mathf.Cos(a), WalkFootLift * Mathf.Max(0f, -Mathf.Sin(a)));
                rig.LegTo(false, rig.CrouchFootForward - WalkHalfStride * Mathf.Cos(a), WalkFootLift * Mathf.Max(0f, Mathf.Sin(a)));
            }
            else
            {
                rig.Leg(true, CrouchThigh, CrouchKnee);
                rig.Leg(false, CrouchThigh, CrouchKnee);
            }
            rig.Bend(HumanBodyBones.Spine, CrouchLean * .5f + breath * .5f);
            rig.Bend(HumanBodyBones.Chest, CrouchLean * .5f + breath * .5f);
            // Head back up so the eyes look ahead, not at the floor.
            rig.Bend(HumanBodyBones.Neck, -CrouchLean * .45f);
            rig.Bend(HumanBodyBones.Head, -CrouchLean * .35f);
            // Arms loose in front of the knees, swinging against the legs.
            float arm = walking ? WalkArmSwing * Mathf.Cos(a) : 0f;
            rig.Raise(HumanBodyBones.LeftUpperArm, 14f - arm);
            rig.Raise(HumanBodyBones.RightUpperArm, 14f + arm);
            rig.Raise(HumanBodyBones.LeftLowerArm, 22f);
            rig.Raise(HumanBodyBones.RightLowerArm, 22f);
            if (!walking) rig.PlantFeet();
        }

        private static AnimationClip WriteClip(string path, string name, List<(float Time, HumanPose Pose)> keys,
            HashSet<string> bindings, AnimationClip settingsFrom, bool loop)
        {
            var clip = new AnimationClip { name = name, frameRate = 30f };
            void Curve(string property, Func<HumanPose, float> value)
            {
                var curve = new AnimationCurve(keys.Select(k => new Keyframe(k.Time, value(k.Pose))).ToArray());
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), property), curve);
            }
            Curve("RootT.x", p => p.bodyPosition.x);
            Curve("RootT.y", p => p.bodyPosition.y);
            Curve("RootT.z", p => p.bodyPosition.z);
            Curve("RootQ.x", p => p.bodyRotation.x);
            Curve("RootQ.y", p => p.bodyRotation.y);
            Curve("RootQ.z", p => p.bodyRotation.z);
            Curve("RootQ.w", p => p.bodyRotation.w);
            for (int m = 0; m < HumanTrait.MuscleCount; m++)
            {
                string property = MuscleProperty(HumanTrait.MuscleName[m]);
                if (!bindings.Contains(property)) continue;
                int index = m;
                Curve(property, p => p.muscles[index]);
            }
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(settingsFrom);
            settings.loopTime = loop;
            settings.loopBlend = false;
            settings.stopTime = keys[keys.Count - 1].Time;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing == null) { AssetDatabase.CreateAsset(clip, path); return clip; }
            EditorUtility.CopySerialized(clip, existing);   // same GUID, so the controller keeps its reference
            Object.DestroyImmediate(clip);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>"Left Index 2 Stretched" is stored in clips as "LeftHand.Index.2 Stretched".</summary>
        private static string MuscleProperty(string muscle)
        {
            foreach (string side in new[] { "Left", "Right" })
                foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    string prefix = side + " " + finger + " ";
                    if (muscle.StartsWith(prefix, StringComparison.Ordinal))
                        return side + "Hand." + finger + "." + muscle.Substring(prefix.Length);
                }
            return muscle;
        }

        private static string WireController(AnimationClip crouchIdle, AnimationClip crouchWalk, AnimationClip pushCart)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) return "No controller at " + ControllerPath;
            if (controller.parameters.All(p => p.name != "Crouch"))
                controller.AddParameter("Crouch", AnimatorControllerParameterType.Bool);

            // Base layer: crouch locomotion beside the standing one.
            AnimatorStateMachine baseMachine = controller.layers[0].stateMachine;
            foreach (ChildAnimatorState old in baseMachine.states.Where(s => s.state.name == "CrouchLocomotion").ToArray())
            {
                if (old.state.motion is BlendTree oldTree) AssetDatabase.RemoveObjectFromAsset(oldTree);
                baseMachine.RemoveState(old.state);
            }
            AnimatorState locomotion = baseMachine.states.First(s => s.state.name == "Locomotion").state;
            AnimatorState crouch = controller.CreateBlendTreeInController("CrouchLocomotion", out BlendTree tree, 0);
            tree.name = "CrouchLocomotion";
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = "Speed";
            tree.useAutomaticThresholds = false;
            tree.AddChild(crouchIdle, 0f);
            tree.AddChild(crouchWalk, CrouchWalkSpeedParam);
            tree.AddChild(crouchWalk, CrouchWalkSpeedParam * 2.2f);
            ChildMotion[] children = tree.children;
            children[2].timeScale = 2.2f;   // pushed faster than a crouch walk (a speed boost): step faster, not wider
            tree.children = children;
            ChildAnimatorState[] states = baseMachine.states;
            for (int i = 0; i < states.Length; i++)
                if (states[i].state == crouch) states[i].position = new Vector3(520f, 120f, 0f);
            baseMachine.states = states;
            foreach (AnimatorStateTransition t in locomotion.transitions.Where(t => t.destinationState == crouch || t.destinationState == null &&
                         t.conditions.Any(c => c.parameter == "Crouch")).ToArray())
                locomotion.RemoveTransition(t);
            AnimatorStateTransition down = locomotion.AddTransition(crouch);
            down.hasExitTime = false; down.duration = .2f; down.AddCondition(AnimatorConditionMode.If, 0f, "Crouch");
            AnimatorStateTransition up = crouch.AddTransition(locomotion);
            up.hasExitTime = false; up.duration = .22f; up.AddCondition(AnimatorConditionMode.IfNot, 0f, "Crouch");

            // Upper body: the cart push, with hand IK so the hands find the handle.
            AnimatorControllerLayer[] layers = controller.layers;
            int upper = Array.FindIndex(layers, l => l.name == "UpperBody");
            if (upper < 0) return "No UpperBody layer";
            AnimatorStateMachine upperMachine = layers[upper].stateMachine;
            AnimatorState push = upperMachine.states.FirstOrDefault(s => s.state.name == "PushCart").state ??
                                 upperMachine.AddState("PushCart", new Vector3(520f, 260f, 0f));
            push.motion = pushCart;
            push.writeDefaultValues = upperMachine.states.First(s => s.state.name == "HoldTool").state.writeDefaultValues;
            layers[upper].iKPass = true;
            controller.layers = layers;
            EditorUtility.SetDirty(controller);
            return "Controller: Crouch parameter, CrouchLocomotion, PushCart (UpperBody IK pass on).";
        }

        /// <summary>A hidden copy of the character to pose and read humanoid muscles from.</summary>
        private sealed class Rig : IDisposable
        {
            private readonly GameObject _go;
            private readonly Animator _animator;
            private readonly HumanPoseHandler _handler;
            private readonly AnimationClip[] _clips;
            private float _footFloor;
            private float _thighSign = 1f, _kneeSign = 1f, _bendSign = 1f;
            public Vector3 Forward { get; private set; }
            public Vector3 CrouchHips { get; set; }
            public float CrouchFootForward { get; set; }
            public Vector3 Right { get; private set; }

            public Rig()
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
                _go = (GameObject)Object.Instantiate(source);
                _go.hideFlags = HideFlags.HideAndDontSave;
                _go.transform.position = new Vector3(0f, -1000f, 0f);
                _animator = _go.GetComponent<Animator>();
                _handler = new HumanPoseHandler(_animator.avatar, _go.transform);
                _clips = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__")).ToArray();
                Reset(Clip("AN_MainChar_Idle"));
                Vector3 toes = Bone(HumanBodyBones.LeftToes).position - Bone(HumanBodyBones.LeftFoot).position;
                Forward = Vector3.ProjectOnPlane(toes, Vector3.up).normalized;
                Right = Vector3.Cross(Vector3.up, Forward).normalized;
                _footFloor = Mathf.Min(Bone(HumanBodyBones.LeftFoot).position.y, Bone(HumanBodyBones.RightFoot).position.y);
                // Which way round each rotation goes on this rig: knees forward, shins back, chest forward.
                _thighSign = Probe(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 1f);
                _kneeSign = -Probe(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 1f);
                _bendSign = Probe(HumanBodyBones.Spine, HumanBodyBones.Head, 1f);
                Reset(Clip("AN_MainChar_Idle"));
            }

            /// <summary>+1 when rotating <paramref name="bone"/> about Right moves <paramref name="tip"/> forward.</summary>
            private float Probe(HumanBodyBones bone, HumanBodyBones tip, float sign)
            {
                Reset(Clip("AN_MainChar_Idle"));
                Transform b = Bone(bone);
                float before = Vector3.Dot(Bone(tip).position, Forward);
                b.rotation = Quaternion.AngleAxis(10f * sign, Right) * b.rotation;
                float after = Vector3.Dot(Bone(tip).position, Forward);
                return after > before ? sign : -sign;
            }

            public AnimationClip Clip(string name) => _clips.FirstOrDefault(c => c.name.EndsWith(name, StringComparison.Ordinal));
            public Transform Bone(HumanBodyBones bone) => _animator.GetBoneTransform(bone);

            public void Reset(AnimationClip clip, float time = 0f) => clip.SampleAnimation(_go, time);

            /// <summary>Hip forward <paramref name="thigh"/>°, knee bent <paramref name="knee"/>°, foot kept flat.</summary>
            public void Leg(bool left, float thigh, float knee)
            {
                Transform upper = Bone(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                Transform lower = Bone(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                Transform foot = Bone(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                Quaternion flat = foot.rotation;
                upper.rotation = Quaternion.AngleAxis(thigh * _thighSign, Right) * upper.rotation;
                lower.rotation = Quaternion.AngleAxis(knee * _kneeSign, Right) * lower.rotation;
                foot.rotation = flat;
            }

            /// <summary>
            /// Hip and knee angles that put the flat foot <paramref name="forward"/> ahead of the hips and
            /// <paramref name="lift"/> above the floor (a coarse-then-fine search over both angles).
            /// </summary>
            public void LegTo(bool left, float forward, float lift)
            {
                Transform hips = Bone(HumanBodyBones.Hips);
                Transform upper = Bone(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                Transform lower = Bone(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                Transform foot = Bone(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                Quaternion upperRest = upper.localRotation, lowerRest = lower.localRotation, flat = foot.rotation;
                float height = _footFloor + lift;
                float Cost(float thigh, float knee)
                {
                    upper.localRotation = upperRest;
                    lower.localRotation = lowerRest;
                    upper.rotation = Quaternion.AngleAxis(thigh * _thighSign, Right) * upper.rotation;
                    lower.rotation = Quaternion.AngleAxis(knee * _kneeSign, Right) * lower.rotation;
                    float dy = foot.position.y - height;
                    float dx = Vector3.Dot(foot.position - hips.position, Forward) - forward;
                    return dx * dx + dy * dy;
                }
                float bestThigh = CrouchThigh, bestKnee = CrouchKnee, best = float.MaxValue;
                for (float thigh = 20f; thigh <= 120f; thigh += 2f)
                    for (float knee = 0f; knee <= 160f; knee += 2f)
                    {
                        float c = Cost(thigh, knee);
                        if (c < best) { best = c; bestThigh = thigh; bestKnee = knee; }
                    }
                float coarseThigh = bestThigh, coarseKnee = bestKnee;
                for (float thigh = coarseThigh - 2f; thigh <= coarseThigh + 2f; thigh += .25f)
                    for (float knee = coarseKnee - 2f; knee <= coarseKnee + 2f; knee += .25f)
                    {
                        float c = Cost(thigh, knee);
                        if (c < best) { best = c; bestThigh = thigh; bestKnee = knee; }
                    }
                upper.localRotation = upperRest;
                lower.localRotation = lowerRest;
                Leg(left, bestThigh, bestKnee);
                foot.rotation = flat;
            }

            /// <summary>Bends forward (negative: back) about the character's right axis.</summary>
            public void Bend(HumanBodyBones bone, float degrees)
            {
                Transform t = Bone(bone);
                if (t != null) t.rotation = Quaternion.AngleAxis(degrees * _bendSign, Right) * t.rotation;
            }

            /// <summary>Swings a hanging limb forward (the hand comes up in front).</summary>
            public void Raise(HumanBodyBones bone, float degrees) => Bend(bone, -degrees);

            public void Twist(HumanBodyBones bone, float degrees)
            {
                Transform t = Bone(bone);
                if (t != null) t.rotation = Quaternion.AngleAxis(degrees, Vector3.up) * t.rotation;
            }

            /// <summary>Lowers the hips until the lower foot is back on the floor.</summary>
            public void PlantFeet()
            {
                float lowest = Mathf.Min(Bone(HumanBodyBones.LeftFoot).position.y, Bone(HumanBodyBones.RightFoot).position.y);
                Bone(HumanBodyBones.Hips).position += Vector3.up * (_footFloor - lowest);
            }

            public HumanPose Capture()
            {
                var pose = new HumanPose();
                _handler.GetHumanPose(ref pose);
                return pose;
            }

            public void Dispose()
            {
                _handler?.Dispose();
                if (_go != null) Object.DestroyImmediate(_go);
            }
        }
    }
}
