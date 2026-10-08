using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightShiftJanitor.Utilities
{
    public sealed class ModelFadeOut : MonoBehaviour
    {
        private readonly Dictionary<Renderer, Material[]> _originals = new Dictionary<Renderer, Material[]>();
        private readonly List<Material> _temporary = new List<Material>();

        public static void Hide(GameObject character, float seconds = 0.7f)
        {
            if (character == null) return;
            if (!Application.isPlaying || !character.activeInHierarchy) { character.SetActive(false); return; }
            var fade = character.GetComponent<ModelFadeOut>();
            if (fade == null) fade = character.AddComponent<ModelFadeOut>();
            fade.StopAllCoroutines();
            fade.RestoreMaterials();
            fade.StartCoroutine(fade.Fade(seconds));
        }

        private IEnumerator Fade(float seconds)
        {
            foreach (var renderer in GetComponentsInChildren<Renderer>())
            {
                var originals = renderer.sharedMaterials;
                _originals[renderer] = originals;
                var copies = new Material[originals.Length];
                for (int i = 0; i < copies.Length; i++)
                {
                    if (originals[i] == null) continue;
                    var material = new Material(originals[i]);
                    copies[i] = material;
                    _temporary.Add(material);
                    if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1);
                    if (material.HasProperty("_Mode")) material.SetFloat("_Mode", 3);
                    if (material.HasProperty("_AlphaClip")) material.SetFloat("_AlphaClip", 0);
                    material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    material.SetInt("_ZWrite", 0);
                    material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    material.EnableKeyword("_ALPHABLEND_ON");
                    material.DisableKeyword("_ALPHATEST_ON");
                    material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    material.SetShaderPassEnabled("ShadowCaster", false);
                    material.renderQueue = (int)RenderQueue.Transparent;
                }
                renderer.sharedMaterials = copies;
            }
            float elapsed = 0;
            while (elapsed < seconds)
            {
                elapsed += Time.deltaTime;
                float alpha = 1f - Mathf.Clamp01(elapsed / Mathf.Max(0.01f, seconds));
                foreach (var material in _temporary)
                    foreach (string property in new[] { "_BaseColor", "_Color" })
                        if (material.HasProperty(property))
                        {
                            Color color = material.GetColor(property);
                            color.a = alpha;
                            material.SetColor(property, color);
                        }
                yield return null;
            }
            gameObject.SetActive(false);
        }

        private void RestoreMaterials()
        {
            foreach (var pair in _originals) if (pair.Key != null) pair.Key.sharedMaterials = pair.Value;
            _originals.Clear();
            foreach (var material in _temporary) if (material != null) Destroy(material);
            _temporary.Clear();
        }

        private void OnDisable() { StopAllCoroutines(); RestoreMaterials(); }
    }
}
