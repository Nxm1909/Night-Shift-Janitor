using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    [DisallowMultipleComponent]
    public sealed class CeilingBounceLighting : MonoBehaviour
    {
        private const uint CeilingLayer = 1u << 7;
        private const uint ClassroomLayer = 1u << 6;
        private const uint HallwayCeilingLayer = 1u << 4;
        private static readonly Quaternion AimUp = Quaternion.LookRotation(Vector3.up, Vector3.forward);

        [SerializeField] private Transform building;
        [SerializeField] private Material ceilingMaterial;
        [SerializeField] private Light[] sources = System.Array.Empty<Light>();
        [SerializeField] private Light[] classroomSources = System.Array.Empty<Light>();
        [SerializeField] private BoxCollider[] classroomCeilings = System.Array.Empty<BoxCollider>();
        [SerializeField, Min(0f)] private float intensityRatio = 0.22f;
        [SerializeField, Min(0f)] private float classroomIntensityRatio = 0.25f;
        [SerializeField, Min(0f)] private float classroomFillRatio = 0.64f;
        [SerializeField, Min(0.1f)] private float bounceRange = 3.8f;

        private List<(Light source, Light fill, float intensityRatio)> _fills;

        private void OnEnable()
        {
            if (_fills != null)
            {
                LateUpdate();
                return;
            }

            if (building == null || ceilingMaterial == null) return;
            var materials = new List<Material>();
            foreach (MeshRenderer surface in building.GetComponentsInChildren<MeshRenderer>(true))
            {
                surface.GetSharedMaterials(materials);
                if (materials.Contains(ceilingMaterial))
                {
                    surface.renderingLayerMask |= CeilingLayer;
                    if((surface.renderingLayerMask&2u)!=0)surface.renderingLayerMask|=HallwayCeilingLayer;
                }
            }

            MarkClassroomSurfaces();
            _fills = new List<(Light, Light, float)>(sources.Length + 2 * classroomSources.Length);
            AddFills(sources, intensityRatio);
            foreach (Light source in classroomSources)
            {
                if (source == null) continue;
                uint sourceMask=(uint)source.GetUniversalAdditionalLightData().renderingLayers;
                // Keep existing fill brightness, but isolate it with its source room.
                Light fill = CreateLight(source.name + " Classroom Fill", source.transform.position + Vector3.down * 0.8f,
                    Quaternion.identity, LightType.Point, 6.6f, sourceMask==1u?ClassroomLayer:sourceMask);
                _fills.Add((source, fill, classroomFillRatio));
                AddClassroomBounce(source);
            }
            LateUpdate();
        }

        private void AddClassroomBounce(Light source)
        {
            Vector3 origin = source.transform.position + Vector3.down * 1.4f;
            foreach (BoxCollider collider in classroomCeilings)
            {
                if (collider == null) continue;
                Bounds ceiling = collider.bounds;
                float edge = Mathf.Min(ceiling.extents.x - Mathf.Abs(origin.x - ceiling.center.x),
                    ceiling.extents.z - Mathf.Abs(origin.z - ceiling.center.z));
                float height = ceiling.min.y - origin.y;
                if (edge <= 0f || height <= 0f || height > 5f) continue;

                // Keep the light footprint inside the room at ceiling height.
                float radius = Mathf.Min(4.8f, edge * 0.95f);
                float angle = 2f * Mathf.Atan2(radius, height) * Mathf.Rad2Deg;
                float range = Mathf.Sqrt(radius * radius + height * height) + 0.15f;
                Light fill = CreateLight(source.name + " Classroom Ceiling Bounce", origin, AimUp,
                    LightType.Spot, range, CeilingLayer);
                fill.spotAngle = angle;
                fill.innerSpotAngle = angle * 0.48f;
                _fills.Add((source, fill, classroomIntensityRatio));
                break;
            }
        }

        private void MarkClassroomSurfaces()
        {
            if (classroomCeilings.Length == 0) return;
            var rooms = new List<Bounds>(classroomCeilings.Length);
            foreach (BoxCollider ceiling in classroomCeilings)
            {
                if (ceiling == null) continue;
                Bounds room = ceiling.bounds;
                room.Expand(new Vector3(0.24f, 0f, 0.24f));
                room.Encapsulate(room.center + Vector3.down * 4.9f);
                rooms.Add(room);
            }

            foreach (MeshRenderer surface in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (surface.gameObject.scene != gameObject.scene || (surface.renderingLayerMask & CeilingLayer) != 0)
                    continue;
                Bounds geometry = surface.bounds;
                foreach (Bounds room in rooms)
                {
                    if (!room.Contains(geometry.center) || geometry.size.x > room.size.x || geometry.size.z > room.size.z)
                        continue;
                    surface.renderingLayerMask |= ClassroomLayer;
                    break;
                }
            }
        }

        private void AddFills(Light[] fixtures, float ratio)
        {
            foreach (Light source in fixtures)
            {
                if (source == null || source.type != LightType.Spot) continue;

                Light fill = CreateLight(source.name + " Ceiling Bounce", source.transform.position, AimUp,
                    LightType.Spot, bounceRange, (uint)source.GetUniversalAdditionalLightData().renderingLayers==2u?HallwayCeilingLayer:CeilingLayer);
                fill.spotAngle = 148f;
                fill.innerSpotAngle = 104f;
                _fills.Add((source, fill, ratio));
            }
        }

        private Light CreateLight(string name, Vector3 position, Quaternion rotation, LightType type,
            float range, uint renderingLayer)
        {
            var bounce = new GameObject(name);
            bounce.transform.SetParent(transform, false);
            bounce.transform.SetPositionAndRotation(position, rotation);
            Light fill = bounce.AddComponent<Light>();
            fill.enabled = false;
            fill.type = type;
            fill.range = range;
            fill.shadows = LightShadows.None;
            fill.GetUniversalAdditionalLightData().renderingLayers = renderingLayer;
            return fill;
        }

        private void LateUpdate()
        {
            if (_fills == null) return;
            foreach (var (source, fill, ratio) in _fills)
            {
                if (fill == null) continue;
                bool on = source != null && source.isActiveAndEnabled && source.intensity > 0.001f;
                if (fill.enabled != on) fill.enabled = on;
                if (!on) continue;

                float intensity = source.intensity * ratio;
                if (fill.intensity != intensity) fill.intensity = intensity;
                if (fill.color != source.color) fill.color = source.color;
            }
        }

        private void OnDisable()
        {
            if (_fills == null) return;
            foreach (var (_, fill, _) in _fills)
                if (fill != null) fill.enabled = false;
        }
    }
}
