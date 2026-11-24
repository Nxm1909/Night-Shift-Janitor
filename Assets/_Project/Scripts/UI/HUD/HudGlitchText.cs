using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Signal-loss look for a HUD label: violent shake, per-letter jitter, colour flicker and short
    /// horizontal tears. Only the generated mesh moves, so layout groups and localisation are untouched
    /// and the words stay readable.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public sealed class HudGlitchText : MonoBehaviour
    {
        [SerializeField, Min(0f)] private float shakePixels = 5f;
        [SerializeField, Min(0f)] private float letterJitterPixels = 1.6f;
        [SerializeField, Range(0f, 1f)] private float tearChancePerSecond = 0.9f;
        [SerializeField] private Color noiseColor = new(1f, 0.16f, 0.12f, 1f);

        private TMP_Text _text;
        private float _tearUntil;
        private float _tearOffset;
        private int _tearLine = -1;
        private float _seed;
        private Vector3 _kick;
        private float _kickUntil;

        public void Configure(float shake, float jitter)
        {
            shakePixels = Mathf.Max(0f, shake);
            letterJitterPixels = Mathf.Max(0f, jitter);
        }

        private void Awake()
        {
            _text = GetComponent<TMP_Text>();
            _seed = Random.value * 100f;
        }

        private void OnDisable()
        {
            // Rebuild the clean mesh so a re-enabled label does not keep a torn frame.
            if (_text != null) _text.ForceMeshUpdate();
        }

        private void LateUpdate()
        {
            if (_text == null || !_text.enabled) return;
            float time = Time.unscaledTime;

            _text.ForceMeshUpdate();
            TMP_TextInfo info = _text.textInfo;
            if (info == null || info.characterCount == 0) return;

            // Whole label: a hard, irregular shake with occasional kicks, never settling.
            Vector3 shake = new Vector3(
                (Mathf.PerlinNoise(_seed, time * 23f) - 0.5f) * 2f,
                (Mathf.PerlinNoise(_seed + 7.3f, time * 27f) - 0.5f) * 2f, 0f) * shakePixels;
            if (time >= _kickUntil && Random.value < 0.06f)
            {
                _kick = (Vector3)(Random.insideUnitCircle * shakePixels * 2f);
                _kickUntil = time + Random.Range(0.03f, 0.08f);
            }
            if (time < _kickUntil) shake += _kick;

            if (time >= _tearUntil && Random.value < tearChancePerSecond * Time.unscaledDeltaTime * 4f)
            {
                _tearUntil = time + Random.Range(0.05f, 0.16f);
                _tearOffset = Random.Range(-1f, 1f) * (shakePixels * 3f + 6f);
                _tearLine = info.lineCount > 0 ? Random.Range(0, info.lineCount) : 0;
            }
            bool tearing = time < _tearUntil;

            for (int i = 0; i < info.characterCount; i++)
            {
                TMP_CharacterInfo character = info.characterInfo[i];
                if (!character.isVisible) continue;
                int materialIndex = character.materialReferenceIndex;
                int vertexIndex = character.vertexIndex;
                Vector3[] vertices = info.meshInfo[materialIndex].vertices;
                Color32[] colors = info.meshInfo[materialIndex].colors32;

                Vector3 offset = shake + new Vector3(
                    (Mathf.PerlinNoise(i * 1.7f + _seed, time * 31f) - 0.5f) * 2f,
                    (Mathf.PerlinNoise(i * 2.3f + _seed, time * 29f) - 0.5f) * 2f, 0f) * letterJitterPixels;
                if (tearing && character.lineNumber == _tearLine) offset.x += _tearOffset;
                for (int v = 0; v < 4; v++) vertices[vertexIndex + v] += offset;

                if (Random.value < 0.12f)
                {
                    Color32 flicker = Random.value < 0.5f
                        ? (Color32)noiseColor
                        : new Color32(colors[vertexIndex].r, colors[vertexIndex].g, colors[vertexIndex].b,
                            (byte)Random.Range(70, 200));
                    for (int v = 0; v < 4; v++) colors[vertexIndex + v] = flicker;
                }
            }

            for (int m = 0; m < info.meshInfo.Length; m++)
            {
                if (info.meshInfo[m].mesh == null) continue;
                info.meshInfo[m].mesh.vertices = info.meshInfo[m].vertices;
                info.meshInfo[m].mesh.colors32 = info.meshInfo[m].colors32;
                _text.UpdateGeometry(info.meshInfo[m].mesh, m);
            }
        }
    }
}
