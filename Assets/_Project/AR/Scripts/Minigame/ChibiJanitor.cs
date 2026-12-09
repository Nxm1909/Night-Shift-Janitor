using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// The janitor walking on the AR mini map: the game's own character model (walk / sweep animations) when one is
    /// assigned, else a chibi built from primitives. Moves in the area's local space (real-scale metres) and slides
    /// along the baked colliders of the map.
    /// </summary>
    public sealed class ChibiJanitor : MonoBehaviour
    {
        public float Height { get; private set; } = 2.5f;
        public float Speed = 9f;            // map metres per second (the map is shown ~1:80)
        public Rect Walkable;               // local XZ rectangle
        /// <summary>Optional floor test in map space (ArWalkGrid): the chibi never steps where it returns false.</summary>
        public System.Func<Vector3, bool> CanStand;

        Transform _body;
        Transform _broom;
        float _walkPhase;
        float _cleanPhase;
        Transform _root;
        Material _material;
        Animator _animator;
        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int SweepId = Animator.StringToHash("Sweep");

        public static ChibiJanitor Create(Transform areaRoot, float height, Material material, GameObject model = null)
        {
            var go = new GameObject("Chibi Janitor");
            go.transform.SetParent(areaRoot, false);
            var chibi = go.AddComponent<ChibiJanitor>();
            chibi._root = areaRoot;
            chibi._material = material;
            chibi.Height = height;
            chibi.Build(model);
            return chibi;
        }

        void Build(GameObject model)
        {
            float h = Height;
            _body = new GameObject("Body").transform;
            _body.SetParent(transform, false);
            if (model != null)
            {
                ArModel.Spawn(model, _body, h, out _animator);
                return;
            }
            var uniform = new Color(0.16f, 0.36f, 0.62f);
            var skin = new Color(1f, 0.82f, 0.68f);
            var cap = new Color(0.95f, 0.75f, 0.15f);
            var dark = new Color(0.15f, 0.15f, 0.18f);
            Part(PrimitiveType.Capsule, _body, new Vector3(0, h * 0.27f, 0), new Vector3(h * 0.34f, h * 0.22f, h * 0.30f), uniform);
            Part(PrimitiveType.Sphere, _body, new Vector3(0, h * 0.68f, 0), Vector3.one * h * 0.46f, skin);   // big chibi head
            Part(PrimitiveType.Cylinder, _body, new Vector3(0, h * 0.89f, 0), new Vector3(h * 0.44f, h * 0.05f, h * 0.44f), cap);
            Part(PrimitiveType.Cube, _body, new Vector3(0, h * 0.86f, h * 0.2f), new Vector3(h * 0.3f, h * 0.03f, h * 0.18f), cap); // visor
            Part(PrimitiveType.Sphere, _body, new Vector3(-h * 0.08f, h * 0.7f, h * 0.21f), Vector3.one * h * 0.06f, dark);
            Part(PrimitiveType.Sphere, _body, new Vector3(h * 0.08f, h * 0.7f, h * 0.21f), Vector3.one * h * 0.06f, dark);
            _broom = new GameObject("Broom").transform;
            _broom.SetParent(_body, false);
            _broom.localPosition = new Vector3(h * 0.22f, h * 0.3f, h * 0.08f);
            Part(PrimitiveType.Cylinder, _broom, new Vector3(0, 0, 0), new Vector3(h * 0.04f, h * 0.32f, h * 0.04f), new Color(0.55f, 0.35f, 0.2f));
            Part(PrimitiveType.Cube, _broom, new Vector3(0, -h * 0.33f, 0), new Vector3(h * 0.2f, h * 0.08f, h * 0.06f), cap);
        }

        void Part(PrimitiveType type, Transform parent, Vector3 position, Vector3 scale, Color color)
        {
            var part = ArPrimitives.Create(type, parent, _material, color).transform;
            part.localPosition = position;
            part.localScale = scale;
        }

        /// <param name="worldDirection">desired direction in world space, magnitude 0..1</param>
        public void Move(Vector3 worldDirection, float deltaTime)
        {
            Vector3 local = _root.InverseTransformDirection(worldDirection);
            local.y = 0f;
            float amount = Mathf.Min(local.magnitude, 1f);
            if (_animator != null) _animator.SetFloat(SpeedId, amount < 0.05f ? 0f : Mathf.Lerp(0.35f, 0.75f, amount), 0.1f, deltaTime);
            if (amount < 0.05f)
            {
                _walkPhase = 0f;
                _body.localPosition = Vector3.Lerp(_body.localPosition, Vector3.zero, deltaTime * 10f);
                return;
            }
            Vector3 dir = local / local.magnitude;
            transform.localRotation = Quaternion.Slerp(transform.localRotation, Quaternion.LookRotation(dir), deltaTime * 12f);
            float step = Speed * amount * deltaTime;
            Vector3 next = transform.localPosition + SlideStep(dir, step);
            next.x = Mathf.Clamp(next.x, Walkable.xMin, Walkable.xMax);
            next.z = Mathf.Clamp(next.z, Walkable.yMin, Walkable.yMax);
            transform.localPosition = KeepOnFloor(transform.localPosition, next);
            _walkPhase += deltaTime * 14f * amount;
            if (_animator == null) _body.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(_walkPhase)) * Height * 0.06f, 0f);
        }

        /// <summary>Stays on the reachable floor: tries the whole step, then each axis alone (sliding along the edge).</summary>
        Vector3 KeepOnFloor(Vector3 current, Vector3 next)
        {
            if (CanStand == null || CanStand(next) || !CanStand(current)) return next;
            var alongX = new Vector3(next.x, next.y, current.z);
            if (CanStand(alongX)) return alongX;
            var alongZ = new Vector3(current.x, next.y, next.z);
            if (CanStand(alongZ)) return alongZ;
            return current;
        }

        /// <summary>Local-space step that stops at walls and slides along them.</summary>
        Vector3 SlideStep(Vector3 dir, float step)
        {
            float scale = _root.lossyScale.x;
            float radius = Height * 0.18f;
            Vector3 origin = transform.TransformPoint(0f, 0f, 0f) + _root.up * (Height * 0.35f * scale);
            Vector3 move = dir * step;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Vector3 worldMove = _root.TransformVector(move);
                if (worldMove.sqrMagnitude < 1e-12f) return Vector3.zero;
                if (!Physics.SphereCast(origin, radius * scale, worldMove.normalized, out RaycastHit hit,
                        worldMove.magnitude + radius * 0.2f * scale, ~0, QueryTriggerInteraction.Ignore) ||
                    !hit.collider.transform.IsChildOf(_root))
                    return move;
                Vector3 normal = _root.InverseTransformDirection(hit.normal);
                normal.y = 0f;
                if (normal.sqrMagnitude < 1e-6f) return move;
                move = Vector3.ProjectOnPlane(move, normal.normalized);   // slide along the wall
            }
            return Vector3.zero;
        }

        /// <summary>Banishing pose: the sweep animation of the model, or the chibi's broom.</summary>
        public void PlayClean(bool cleaning, float deltaTime)
        {
            if (_animator != null)
            {
                _animator.SetBool(SweepId, cleaning);
                return;
            }
            if (!cleaning)
            {
                _broom.localRotation = Quaternion.Slerp(_broom.localRotation, Quaternion.identity, deltaTime * 10f);
                return;
            }
            _cleanPhase += deltaTime * 18f;
            _broom.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(_cleanPhase) * 35f);
        }
    }
}
