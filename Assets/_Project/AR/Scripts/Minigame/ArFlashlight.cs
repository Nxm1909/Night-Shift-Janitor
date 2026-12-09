using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// The janitor's flashlight on the AR map: a soft cone in front of him (same direction as he faces) and a battery
    /// that drains while it is on and recharges while it is off. Monsters inside the cone are lit.
    /// </summary>
    public sealed class ArFlashlight : MonoBehaviour
    {
        public bool On { get; private set; }
        /// <summary>0..1.</summary>
        public float Battery { get; private set; } = 1f;
        public float Range { get; private set; }
        public float HalfAngle { get; private set; } = 30f;

        const float DrainPerSecond = 0.09f, RechargePerSecond = 0.14f, Flicker = 0.18f;
        static readonly Color Beam = new Color(1f, 0.9f, 0.6f, 0.13f);

        Renderer _cone;
        Mesh _mesh;
        float _phase;

        public static ArFlashlight Create(Transform janitor, float height, float range, Material zoneMaterial, Material fallback)
        {
            var go = new GameObject("Flashlight");
            go.transform.SetParent(janitor, false);
            go.transform.localPosition = new Vector3(0f, height * 0.5f, height * 0.15f);
            var light = go.AddComponent<ArFlashlight>();
            light.Range = range;
            light.Build(zoneMaterial != null ? zoneMaterial : fallback);
            return light;
        }

        void Build(Material material)
        {
            _mesh = ConeMesh(Range, Range * Mathf.Tan(HalfAngle * Mathf.Deg2Rad), 28);
            var cone = new GameObject("Beam", typeof(MeshFilter), typeof(MeshRenderer));
            cone.transform.SetParent(transform, false);
            cone.GetComponent<MeshFilter>().sharedMesh = _mesh;
            _cone = cone.GetComponent<MeshRenderer>();
            _cone.sharedMaterial = material;
            _cone.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _cone.receiveShadows = false;
            ArPrimitives.Tint(_cone, Beam);
            _cone.enabled = false;
        }

        public void Toggle() => Set(!On);

        public void Set(bool on)
        {
            if (on && Battery < 0.05f) on = false;
            On = on;
        }

        /// <summary>Battery and beam for this frame.</summary>
        public void Tick(float dt)
        {
            Battery = Mathf.Clamp01(Battery + (On ? -DrainPerSecond : RechargePerSecond) * dt);
            if (On && Battery <= 0f) On = false;
            _phase += dt * 30f;
            // a weak battery makes the beam stutter
            bool stutter = On && Battery < Flicker && Mathf.PerlinNoise(_phase, 0.3f) < 0.35f;
            _cone.enabled = On && !stutter;
        }

        /// <summary>Whether a map-space point is inside the beam (the janitor's map position and facing).</summary>
        public bool Lights(Vector3 mapPoint, Transform mapRoot)
        {
            if (!On || !_cone.enabled) return false;
            Vector3 origin = mapRoot.InverseTransformPoint(transform.position);
            Vector3 forward = mapRoot.InverseTransformDirection(transform.forward);
            Vector3 d = mapPoint - origin;
            d.y = 0f;
            forward.y = 0f;
            float distance = d.magnitude;
            if (distance > Range || distance < 1e-4f) return distance < 1e-4f;
            return Vector3.Angle(forward, d) <= HalfAngle;
        }

        static Mesh ConeMesh(float length, float radius, int segments)
        {
            var vertices = new Vector3[segments + 2];
            vertices[0] = Vector3.zero;
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                vertices[i + 1] = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius * 0.35f, length);   // flattened: lies over the floor
            }
            vertices[segments + 1] = new Vector3(0f, 0f, length);
            var triangles = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                int a = i + 1, b = (i + 1) % segments + 1;
                triangles[i * 6] = 0; triangles[i * 6 + 1] = b; triangles[i * 6 + 2] = a;                       // sides
                triangles[i * 6 + 3] = segments + 1; triangles[i * 6 + 4] = a; triangles[i * 6 + 5] = b;        // far cap
            }
            var mesh = new Mesh { name = "Flashlight Cone", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
