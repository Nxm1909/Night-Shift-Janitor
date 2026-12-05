using System.Collections.Generic;
using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// While the hand-sigil panel is open, the player's own first-person right arm draws in the air: the index finger is
    /// straightened and its tip follows a screen point (the pen) on a plane just in front of the camera, so the ink and
    /// sparkles the panel draws at that screen point sit on the finger tip. The thumb closes on the index while the pen
    /// is down. Two-bone IK after the Animator, blended in and out; the held-item arm aim fades by
    /// <see cref="ArmPoseOverride.RightArmWeight"/>. Runs on unscaled time (the game is paused).
    /// Order 30: after PlayerLook (20) puts the camera on the head, before FlashlightHeldVisual (40) aims a held light.
    /// </summary>
    [DefaultExecutionOrder(30)]
    public sealed class FirstPersonDrawingHand : MonoBehaviour
    {
        [Tooltip("Distance of the drawing plane in front of the camera, as a fraction of the arm's length.")]
        [SerializeField, Range(0.4f, 1f)] private float reachFraction = 0.72f;
        [SerializeField, Min(0.01f)] private float blendSeconds = 0.18f;
        [SerializeField, Min(0.005f)] private float followTime = 0.03f;

        private Animator _body;
        private Camera _view;
        private Transform _upper, _lower, _hand;
        private readonly Transform[] _index = new Transform[3];
        private readonly Transform[] _thumb = new Transform[3];
        private Transform _little;
        private readonly List<Transform> _chain = new List<Transform>();
        private Quaternion[] _rest, _animated, _written;
        private bool _wrote;
        private readonly List<SkinnedMeshRenderer> _freshBounds = new List<SkinnedMeshRenderer>();

        private bool _active, _hasTarget, _pinching, _hasTip;
        private Vector2 _screen;
        private float _weight, _pinchWeight;
        private Vector3 _tip;

        public bool Ready => _hand != null && _upper != null && _lower != null;

        /// <summary>Takes over the right arm of <paramref name="body"/>, seen through <paramref name="view"/>.</summary>
        public bool Begin(Animator body, Camera view)
        {
            if (body == null || !body.isHuman || view == null) return false;
            if (_body != body) Bind(body);
            _view = view;
            if (!Ready) return false;
            _active = true;
            _hasTarget = _hasTip = false;
            _wrote = false;
            for (int i = 0; i < _chain.Count; i++) _rest[i] = _chain[i].localRotation;
            KeepSkinsVisible(true);
            return true;
        }

        /// <summary>Lets go of the arm; it eases back to the animation.</summary>
        public void End()
        {
            _active = false;
            _hasTarget = false;
        }

        /// <param name="screenPoint">Pen in screen pixels, or null when no hand / pen is there (the arm eases out).</param>
        public void Drive(Vector2? screenPoint, bool pinching)
        {
            _hasTarget = screenPoint.HasValue;
            if (screenPoint.HasValue) _screen = screenPoint.Value;
            _pinching = pinching;
        }

        private void Bind(Animator body)
        {
            _body = body;
            _upper = body.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _lower = body.GetBoneTransform(HumanBodyBones.RightLowerArm);
            _hand = body.GetBoneTransform(HumanBodyBones.RightHand);
            _index[0] = body.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            _index[1] = body.GetBoneTransform(HumanBodyBones.RightIndexIntermediate);
            _index[2] = body.GetBoneTransform(HumanBodyBones.RightIndexDistal);
            _thumb[0] = body.GetBoneTransform(HumanBodyBones.RightThumbProximal);
            _thumb[1] = body.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
            _thumb[2] = body.GetBoneTransform(HumanBodyBones.RightThumbDistal);
            _little = body.GetBoneTransform(HumanBodyBones.RightLittleProximal);
            _chain.Clear();
            foreach (Transform bone in new[] { _upper, _lower, _hand, _index[0], _index[1], _index[2], _thumb[0], _thumb[1], _thumb[2] })
                if (bone != null) _chain.Add(bone);
            _rest = new Quaternion[_chain.Count];
            _animated = new Quaternion[_chain.Count];
            _written = new Quaternion[_chain.Count];
        }

        private void LateUpdate()
        {
            if (!Ready || _view == null || (!_active && _weight <= 0f)) return;
            float dt = Time.unscaledDeltaTime;
            _weight = Mathf.MoveTowards(_weight, _active && _hasTarget ? 1f : 0f, dt / blendSeconds);
            _pinchWeight = Mathf.MoveTowards(_pinchWeight, _pinching ? 1f : 0f, dt / 0.08f);
            float weight = Mathf.SmoothStep(0f, 1f, _weight);
            ArmPoseOverride.RightArmWeight = weight;

            // The Animator normally rewrites the pose every frame (also while paused). If it did not, start again from
            // the pose it had when the panel opened instead of stacking IK on last frame's IK.
            for (int i = 0; i < _chain.Count; i++)
            {
                if (_wrote && _chain[i].localRotation == _written[i]) _chain[i].localRotation = _rest[i];
                _animated[i] = _chain[i].localRotation;
            }
            _wrote = false;
            if (weight <= 0f)
            {
                if (!_active) Release();
                return;
            }

            Transform view = _view.transform;
            float upperLength = Vector3.Distance(_upper.position, _lower.position);
            float lowerLength = Vector3.Distance(_lower.position, _hand.position);
            Vector3 goal = PlanePoint(_screen, (upperLength + lowerLength) * reachFraction);
            _tip = _hasTip ? Vector3.Lerp(_tip, goal, 1f - Mathf.Exp(-dt / followTime)) : goal;
            _hasTip = true;

            // Point the index forward into the scene, palm turned down and a little inward.
            Vector3 pointing = (view.forward * 0.92f + view.up * 0.28f - view.right * 0.12f).normalized;
            Vector3 across = (view.right - view.up * 0.35f).normalized;   // index knuckle -> little knuckle
            Quaternion handRotation = OrientHand(pointing, across);
            _hand.rotation = handRotation;
            StraightenIndex(pointing);
            CloseThumb(_pinchWeight);
            Vector3 tipOffset = IndexTip(pointing, lowerLength) - _hand.position;

            SolveTwoBoneArm(_tip - tipOffset, upperLength, lowerLength);
            _hand.rotation = handRotation;

            for (int i = 0; i < _chain.Count; i++)
            {
                Quaternion posed = _chain[i].localRotation;
                _chain[i].localRotation = _written[i] = Quaternion.Slerp(_animated[i], posed, weight);
            }
            _wrote = true;
        }

        /// <summary>A point on the plane <paramref name="distance"/> in front of the camera, under the screen point.</summary>
        private Vector3 PlanePoint(Vector2 screen, float distance)
        {
            Ray ray = _view.ScreenPointToRay(screen);
            float along = Mathf.Max(0.2f, Vector3.Dot(ray.direction, _view.transform.forward));
            return ray.GetPoint(distance / along);
        }

        /// <summary>Hand rotation that turns its knuckle line (index -> little) and finger direction onto the targets.</summary>
        private Quaternion OrientHand(Vector3 pointing, Vector3 across)
        {
            Vector3 fingers, side;
            if (_index[0] != null && _little != null)
            {
                Vector3 knuckles = 0.5f * (_index[0].position + _little.position);
                fingers = knuckles - _hand.position;
                side = _little.position - _index[0].position;
            }
            else
            {
                fingers = _hand.position - _lower.position;
                side = _view.transform.right;
            }
            Vector3 currentUp = Vector3.Cross(fingers, side), targetUp = Vector3.Cross(pointing, across);
            if (fingers.sqrMagnitude < 1e-8f || currentUp.sqrMagnitude < 1e-8f || targetUp.sqrMagnitude < 1e-8f)
                return _hand.rotation;
            Quaternion current = Quaternion.LookRotation(fingers, currentUp);
            Quaternion target = Quaternion.LookRotation(pointing, targetUp);
            return target * Quaternion.Inverse(current) * _hand.rotation;
        }

        private void StraightenIndex(Vector3 pointing)
        {
            for (int k = 0; k < 2; k++)
            {
                if (_index[k] == null || _index[k + 1] == null) return;
                Vector3 bone = _index[k + 1].position - _index[k].position;
                if (bone.sqrMagnitude < 1e-10f) return;
                _index[k].rotation = Quaternion.FromToRotation(bone, pointing) * _index[k].rotation;
            }
        }

        /// <summary>Turns the thumb toward the index's middle joint by <paramref name="amount"/> (the pinch).</summary>
        private void CloseThumb(float amount)
        {
            if (amount <= 0.001f || _thumb[0] == null || _index[1] == null) return;
            Transform tipBone = _thumb[2] != null ? _thumb[2] : _thumb[1];
            if (tipBone == null) return;
            Vector3 target = Vector3.Lerp(_index[1].position, _index[2] != null ? _index[2].position : _index[1].position, 0.6f);
            for (int k = 0; k < 2; k++)
            {
                Transform bone = _thumb[k];
                if (bone == null || bone == tipBone) break;
                Vector3 current = tipBone.position - bone.position, wanted = target - bone.position;
                if (current.sqrMagnitude < 1e-10f || wanted.sqrMagnitude < 1e-10f) break;
                bone.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(current, wanted), amount) * bone.rotation;
            }
        }

        private Vector3 IndexTip(Vector3 pointing, float lowerLength)
        {
            if (_index[2] != null && _index[1] != null)
                return _index[2].position + pointing * (Vector3.Distance(_index[2].position, _index[1].position) * 0.9f);
            if (_index[0] != null) return _index[0].position + pointing * (lowerLength * 0.32f);
            return _hand.position + pointing * (lowerLength * 0.65f);
        }

        /// <summary>Shoulder and elbow so the wrist reaches <paramref name="target"/>; the elbow bends down and outward.</summary>
        private void SolveTwoBoneArm(Vector3 target, float upper, float lower)
        {
            Vector3 shoulder = _upper.position;
            Vector3 toTarget = target - shoulder;
            float reach = toTarget.magnitude;
            if (upper < 1e-4f || lower < 1e-4f || reach < 1e-4f) return;

            Vector3 axis = toTarget / reach;
            reach = Mathf.Clamp(reach, Mathf.Abs(upper - lower) + 0.001f, upper + lower - 0.001f);
            Transform body = _body.transform;
            Vector3 bend = Vector3.ProjectOnPlane(-body.up + body.right * 0.7f - body.forward * 0.1f, axis);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(body.right, axis);
            bend.Normalize();

            float cosShoulder = Mathf.Clamp((upper * upper + reach * reach - lower * lower) / (2f * upper * reach), -1f, 1f);
            float sinShoulder = Mathf.Sqrt(1f - cosShoulder * cosShoulder);
            Vector3 elbow = shoulder + (axis * cosShoulder + bend * sinShoulder) * upper;

            _upper.rotation = Quaternion.FromToRotation(_lower.position - shoulder, elbow - shoulder) * _upper.rotation;
            Vector3 elbowNow = _lower.position;
            Vector3 wrist = shoulder + axis * reach;
            _lower.rotation = Quaternion.FromToRotation(_hand.position - elbowNow, wrist - elbowNow) * _lower.rotation;
        }

        /// <summary>Skinned bounds follow the authored animation; a raised arm would be culled without fresh bounds.</summary>
        private void KeepSkinsVisible(bool keep)
        {
            if (keep)
            {
                if (_freshBounds.Count > 0 || _body == null) return;
                foreach (SkinnedMeshRenderer skin in _body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (skin.updateWhenOffscreen || skin.bones == null) continue;
                    if (System.Array.IndexOf(skin.bones, _hand) < 0 && System.Array.IndexOf(skin.bones, _lower) < 0) continue;
                    skin.updateWhenOffscreen = true;
                    _freshBounds.Add(skin);
                }
                return;
            }
            foreach (SkinnedMeshRenderer skin in _freshBounds)
                if (skin != null) skin.updateWhenOffscreen = false;
            _freshBounds.Clear();
        }

        private void Release()
        {
            _weight = 0f;
            _hasTip = false;
            ArmPoseOverride.RightArmWeight = 0f;
            KeepSkinsVisible(false);
        }

        private void OnDisable()
        {
            if (_wrote)
                for (int i = 0; i < _chain.Count; i++)
                    if (_chain[i] != null && _chain[i].localRotation == _written[i]) _chain[i].localRotation = _animated[i];
            _wrote = false;
            _active = false;
            Release();
        }
    }
}
