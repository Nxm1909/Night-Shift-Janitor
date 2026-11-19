using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>A trash spot on the AR map: enlarged so it can be seen on the table, with a bobbing marker.</summary>
    public sealed class ArTrash : MonoBehaviour
    {
        public ArTrashPoint Point { get; private set; }
        public bool Cleared { get; private set; }
        public float Progress { get; private set; }

        Transform _marker;
        Transform _visual;
        float _phase;
        float _markerHeight;
        float _clearTime = -1f;

        public static ArTrash Create(Transform areaRoot, ArTrashPoint point, GameObject visualPrefab, float size, Material primitiveMaterial)
        {
            var go = new GameObject("Trash " + point.id);
            go.transform.SetParent(areaRoot, false);
            go.transform.localPosition = point.localPosition;
            var trash = go.AddComponent<ArTrash>();
            trash.Point = point;
            trash._phase = Random.value * 6f;
            trash.Build(visualPrefab, size, primitiveMaterial);
            return trash;
        }

        void Build(GameObject visualPrefab, float size, Material primitiveMaterial)
        {
            if (visualPrefab != null)
            {
                _visual = Instantiate(visualPrefab, transform, false).transform;
                foreach (var c in _visual.GetComponentsInChildren<Collider>()) Destroy(c);
                // normalise the visual to `size` metres on its largest side
                var renderers = _visual.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    var bounds = renderers[0].bounds;
                    foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                    float largest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) / Mathf.Max(transform.lossyScale.x, 1e-6f);
                    if (largest > 1e-4f) _visual.localScale *= size / largest;
                }
            }
            else
            {
                var bag = ArPrimitives.Create(PrimitiveType.Sphere, transform, primitiveMaterial, new Color(0.1f, 0.1f, 0.1f)).transform;
                bag.localScale = new Vector3(size, size * 0.8f, size);
                bag.localPosition = new Vector3(0, size * 0.4f, 0);
                _visual = bag;
            }
            // Bright base colour only: a runtime _EMISSION keyword can be stripped from the player's shader variants.
            var marker = ArPrimitives.Create(PrimitiveType.Cylinder, transform, primitiveMaterial, new Color(0.2f, 1f, 0.55f));
            marker.name = "Marker";
            marker.transform.localScale = new Vector3(size * 0.35f, size * 0.05f, size * 0.35f);
            _markerHeight = size * 1.6f;
            _marker = marker.transform;
        }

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
            if (_marker != null)
            {
                _marker.localPosition = new Vector3(0f, _markerHeight + Mathf.Sin(_phase) * _markerHeight * 0.12f, 0f);
                _marker.Rotate(0f, 90f * Time.deltaTime, 0f, Space.Self);
            }
            if (_visual != null) _visual.localRotation = Quaternion.Euler(0f, Mathf.Sin(_phase * 3f) * 25f * Progress, 0f);
        }
    }
}
