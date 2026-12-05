using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>Assign moving characters and equipment to their current lighting region.</summary>
    [DefaultExecutionOrder(250), DisallowMultipleComponent]
    public sealed class RoomLightingRegions : MonoBehaviour
    {
        [Serializable] public struct Region { public string name; public Bounds bounds; public uint mask; }
        [SerializeField] private Region[] regions=Array.Empty<Region>();
        private readonly HashSet<Renderer> moving=new();
        private float nextRefresh;
        private GameObject held;
        private Light[] heldLights=Array.Empty<Light>();
        private uint managedMask;
        public uint MaskAt(Vector3 position)
        {
            foreach(var region in regions)if(region.bounds.Contains(position))return 1u|region.mask;
            return 1u|2u;
        }
        public void RegisterMovingObject(GameObject root)
        {if(root)foreach(var surface in root.GetComponentsInChildren<Renderer>(true))moving.Add(surface);}
        private void OnEnable()
        {
            managedMask=2u;foreach(var region in regions)managedMask|=region.mask;
            foreach(var surface in FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include,FindObjectsSortMode.None))moving.Add(surface);
            foreach(var body in FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,FindObjectsSortMode.None))RegisterMovingObject(body.gameObject);
        }
        private void LateUpdate()
        {
            if(Time.unscaledTime<nextRefresh)return;
            nextRefresh=Time.unscaledTime+.2f;
            var visual=InventorySystem.Instance?InventorySystem.Instance.ActiveHeldVisual:null;
            if(held!=visual)
            {
                held=visual;RegisterMovingObject(visual);
                heldLights=held?held.GetComponentsInChildren<Light>(true):Array.Empty<Light>();
            }
            moving.RemoveWhere(r=>!r);
            foreach(var surface in moving)
            {
                uint current=surface.renderingLayerMask;
                // Encounter close-ups can temporarily isolate a model on a
                // dedicated light layer. Do not override that exclusive pose.
                if((current&1u)==0)continue;
                uint desired=(current&~managedMask)|MaskAt(surface.bounds.center);
                if(current!=desired)surface.renderingLayerMask=desired;
            }
            foreach(var light in heldLights)if(light)
                light.GetUniversalAdditionalLightData().renderingLayers=uint.MaxValue;
        }
    }
}
