using UnityEngine;

namespace NightShiftJanitor.Core.Animation
{
    /// <summary>
    /// While the player pushes the cart, both hands reach for its handle (on top of the PushCart pose). Lives on the
    /// character's Animator object, where Unity sends OnAnimatorIK; the UpperBody layer has its IK pass on.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class CartPushHandIK : MonoBehaviour
    {
        [SerializeField, Range(0f, 1f)] private float reach = 1f;
        [SerializeField, Min(.01f)] private float blendSeconds = .25f;
        private Animator _animator;
        private Transform _player;
        private float _weight;

        public void Init(Transform player) => _player = player;

        private void Awake() => _animator = GetComponent<Animator>();

        private bool Pushing => _player != null && PushableCart.Active != null && PushableCart.Active.IsPushedBy(_player);

        private void Update()
        {
            _weight = Mathf.MoveTowards(_weight, Pushing ? 1f : 0f, Time.deltaTime / blendSeconds);
        }

        private void OnAnimatorIK(int layerIndex)
        {
            if (_animator == null || !_animator.isHuman) return;
            PushableCart cart = PushableCart.Active;
            float weight = Pushing ? _weight * reach : 0f;
            if (weight <= 0f || cart == null)
            {
                _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
                _animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
                return;
            }
            Transform leftShoulder = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rightShoulder = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (leftShoulder == null || rightShoulder == null) return;
            cart.GetHandleGrips(leftShoulder.position, rightShoulder.position, out Vector3 left, out Vector3 right);
            _animator.SetIKPosition(AvatarIKGoal.LeftHand, left);
            _animator.SetIKPosition(AvatarIKGoal.RightHand, right);
            _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, weight);
            _animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
        }
    }
}
