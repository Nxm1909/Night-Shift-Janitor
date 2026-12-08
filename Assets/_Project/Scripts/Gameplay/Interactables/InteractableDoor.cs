using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class InteractableDoor : MonoBehaviour
    {
        [SerializeField] private Vector3 closedLocalEuler = new Vector3(0, 90, 0);
        [SerializeField] private float openAngle = -90f;
        [SerializeField, Min(.01f)] private float openDuration = .8f;
        private Rigidbody _body;
        private Quaternion _closedRotation;
        private Quaternion _openRotation;
        private float _elapsed;
        private bool _opening;
        public bool IsOpen { get; private set; }
        public bool IsOpening => _opening;

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
            _body.isKinematic = true;
            _body.useGravity = false;
            _closedRotation = Quaternion.Euler(closedLocalEuler);
            _openRotation = _closedRotation * Quaternion.Euler(0, openAngle, 0);
            transform.localRotation = _closedRotation;
            _body.rotation = WorldRotation(_closedRotation);
        }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.DoorOpen, transform.position);
            _elapsed = 0;
            _opening = true;
        }

        private void FixedUpdate()
        {
            if (!_opening) return;
            _elapsed += Time.fixedDeltaTime;
            float t = Mathf.Clamp01(_elapsed / Mathf.Max(.01f, openDuration));
            _body.MoveRotation(WorldRotation(Quaternion.Slerp(_closedRotation, _openRotation, Mathf.SmoothStep(0, 1, t))));
            if (t >= 1f) _opening = false;
        }

        private Quaternion WorldRotation(Quaternion local) =>
            transform.parent != null ? transform.parent.rotation * local : local;
    }
}
