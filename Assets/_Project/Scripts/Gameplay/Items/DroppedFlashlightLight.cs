using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    /// <summary>
    /// Keeps a flashlight shining after the player drops it while it is on: the dropped world model gets a copy
    /// of the held beam, and picking it back up hands the player a lit flashlight again.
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
            if (_beam == null)
            {
                var go = new GameObject("Dropped Flashlight Beam");
                go.transform.SetParent(transform, false);
                _beam = go.AddComponent<Light>();
            }

            // Aim where the player was pointing at the moment of the drop; the beam then tumbles with the model.
            _beam.transform.SetPositionAndRotation(transform.position, source.transform.rotation);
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
    }
}
