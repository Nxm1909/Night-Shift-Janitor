using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// A trash spot on the AR map: the enlarged trash, centred on the spot, inside a large soft green disc on the floor
    /// that shows the cleaning reach. Walk the chibi into the disc and clean; the disc brightens while it is the target.
    /// </summary>
    public sealed class ArTrash : MonoBehaviour
    {
        public ArTrashPoint Point { get; private set; }
        public bool Cleared { get; private set; }
        public float Progress { get; private set; }

        static readonly Color ZoneColour = new Color(0.2f, 1f, 0.55f, 1f);
        const float ZoneAlpha = 0.16f, TargetAlpha = 0.34f;

        Renderer _zone;
        Transform _visual;
        float _phase;
        float _clearTime = -1f;
        bool _targeted;

        /// <param name="position">map-space position (the catalog point, or a reachable cell it was moved to)</param>
        /// <param name="zoneRadius">cleaning reach in map metres, drawn as the floor disc</param>
        /// <param name="zoneMaterial">transparent material for the disc (opaque primitive material if missing)</param>
        public static ArTrash Create(Transform areaRoot, ArTrashPoint point, Vector3 position, GameObject visualPrefab, float size,
            Material primitiveMaterial, Material zoneMaterial, float zoneRadius)
        {
            var go = new GameObject("Trash " + point.id);
            go.transform.SetParent(areaRoot, false);
            go.transform.localPosition = position;
            var trash = go.AddComponent<ArTrash>();
            trash.Point = point;
            trash._phase = Random.value * 6f;
            trash.Build(visualPrefab, size, primitiveMaterial, zoneMaterial, zoneRadius);
            return trash;
        }

        /// <summary>The chibi is within reach of this spot (brighter disc).</summary>
        public void SetTargeted(bool targeted) => _targeted = targeted;

        void Build(GameObject visualPrefab, float size, Material primitiveMaterial, Material zoneMaterial, float zoneRadius)
        {
            if (visualPrefab != null)
            {
                _visual = Instantiate(visualPrefab, transform, false).transform;
                foreach (var c in _visual.GetComponentsInChildren<Collider>()) Destroy(c);
                FitVisual(size);
            }
            else
            {
                var bag = ArPrimitives.Create(PrimitiveType.Sphere, transform, primitiveMaterial, new Color(0.1f, 0.1f, 0.1f)).transform;
                bag.localScale = new Vector3(size, size * 0.8f, size);
                bag.localPosition = new Vector3(0, size * 0.4f, 0);
                _visual = bag;
            }
            // Cleaning reach on the floor: a flat, soft disc (a cylinder 2 units tall, squashed), just above the floor.
            bool soft = zoneMaterial != null;
            var zone = ArPrimitives.Create(PrimitiveType.Cylinder, transform, soft ? zoneMaterial : primitiveMaterial,
                soft ? WithAlpha(ZoneAlpha) : ZoneColour * 0.6f);
            zone.name = "Clean Zone";
            zone.transform.localScale = new Vector3(zoneRadius * 2f, 0.01f, zoneRadius * 2f);
            zone.transform.localPosition = new Vector3(0f, 0.04f, 0f);
            _zone = zone.GetComponent<Renderer>();
            _zone.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _zone.receiveShadows = false;
            if (!soft) _zone.transform.localScale = new Vector3(zoneRadius * 2f, 0.002f, zoneRadius * 2f);
        }

        /// <summary>
        /// Scales the visual to <paramref name="size"/> metres on its largest side and centres it on the trash point (the
        /// marker and the cleaning reach), resting on the floor. The PC trash meshes sit several units away from their
        /// prefab's pivot, so without centring the enlarged can was drawn far from the spot that actually gets cleaned.
        /// Bounds are taken in this object's local space, so a tilted or turned map does not distort them.
        /// </summary>
        void FitVisual(float size)
        {
            if (!TryLocalBounds(out var bounds)) return;
            float largest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            if (largest < 1e-5f) return;
            float factor = size / largest;
            // the visual root sits at this object's origin, so scaling it scales the local bounds about the origin
            _visual.localScale *= factor;
            _visual.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) * factor;
        }

        bool TryLocalBounds(out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            foreach (var filter in _visual.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                Matrix4x4 m = toLocal * filter.transform.localToWorldMatrix;
                Bounds b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(corner);
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                    else bounds.Encapsulate(p);
                }
            }
            return any;
        }

        static Color WithAlpha(float alpha) => new Color(ZoneColour.r, ZoneColour.g, ZoneColour.b, alpha);

        /// <returns>true when this call finished the cleaning.</returns>
        public bool AddCleaning(float amount)
        {
            if (Cleared) return false;
            Progress = Mathf.Clamp01(Progress + amount);
            if (Progress < 1f) return false;
            Cleared = true;
            _clearTime = Time.time;
            return true;
        }

        public void ResetCleaning()
        {
            if (!Cleared) Progress = 0f;
        }

        void Update()
        {
            if (Cleared)
            {
                float t = (Time.time - _clearTime) / 0.4f;
                transform.localScale = Vector3.one * Mathf.Max(0f, 1f - t);
                if (t >= 1f) gameObject.SetActive(false);
                return;
            }
            _phase += Time.deltaTime * 3f;
            if (_zone != null)
            {
                // a gentle breathing glow, stronger while the chibi is in reach
                float pulse = 0.5f + 0.5f * Mathf.Sin(_phase);
                ArPrimitives.Tint(_zone, WithAlpha((_targeted ? TargetAlpha : ZoneAlpha) * (0.75f + 0.25f * pulse)));
            }
            if (_visual != null) _visual.localRotation = Quaternion.Euler(0f, Mathf.Sin(_phase * 3f) * 25f * Progress, 0f);
        }
    }
}
