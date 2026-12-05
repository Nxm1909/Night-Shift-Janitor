using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    /// <summary>
    /// Keeps a flashlight shining after the player drops it while it is on: the dropped world model's physics body
    /// gets a copy of the held beam that moves with it, and picking it back up hands the player a lit flashlight again.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DroppedFlashlightLight : MonoBehaviour
    {
        private Light _beam;

        public bool IsLit => _beam != null && _beam.enabled;

        /// <summary>Adds the beam to <paramref name="dropped"/> when <paramref name="held"/> is currently on.</summary>
        public static DroppedFlashlightLight Attach(GameObject dropped, FlashlightHeldVisual held)
        {
            if (dropped == null || held == null || !held.IsOn || held.BeamLight == null) return null;
            if (!dropped.TryGetComponent(out DroppedFlashlightLight keeper)) keeper = dropped.AddComponent<DroppedFlashlightLight>();
            keeper.CopyBeam(held.BeamLight, held.FullBeamIntensity);
            return keeper;
        }

        private void CopyBeam(Light source, float fullIntensity)
        {
            // The prefab root stays where it spawned; only the Rigidbody body falls and rolls, so the beam rides on it.
            Rigidbody body = GetComponentInChildren<Rigidbody>();
            Transform model = body != null ? body.transform : transform;
            if (_beam == null)
            {
                var go = new GameObject("Dropped Flashlight Beam");
                go.transform.SetParent(model, false);
                _beam = go.AddComponent<Light>();
            }

            // Shine out of the lens along the barrel (the authored "Spot Light" anchor), starting just past the
            // lens so the flashlight's own mesh never shadows its beam.
            Transform aim = model.Find("Spot Light");
            Vector3 forward = aim != null ? aim.forward : model.forward;
            Vector3 lens = model.position;
            if (model.TryGetComponent(out MeshFilter meshFilter) && meshFilter.sharedMesh != null)
            {
                Bounds local = meshFilter.sharedMesh.bounds;
                Vector3 localForward = model.InverseTransformDirection(forward).normalized;
                lens = model.TransformPoint(local.center + localForward * Vector3.Dot(local.extents, Abs(localForward)));
            }
            _beam.transform.SetPositionAndRotation(lens + forward * 0.02f, Quaternion.LookRotation(forward, model.up));
            _beam.type = source.type;
            _beam.color = source.color;
            _beam.useColorTemperature = source.useColorTemperature;
            _beam.colorTemperature = source.colorTemperature;
            _beam.intensity = fullIntensity > 0f ? fullIntensity : source.intensity;
            _beam.range = source.range;
            _beam.spotAngle = source.spotAngle;
            _beam.innerSpotAngle = source.innerSpotAngle;
            _beam.cookie = source.cookie;
            _beam.shadows = source.shadows;
            _beam.shadowStrength = source.shadowStrength;
            _beam.renderMode = source.renderMode;
            _beam.cullingMask = source.cullingMask;
            _beam.renderingLayerMask = source.renderingLayerMask;
            _beam.enabled = true;
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }
}
