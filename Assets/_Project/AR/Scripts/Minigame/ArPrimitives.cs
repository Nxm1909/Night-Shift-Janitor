using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Runtime primitives for the AR scene. CreatePrimitive's built-in default material does not exist in the URP
    /// player (renders magenta), so every primitive gets the scene's authored URP material and a per-renderer tint.
    /// </summary>
    public static class ArPrimitives
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int LegacyColor = Shader.PropertyToID("_Color");
        static MaterialPropertyBlock _block;

        public static GameObject Create(PrimitiveType type, Transform parent, Material material, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            var renderer = go.GetComponent<Renderer>();
            if (material != null) renderer.sharedMaterial = material;
            _block ??= new MaterialPropertyBlock();
            _block.Clear();
            _block.SetColor(BaseColor, color);
            _block.SetColor(LegacyColor, color);
            renderer.SetPropertyBlock(_block);
            return go;
        }
    }
}
