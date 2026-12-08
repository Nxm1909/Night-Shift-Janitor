using System;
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
    [SerializeField, Min(0f)] private float maxStepHeight = .75f;
    [SerializeField, Min(.01f)] private float groundSnapDistance = .85f;
    [SerializeField, Range(0f, 1f)] private float minimumGroundNormal = .65f;
    [Header("Handle (cart-local, the bar the pusher holds)")]
    [SerializeField] private Vector3 handleEndA = new Vector3(-.96f, 1.1f, .1f);
    [SerializeField] private Vector3 handleEndB = new Vector3(-.04f, 1.1f, .1f);
    [Header("Rolling audio")]
    [SerializeField] private AudioClip rollingClip;
    [SerializeField, Range(0f, 1f)] private float rollingVolume = .55f;
    private AudioSource _rollingSource;
    private Vector3 _lastAudioPosition;
    private Quaternion _lastAudioRotation;
    private float _rollingUntil;
    private Rigidbody _body;
    private Transform _player;
    private Transform _view;
    private Collider[] _colliders;
    private CartToolSlot[] _toolSlots;
    private Vector3 _centerOffset;
    private Vector3 _bodyCenterOffset;
    private float _keepStepHeightUntil;
    private readonly Collider[] _overlaps = new Collider[64];
    private readonly RaycastHit[] _hits = new RaycastHit[64];
    public static PushableCart Active { get; private set; }
    public static event Action<bool> PushingStateChanged;
    public bool IsPushing => _player != null;
    internal bool FollowPlayerBodyHeading { get; set; }
    internal bool PrioritizePushing { get; set; }
    public bool IsRolling => IsPushing && Time.timeScale > 0f && Time.unscaledTime < _rollingUntil;
    public bool IsPushedBy(Transform player) => player != null && _player == player;
    public bool HasAllTools => _toolSlots != null && _toolSlots.Length > 0 &&
        Array.TrueForAll(_toolSlots, slot => slot != null && slot.Occupied);
    public Vector3 Center => _body != null ? _body.position + _body.rotation * _centerOffset : transform.position;
    internal Quaternion FacingRotation(Vector3 direction) => Quaternion.LookRotation(direction, Vector3.up) * Quaternion.Euler(0f, facingOffset, 0f);
    public Vector3 BodyCenter => _body != null ? _body.position + _body.rotation * _bodyCenterOffset : transform.position;
    internal bool IsBodyInside(BoxCollider zone)
    {
        if (!zone || _colliders == null) return false;
        Bounds localZone = new Bounds(zone.center, zone.size + Vector3.one * .02f);
        bool hasBody = false;
        foreach (var collider in _colliders)
        {
            if (!collider || !collider.enabled || collider.isTrigger || collider.attachedRigidbody != _body ||
                collider.GetComponentInParent<CartToolSlot>() != null) continue;
            hasBody = true;
            Bounds bounds = collider.bounds;
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    for (int z = -1; z <= 1; z += 2)
                    {
                        Vector3 corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z));
                        if (!localZone.Contains(zone.transform.InverseTransformPoint(corner))) return false;
                    }
        }
        return hasBody;
    }
    internal bool IntersectsBody(Bounds area)
    {
        if(_colliders==null)return true;
        foreach(var collider in _colliders)
            if(collider&&collider.enabled&&!collider.isTrigger&&collider.attachedRigidbody==_body&&area.Intersects(collider.bounds))return true;
        return false;
    }
    internal Vector3 BodySize { get; private set; }

    /// <summary>
    /// Where the pusher's hands go on the handle bar: each hand at the point of the bar straight ahead of its
    /// shoulder, kept a hand-width apart.
    /// </summary>
    public void GetHandleGrips(Vector3 leftShoulder, Vector3 rightShoulder, out Vector3 left, out Vector3 right)
    {
        Vector3 a = transform.TransformPoint(handleEndA), b = transform.TransformPoint(handleEndB);
        Vector3 bar = b - a;
        float length = bar.magnitude;
        if (length < .001f) { left = right = a; return; }
        Vector3 along = bar / length;
        float l = Mathf.Clamp(Vector3.Dot(leftShoulder - a, along), 0f, length);
        float r = Mathf.Clamp(Vector3.Dot(rightShoulder - a, along), 0f, length);
        float gap = Mathf.Min(.4f, length);
        if (Mathf.Abs(r - l) < gap)
        {
            float middle = Mathf.Clamp((l + r) * .5f, gap * .5f, length - gap * .5f);
            float side = Vector3.Dot(rightShoulder - leftShoulder, along) >= 0f ? 1f : -1f;
            l = middle - side * gap * .5f;
            r = middle + side * gap * .5f;
        }
        left = a + along * l;
        right = a + along * r;
    }
    public float HoldDuration => 0f;
    public string InteractionPrompt
    {
        get
        {
            if (!PrioritizePushing && _toolSlots != null)
                foreach (var slot in _toolSlots)
                    if (slot.CanReturn(NightShiftJanitor.Gameplay.Inventory.InventorySystem.Instance))
                        return GameLocalization.Pair("[E] Trả dụng cụ lên xe", "[E] Return tool to cart");
            return GameLocalization.Pair("[E] Đẩy xe", "[E] Push cart");
        }
    }
    public static string StopPrompt => GameLocalization.Pair("Nhấn E để dừng đẩy xe", "Press E to stop pushing the cart");
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Active = null;
        PushingStateChanged = null;
    }
    private void Awake()
    {
        _body = GetComponent<Rigidbody>();
        _body.isKinematic = true;
        _body.useGravity = false;
        _body.interpolation = RigidbodyInterpolation.Interpolate;
        _colliders = GetComponentsInChildren<Collider>(true);
        _toolSlots = GetComponentsInChildren<CartToolSlot>(true);
        bool hasBounds = false;
        Bounds cartBounds = default;
        foreach (var collider in _colliders)
        {
            if (collider.isTrigger || !collider.enabled || collider.attachedRigidbody != _body || collider.GetComponentInParent<CartToolSlot>() != null) continue;
            if (!hasBounds) { cartBounds = collider.bounds; hasBounds = true; } else cartBounds.Encapsulate(collider.bounds);
        }
        if (hasBounds)
        {
            BodySize = cartBounds.size;
            Quaternion inverse = Quaternion.Inverse(_body.rotation);
            Vector3 offset = cartBounds.center - _body.position;
            _bodyCenterOffset = inverse * offset;
            _centerOffset = inverse * Vector3.ProjectOnPlane(offset, Vector3.up);
        }
        if (rollingClip != null)
        {
            var audioObject = new GameObject("Cart rolling audio");
            audioObject.transform.SetParent(transform, false);
            _rollingSource = audioObject.AddComponent<AudioSource>();
            _rollingSource.clip = rollingClip;
            _rollingSource.loop = true;
            _rollingSource.playOnAwake = false;
            _rollingSource.spatialBlend = 1f;
            _rollingSource.rolloffMode = AudioRolloffMode.Linear;
            _rollingSource.minDistance = 1.5f;
            _rollingSource.maxDistance = 12f;
            _rollingSource.dopplerLevel = 0f;
            _rollingSource.volume = 0f;
        }
        _lastAudioPosition = _body.position;
        _lastAudioRotation = _body.rotation;
    }
    public void Interact(GameObject interactor)
    {
        if (interactor == null || Active != null) return;
        if (!PrioritizePushing && _toolSlots != null)
            foreach (var slot in _toolSlots)
                if (slot.TryReturnTool(interactor)) return;
        _player = interactor.transform;
        var camera = interactor.GetComponentInChildren<Camera>();
        _view = camera != null ? camera.transform : _player;
        Active = this;
        PushingStateChanged?.Invoke(true);
    }
    public void Release()
    {
        _player = null;
        _view = null;
        bool wasActive = Active == this;
        if (wasActive) Active = null;
        _rollingUntil = 0f;
        if (_rollingSource != null) { _rollingSource.Stop(); _rollingSource.volume = 0f; }
        if (wasActive) PushingStateChanged?.Invoke(false);
    }
    private void Update()
    {
        if (_rollingSource == null) return;
        bool rolling = IsRolling;
        float desiredVolume = rolling ? rollingVolume : 0f;
        _rollingSource.volume = Mathf.MoveTowards(_rollingSource.volume, desiredVolume, Time.unscaledDeltaTime * 4f);
        if (rolling && !_rollingSource.isPlaying) _rollingSource.Play();
        if (!rolling && _rollingSource.volume <= .001f) _rollingSource.Stop();
    }
    private void FixedUpdate()
    {
        Vector3 travel = _body.position - _lastAudioPosition;
        float turn = Quaternion.Angle(_body.rotation, _lastAudioRotation);
        _lastAudioPosition = _body.position;
        _lastAudioRotation = _body.rotation;
        if (_player == null) return;
        if (travel.sqrMagnitude < 1f && (travel.sqrMagnitude > 0.000001f || turn > 0.04f))
            _rollingUntil = Time.unscaledTime + 0.2f;

        Vector3 forward = Vector3.ProjectOnPlane(FollowPlayerBodyHeading?_player.forward:_view.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .001f) forward = _player.forward;
        Quaternion facing = FacingRotation(forward);
        // The authored pivot is the holding anchor. Center is only used by elevator guidance;
        // subtracting it here brings the handle back into the player's capsule.
        Vector3 target = _player.position + forward * pushDistance;
        // The pivot sits at one end of the handle; slide the cart over so the handle's middle is straight ahead and
        // both hands can hold it.
        target -= facing * new Vector3((handleEndA.x + handleEndB.x) * .5f, 0f, 0f);
        // Height follows the cart's own support, not the player's position behind it.
        target.y = _body.position.y;
        Vector3 delta = target - _body.position;
        if (delta.magnitude > 5f) { Release(); return; }
        MoveSafely(target, facing);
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
                // A blocked turn must not also block translation out of a narrow cabin.
                if (PoseIsClear(next, current, next - position, current)) { position = next; continue; }
                // Lift first; moving diagonally across the riser would still hit the stair.
                if (TryStep(position, next, current, out Vector3 lifted))
                {
                    position = lifted;
                    _keepStepHeightUntil = Time.time + .3f;
                }
                break;
            }
            position = next;
            current = nextRotation;
        }
        if (Time.time >= _keepStepHeightUntil && position.y <= _body.position.y + .001f &&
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
        Vector3 direction = Vector3.ProjectOnPlane(next - position, Vector3.up).normalized;
        Vector3 across = next + direction * (clearance * 2f + .1f) + Vector3.up * (maxStepHeight + clearance);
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
            if (collider == null || !(collider is BoxCollider box) || !box.enabled || box.isTrigger || box.attachedRigidbody != _body) continue;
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
                if (hit.collider is CharacterController ||
                    (_player != null && hit.collider.transform.IsChildOf(_player)) ||
                    (hit.rigidbody != null && !hit.rigidbody.isKinematic)) return false;
                drop = Mathf.Min(drop, Mathf.Max(0f, hit.distance - clearance));
                supported = true;
            }
        }
        return supported;
    }

    /// <summary>
    /// Something rigid (a swinging door leaf under <paramref name="pusher"/>) shoves the cart across the floor.
    /// The cart slides if the way is clear and stays put otherwise, so the pusher has to stop.
    /// </summary>
    public bool TryShove(Vector3 offset, Transform pusher)
    {
        if (_body == null) return false;
        offset.y = 0f;
        if (offset.sqrMagnitude < .000001f) return true;
        Vector3 target = _body.position + offset;
        Quaternion rotation = _body.rotation;
        // The pusher already overlaps the cart; leave it out so only walls, props and the player can block.
        _shoveIgnore = pusher;
        bool clear;
        try { clear = PoseIsClear(target, rotation, offset, rotation); }
        finally { _shoveIgnore = null; }
        if (!clear) return false;
        // Kinematic body: move it now so the next door step sees the new pose.
        _body.position = target;
        transform.position = target;
        _lastAudioPosition = target;
        Physics.SyncTransforms();
        return true;
    }

    private Transform _shoveIgnore;

    private bool IsObstacle(Collider other)
    {
        return other != null && other.enabled && !other.isTrigger &&
               !other.transform.IsChildOf(transform) &&
               (_shoveIgnore == null || !other.transform.IsChildOf(_shoveIgnore)) &&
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
                // Exact penetration above + swept clearance below. An elevator's combined mesh
                // can have tall bounds even when only its floor touches the cart.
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
