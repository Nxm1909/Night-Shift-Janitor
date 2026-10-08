using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Localization;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public sealed class PushableCart : MonoBehaviour, IInteractable
{
    [SerializeField, Min(0.5f)] private float pushDistance = 1.5f;
    [SerializeField] private float facingOffset = 180f;
    [SerializeField, Min(.01f)] private float clearance = .05f;
    [SerializeField, Min(1f)] private float turnSpeed = 120f;
    [SerializeField, Min(.1f)] private float followSpeed = 7f;
    [Header("Stairs")]
    [SerializeField, Min(0f)] private float maxStepHeight = .4f;
    [SerializeField, Min(.01f)] private float groundSnapDistance = .5f;
    [SerializeField, Range(0f, 1f)] private float minimumGroundNormal = .65f;
    private Rigidbody _body;
    private Transform _player;
    private Transform _view;
    private Collider[] _colliders;
    private readonly Collider[] _overlaps = new Collider[64];
    private readonly RaycastHit[] _hits = new RaycastHit[64];
    public static PushableCart Active { get; private set; }
    public bool IsPushing => _player != null;
    public float HoldDuration => 0f;
    public string InteractionPrompt => GameLocalization.Pair("[E] Đẩy xe", "[E] Push cart");
    public static string StopPrompt => GameLocalization.Pair("Nhấn E để dừng đẩy xe", "Press E to stop pushing the cart");
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = null;
    private void Awake()
    {
        _body = GetComponent<Rigidbody>();
        _body.isKinematic = true;
        _body.useGravity = false;
        _body.interpolation = RigidbodyInterpolation.Interpolate;
        _colliders = GetComponentsInChildren<Collider>(true);
    }
    public void Interact(GameObject interactor)
    {
        if (interactor == null || Active != null) return;
        _player = interactor.transform;
        var camera = interactor.GetComponentInChildren<Camera>();
        _view = camera != null ? camera.transform : _player;
        Active = this;
    }
    public void Release()
    {
        _player = null;
        _view = null;
        if (Active == this) Active = null;
    }
    private void FixedUpdate()
    {
        if (_player == null) return;
        Vector3 forward = Vector3.ProjectOnPlane(_view.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .001f) forward = _player.forward;
        Vector3 target = _player.position + forward * pushDistance;
        // Height follows the cart's own support, not the player's position behind it.
        target.y = _body.position.y;
        Vector3 delta = target - _body.position;
        if (delta.magnitude > 5f) { Release(); return; }
        MoveSafely(target, Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(0, facingOffset, 0));
    }

    public void MoveSafely(Vector3 target, Quaternion rotation)
    {
        Vector3 position = _body.position;
        Quaternion current = _body.rotation;
        target = Vector3.MoveTowards(position, target, followSpeed * Time.fixedDeltaTime);
        rotation = Quaternion.RotateTowards(current, rotation, turnSpeed * Time.fixedDeltaTime);
        int steps = Mathf.Max(1, Mathf.CeilToInt(Quaternion.Angle(current, rotation) / 1f));
        // Check swept translation and intermediate rotations: MoveRotation alone can sweep a corner through a wall.
        for (int i = 1; i <= steps; i++)
        {
            Vector3 next = Vector3.Lerp(_body.position, target, (float)i / steps);
            Quaternion nextRotation = Quaternion.Slerp(_body.rotation, rotation, (float)i / steps);
            if (!PoseIsClear(next, nextRotation, next - position, current))
            {
                // Lift first; moving diagonally across the riser would still hit the stair.
                if (i == 1 && TryStep(position, next, current, out Vector3 lifted)) position = lifted;
                break;
            }
            position = next;
            current = nextRotation;
        }
        if (position.y <= _body.position.y + .001f &&
            TryFindSupport(position, current, groundSnapDistance, out float drop) && drop > .001f)
        {
            Vector3 grounded = position + Vector3.down * drop;
            if (PoseIsClear(grounded, current, grounded - position, current)) position = grounded;
        }
        _body.MovePosition(position);
        _body.MoveRotation(current);
    }

    private bool TryStep(Vector3 position, Vector3 next, Quaternion rotation, out Vector3 lifted)
    {
        lifted = position;
        if (maxStepHeight <= 0f || Vector3.ProjectOnPlane(next - position, Vector3.up).sqrMagnitude < .000001f)
            return false;
        Vector3 raised = position + Vector3.up * (maxStepHeight + clearance);
        Vector3 across = next + Vector3.up * (maxStepHeight + clearance);
        if (!PoseIsClear(raised, rotation, raised - position, rotation) ||
            !PoseIsClear(across, rotation, across - raised, rotation) ||
            !TryFindSupport(across, rotation, maxStepHeight + clearance, out float drop)) return false;
        float rise = across.y - drop - position.y;
        if (rise <= .001f || rise > maxStepHeight + clearance) return false;
        lifted = position + Vector3.up * rise;
        return PoseIsClear(lifted, rotation, lifted - position, rotation);
    }

    private bool TryFindSupport(Vector3 position, Quaternion rotation, float distance, out float drop)
    {
        drop = distance;
        bool supported = false;
        Quaternion change = rotation * Quaternion.Inverse(_body.rotation);
        foreach (var collider in _colliders)
        {
            if (!(collider is BoxCollider box) || !box.enabled || box.isTrigger || box.attachedRigidbody != _body) continue;
            Vector3 half = Vector3.Scale(box.size * .5f, Abs(box.transform.lossyScale));
            Vector3 center = position + change * (box.transform.TransformPoint(box.center) - _body.position);
            int count = Physics.BoxCastNonAlloc(center, half, Vector3.down, _hits,
                change * box.transform.rotation, distance + clearance, ~0, QueryTriggerInteraction.Ignore);
            if (count == _hits.Length) return false;
            for (int j = 0; j < count; j++)
            {
                var hit = _hits[j];
                if (!IsObstacle(hit.collider) || hit.normal.y < minimumGroundNormal) continue;
                // Do not climb onto loose physics props, which a kinematic cart could launch.
                if (hit.rigidbody != null && !hit.rigidbody.isKinematic) return false;
                drop = Mathf.Min(drop, Mathf.Max(0f, hit.distance - clearance));
                supported = true;
            }
        }
        return supported;
    }

    private bool IsObstacle(Collider other)
    {
        return other != null && other.enabled && !other.isTrigger &&
               !other.transform.IsChildOf(transform) &&
               (_player == null || !other.transform.IsChildOf(_player)) &&
               !Physics.GetIgnoreLayerCollision(gameObject.layer, other.gameObject.layer);
    }

    private bool PoseIsClear(Vector3 position, Quaternion rotation, Vector3 movement, Quaternion previousRotation)
    {
        Quaternion change = rotation * Quaternion.Inverse(_body.rotation);
        foreach (var collider in _colliders)
        {
            if (collider == null || !collider.enabled || collider.isTrigger || collider.attachedRigidbody != _body) continue;
            Vector3 colliderPosition = position + change * (collider.transform.position - _body.position);
            Quaternion colliderRotation = change * collider.transform.rotation;
            Bounds bounds = collider.bounds;
            // Broad phase covers the prospective compound-collider pose; narrow phase tests the exact shape.
            float radius = bounds.extents.magnitude + clearance;
            Vector3 center = position + change * (bounds.center - _body.position);
            int count = Physics.OverlapSphereNonAlloc(center, radius, _overlaps, ~0, QueryTriggerInteraction.Ignore);
            if (count == _overlaps.Length) return false;
            for (int j = 0; j < count; j++)
                if (IsObstacle(_overlaps[j]) && Physics.ComputePenetration(collider, colliderPosition, colliderRotation,
                    _overlaps[j], _overlaps[j].transform.position, _overlaps[j].transform.rotation, out _, out float depth) && depth > .001f)
                    return false;
            if (collider is BoxCollider box)
            {
                Vector3 half = Vector3.Scale(box.size * .5f, Abs(box.transform.lossyScale));
                Vector3 boxCenter = position + change * (box.transform.TransformPoint(box.center) - _body.position);
                Vector3 padded = half + Vector3.one * clearance;
                count = Physics.OverlapBoxNonAlloc(boxCenter, padded, _overlaps, colliderRotation, ~0, QueryTriggerInteraction.Ignore);
                if (count == _overlaps.Length) return false;
                for (int j = 0; j < count; j++)
                    if (IsObstacle(_overlaps[j]) && _overlaps[j].bounds.max.y >
                        boxCenter.y - (Mathf.Abs((colliderRotation * Vector3.right).y) * half.x +
                        Mathf.Abs((colliderRotation * Vector3.up).y) * half.y +
                        Mathf.Abs((colliderRotation * Vector3.forward).y) * half.z) + clearance * 2f) return false;
                if (movement.sqrMagnitude > .000001f)
                {
                    Quaternion oldChange = previousRotation * Quaternion.Inverse(_body.rotation);
                    Vector3 start = boxCenter - movement;
                    count = Physics.BoxCastNonAlloc(start, half, movement.normalized, _hits,
                        oldChange * collider.transform.rotation, movement.magnitude + clearance, ~0, QueryTriggerInteraction.Ignore);
                    if (count == _hits.Length) return false;
                    for (int j = 0; j < count; j++)
                        if (IsObstacle(_hits[j].collider) && Vector3.Dot(_hits[j].normal, movement.normalized) < -.01f &&
                            _hits[j].distance < movement.magnitude + clearance - .001f) return false;
                }
            }
        }
        return true;
    }
    private static Vector3 Abs(Vector3 value) => new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
    private void OnDisable() => Release();
}
