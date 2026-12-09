using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>Assign moving characters and equipment to their current lighting region.</summary>
    [DefaultExecutionOrder(250), DisallowMultipleComponent]
    public sealed class RoomLightingRegions : MonoBehaviour
    {
        [Serializable] public struct Region { public string name; public Bounds bounds; public uint mask; }
        [SerializeField] private Region[] regions=Array.Empty<Region>();
        [SerializeField] private Region[] cabins=Array.Empty<Region>();
        [SerializeField] private Renderer[] cabinSurfaces=Array.Empty<Renderer>();
        [SerializeField] private Color cabinAmbient=new(.15f,.15f,.17f,1f);
        private readonly Dictionary<Renderer,(LightProbeUsage usage,MaterialPropertyBlock block)> cabinOriginals=new();
        private readonly Dictionary<Renderer,(LightProbeUsage usage,MaterialPropertyBlock block,uint mask)> cabinPassengers=new();
        private SphericalHarmonicsL2[] cabinProbes;
        private uint cabinMask;
        private LightingModeController lightingMode;
        private readonly HashSet<Renderer> moving=new();
        private float nextRefresh;
        private GameObject held;
        private Light[] heldLights=Array.Empty<Light>();
        private uint managedMask;
        public uint MaskAt(Vector3 position)
        {
            foreach(var cabin in cabins)if(cabin.bounds.Contains(position))return cabin.mask;
            foreach(var region in regions)if(region.bounds.Contains(position))return 1u|region.mask;
            return 1u|2u;
        }
        public void RegisterMovingObject(GameObject root)
        {if(root)foreach(var surface in root.GetComponentsInChildren<Renderer>(true))moving.Add(surface);}
        private void OnEnable()
        {
            managedMask=2u;foreach(var region in regions)managedMask|=region.mask;
            cabinMask=0;foreach(var cabin in cabins){managedMask|=cabin.mask;cabinMask|=cabin.mask;}
            lightingMode=NightShiftJanitor.Core.SceneLookup.Find<LightingModeController>();
            // A fixed, cheap ambient probe keeps the same cabin materials from turning
            // blue outdoors or changing brightness when the player teleports indoors.
            var ambient=new SphericalHarmonicsL2();ambient.AddAmbientLight(cabinAmbient.linear);
            cabinProbes=new[]{ambient};
            foreach(var surface in cabinSurfaces)
            {
                if(!surface)continue;
                var original=new MaterialPropertyBlock();surface.GetPropertyBlock(original);
                cabinOriginals[surface]=(surface.lightProbeUsage,original);
                var block=new MaterialPropertyBlock();surface.GetPropertyBlock(block);
                block.CopySHCoefficientArraysFrom(cabinProbes);
                surface.lightProbeUsage=LightProbeUsage.CustomProvided;
                surface.SetPropertyBlock(block);
            }
            foreach(var surface in FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include,FindObjectsSortMode.None))moving.Add(surface);
            foreach(var body in FindObjectsByType<Rigidbody>(FindObjectsInactive.Include,FindObjectsSortMode.None))RegisterMovingObject(body.gameObject);
        }
        private void OnDisable()
        {
            foreach(var entry in cabinOriginals)
                if(entry.Key){entry.Key.lightProbeUsage=entry.Value.usage;entry.Key.SetPropertyBlock(entry.Value.block);}
            cabinOriginals.Clear();
            foreach(var entry in cabinPassengers)
                if(entry.Key){entry.Key.renderingLayerMask=entry.Value.mask;entry.Key.lightProbeUsage=entry.Value.usage;entry.Key.SetPropertyBlock(entry.Value.block);}
            cabinPassengers.Clear();
        }
        private void Start()
        {
            // LightingModeController initializes outdoor renderers first and disables
            // their world probes. Cabins opt back into their own fixed probe afterwards.
            foreach(var surface in cabinSurfaces)
                if(surface)surface.lightProbeUsage=LightProbeUsage.CustomProvided;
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
            moving.RemoveWhere(r=>{if(r)return false;cabinPassengers.Remove(r);return true;});
            foreach(var surface in moving)
            {
                uint current=surface.renderingLayerMask;
                // Encounter close-ups can temporarily isolate a model on a
                // dedicated light layer. Do not override that exclusive pose.
                if((current&1u)==0&&(current&cabinMask)==0)continue;
                uint region=MaskAt(surface.bounds.center);
                uint desired=(current&~(managedMask|1u))|region;
                if(current!=desired)surface.renderingLayerMask=desired;
                if((region&cabinMask)!=0)
                {
                    if(!cabinPassengers.ContainsKey(surface))
                    {
                        var original=new MaterialPropertyBlock();surface.GetPropertyBlock(original);
                        cabinPassengers[surface]=(surface.lightProbeUsage,original,current);
                        var block=new MaterialPropertyBlock();surface.GetPropertyBlock(block);
                        // Copy only SH values; keep outline and gameplay material overrides.
                        block.CopySHCoefficientArraysFrom(cabinProbes);surface.SetPropertyBlock(block);
                    }
                    surface.lightProbeUsage=LightProbeUsage.CustomProvided;
                }
                else if(cabinPassengers.TryGetValue(surface,out var cached))
                {
                    surface.SetPropertyBlock(cached.block);
                    bool playerSurface=PlayerInputs.Instance&&surface.transform.IsChildOf(PlayerInputs.Instance.transform);
                    surface.lightProbeUsage=playerSurface&&lightingMode
                        ?(lightingMode.IsIndoors?LightProbeUsage.BlendProbes:LightProbeUsage.Off):cached.usage;
                    cabinPassengers.Remove(surface);
                }
            }
            foreach(var light in heldLights)if(light)
                light.GetUniversalAdditionalLightData().renderingLayers=uint.MaxValue;
        }
    }
}
