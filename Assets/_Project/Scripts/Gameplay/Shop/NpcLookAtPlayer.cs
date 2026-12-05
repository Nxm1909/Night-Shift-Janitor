using System;
using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// An NPC that follows the player with its head while the player is near (like the security guard's head look), and
    /// turns its upper body a little toward the player while <see cref="Engaged"/> (the shop window is open).
    /// The turn is spread over spine, chest and head and eased in, applied after the NPC's own animation
    /// (ProceduralCharacterBody, order 100). Each bone's offset is undone before the next frame, so it never accumulates
    /// even on a frame where nothing rewrote the pose.
    /// </summary>
    [DefaultExecutionOrder(150)]
    public sealed class NpcLookAtPlayer : MonoBehaviour
    {
        [SerializeField] private Transform head;
        [SerializeField] private Transform chest;
        [SerializeField] private Transform spine;
        [Tooltip("Degrees added to this object's forward to get where the NPC faces at rest.")]
        [SerializeField, Range(-180f, 180f)] private float facingYawOffset;
        [SerializeField, Min(0.5f)] private float lookDistance = 6f;
        [SerializeField, Range(0f, 90f)] private float maximumYaw = 70f;
        [SerializeField, Range(0f, 60f)] private float maximumPitch = 25f;
        [SerializeField, Min(0.02f)] private float turnSmoothing = 0.22f;
        [Header("Engaged (shop open)")]
        [Tooltip("Slower, calmer turn when the shop opens.")]
        [SerializeField, Min(0.02f)] private float engagedTurnSmoothing = 0.4f;
        [Tooltip("Share of the turn carried by spine and chest while engaged (the rest by the head).")]
        [SerializeField, Range(0f, 0.8f)] private float engagedBodyShare = 0.45f;

        /// <summary>True while the NPC attends to the player (keeps looking even past the look distance).</summary>
        public Func<bool> Engaged;

        private readonly Transform[] _bones = new Transform[3];          // spine, chest, head (parent first)
        private readonly Quaternion[] _base = new Quaternion[3], _applied = new Quaternion[3];
        private bool _hasApplied;
        private float _yaw, _pitch, _yawVelocity, _pitchVelocity, _engagement, _engagementVelocity;

        /// <summary>Sets the bones (any may be null; spine and chest are used only above the head).</summary>
        public void Configure(Transform headBone, Transform chestBone, Transform spineBone)
        {
            Restore();
            head = headBone;
            chest = chestBone;
            spine = spineBone;
        }

        private void LateUpdate()
        {
            Restore();
            if (head == null) return;
            _bones[0] = spine != null && chest != null && chest.IsChildOf(spine) && head.IsChildOf(spine) ? spine : null;
            _bones[1] = chest != null && head.IsChildOf(chest) ? chest : null;
            _bones[2] = head;

            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                bool engaged = Engaged != null && Engaged();
                _engagement = Mathf.SmoothDamp(_engagement, engaged ? 1f : 0f, ref _engagementVelocity, 0.35f, Mathf.Infinity, dt);
                Desired(engaged, out float yaw, out float pitch);
                float smoothing = Mathf.Lerp(turnSmoothing, engagedTurnSmoothing, _engagement);
                _yaw = Mathf.SmoothDampAngle(_yaw, yaw, ref _yawVelocity, smoothing, Mathf.Infinity, dt);
                _pitch = Mathf.SmoothDampAngle(_pitch, pitch, ref _pitchVelocity, smoothing, Mathf.Infinity, dt);
            }
            if (Mathf.Abs(_yaw) < 0.01f && Mathf.Abs(_pitch) < 0.01f) return;
            Apply();
        }

        /// <summary>Yaw and pitch (positive = down) from the rest facing to the player's eyes, or zero.</summary>
        private void Desired(bool engaged, out float yaw, out float pitch)
        {
            yaw = pitch = 0f;
            PlayerLook player = PlayerLook.Instance;
            Transform eyes = player != null ? player.PlayerCamera : null;
            if (eyes == null) return;
            Vector3 toPlayer = player.transform.position - transform.position;
            if (!engaged && new Vector2(toPlayer.x, toPlayer.z).sqrMagnitude > lookDistance * lookDistance) return;
            if (Mathf.Abs(toPlayer.y) > 4f) return;   // another floor

            Vector3 direction = eyes.position - head.position;
            Vector3 flat = Vector3.ProjectOnPlane(direction, Vector3.up);
            if (flat.sqrMagnitude < 0.0001f) return;
            float angle = Vector3.SignedAngle(RestFacing(), flat, Vector3.up);
            // A player walking behind leaves the NPC's view instead of twisting its neck backwards.
            if (Mathf.Abs(angle) > 120f) return;
            yaw = Mathf.Clamp(angle, -maximumYaw, maximumYaw);
            pitch = Mathf.Clamp(Mathf.Atan2(-direction.y, flat.magnitude) * Mathf.Rad2Deg, -maximumPitch, maximumPitch);
        }

        private Vector3 RestFacing()
        {
            Vector3 forward = Quaternion.AngleAxis(facingYawOffset, Vector3.up) * transform.forward;
            forward = Vector3.ProjectOnPlane(forward, Vector3.up);
            return forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
        }

        private void Apply()
        {
            // Idle: chest 25 %, head 75 %. Engaged: spine and chest share engagedBodyShare.
            float body = Mathf.Lerp(0.25f, engagedBodyShare, _engagement);
            float spineShare = _bones[0] != null ? body * Mathf.Lerp(0f, 0.45f, _engagement) : 0f;
            float chestShare = _bones[1] != null ? body - spineShare : 0f;
            float headShare = 1f - spineShare - chestShare;
            // Pitch is mostly the head; the chest only leans a little.
            float chestPitch = _bones[1] != null ? 0.2f : 0f;

            Vector3 facing = Quaternion.AngleAxis(_yaw, Vector3.up) * RestFacing();
            Vector3 right = Vector3.Cross(Vector3.up, facing).normalized;
            for (int i = 0; i < _bones.Length; i++)
            {
                Transform bone = _bones[i];
                if (bone == null) continue;
                float yawShare = i == 0 ? spineShare : i == 1 ? chestShare : headShare;
                float pitchShare = i == 0 ? 0f : i == 1 ? chestPitch : 1f - chestPitch;
                _base[i] = bone.localRotation;
                Quaternion delta = Quaternion.AngleAxis(_pitch * pitchShare, right) * Quaternion.AngleAxis(_yaw * yawShare, Vector3.up);
                bone.rotation = delta * bone.rotation;
                _applied[i] = bone.localRotation;
            }
            _hasApplied = true;
        }

        /// <summary>Undoes last frame's offsets where the pose was not rewritten since (no animation on that bone).</summary>
        private void Restore()
        {
            if (!_hasApplied) return;
            for (int i = 0; i < _bones.Length; i++)
                if (_bones[i] != null && Quaternion.Angle(_bones[i].localRotation, _applied[i]) < 0.01f)
                    _bones[i].localRotation = _base[i];
            _hasApplied = false;
        }

        private void OnDisable()
        {
            Restore();
            _yaw = _pitch = _yawVelocity = _pitchVelocity = 0f;
        }
    }
}
