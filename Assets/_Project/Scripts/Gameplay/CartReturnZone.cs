using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class CartReturnZone : MonoBehaviour
    {
        [SerializeField] private PushableCart cart;
        [SerializeField] private MissionSystem mission;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private Shader markerShader;

        private BoxCollider _zone;
        private LineRenderer _marker;
        private Material _markerMaterial;
        private static readonly Color WaitingColor = new Color(1f, 0.75f, 0.25f);
        private static readonly Color ParkedColor = new Color(0.3f, 1f, 0.65f);

        internal static bool EscapedTheThingToday
        {
            get
            {
                RunSaveData run = PlayerDataManager.Instance?.Data?.run;
                return run != null && run.theThingEscapedDay > 0 && run.theThingEscapedDay == run.currentDay;
            }
        }

        public bool IsCartParked => cart != null && cart.isActiveAndEnabled && _zone != null &&
            new Bounds(_zone.center, _zone.size).Contains(transform.InverseTransformPoint(cart.BodyCenter));

        private void Awake() => _zone = GetComponent<BoxCollider>();

        private void Start()
        {
            // The authored object sits on the floor. Size the volume from the cart body, excluding tools.
            if (cart != null && cart.BodySize != Vector3.zero)
            {
                _zone.size = cart.BodySize * 1.3f;
                _zone.center = Vector3.up * (_zone.size.y * 0.5f);
            }

            if (markerShader == null) return;
            _markerMaterial = new Material(markerShader);
            _marker = gameObject.AddComponent<LineRenderer>();
            _marker.sharedMaterial = _markerMaterial;
            _marker.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _marker.receiveShadows = false;
            _marker.useWorldSpace = false;
            _marker.loop = true;
            _marker.widthMultiplier = 0.055f;
            _marker.positionCount = 4;
            _marker.enabled = false;

            Vector3 half = _zone.size * 0.5f;
            Vector3 floor = _zone.center + Vector3.up * (0.06f - half.y);
            _marker.SetPositions(new[]
            {
                floor + new Vector3(-half.x, 0f, -half.z),
                floor + new Vector3(-half.x, 0f, half.z),
                floor + new Vector3(half.x, 0f, half.z),
                floor + new Vector3(half.x, 0f, -half.z)
            });
            Update();
        }

        private void Update()
        {
            if (_marker == null) return;
            _marker.enabled = mission != null && mission.AreAllObjectivesCompleted && shift != null &&
                shift.CurrentPhase == ShiftPhase.IN_PROGRESS && !EscapedTheThingToday;
            if (_marker.enabled) _markerMaterial.color = IsCartParked ? ParkedColor : WaitingColor;
        }

        private void OnDisable()
        {
            if (_marker != null) _marker.enabled = false;
        }

        private void OnDestroy()
        {
            if (_markerMaterial != null) Destroy(_markerMaterial);
        }
    }
}
