using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    internal sealed class MenuTitleLettering : BaseMeshEffect
    {
        private static readonly Color32 Highlight = new Color32(249, 121, 80, 255);
        private static readonly Color32 Face = new Color32(157, 36, 32, 255);
        private static readonly Color32 Edge = new Color32(117, 29, 27, 255);
        private static readonly Color32 Extrusion = new Color32(53, 14, 19, 255);
        private static readonly Color32 Shadow = new Color32(11, 7, 9, 190);
        private readonly List<UIVertex> _glyphs = new();
        private readonly List<UIVertex> _layers = new();

        public override void ModifyMesh(VertexHelper vertices)
        {
            if (!IsActive()) return;

            _glyphs.Clear();
            _layers.Clear();
            vertices.GetUIVertexStream(_glyphs);
            AppendLayer(new Vector2(9f, -11f), Shadow);
            for (int step = 6; step >= 1; step--)
                AppendLayer(new Vector2(step, -step), Color32.Lerp(Edge, Extrusion, step / 6f));

            // Unity UI Text emits two triangles per glyph. Light each glyph from the top.
            for (int i = 0; i + 5 < _glyphs.Count; i += 6)
            {
                float bottom = _glyphs[i].position.y;
                float top = bottom;
                for (int j = i + 1; j < i + 6; j++)
                {
                    bottom = Mathf.Min(bottom, _glyphs[j].position.y);
                    top = Mathf.Max(top, _glyphs[j].position.y);
                }

                for (int j = i; j < i + 6; j++)
                {
                    UIVertex vertex = _glyphs[j];
                    vertex.color = Color32.Lerp(Face, Highlight,
                        Mathf.InverseLerp(bottom, top, vertex.position.y));
                    _layers.Add(vertex);
                }
            }

            vertices.Clear();
            vertices.AddUIVertexTriangleStream(_layers);
        }

        private void AppendLayer(Vector2 offset, Color32 color)
        {
            foreach (UIVertex glyph in _glyphs)
            {
                UIVertex vertex = glyph;
                vertex.position += (Vector3)offset;
                vertex.color = color;
                _layers.Add(vertex);
            }
        }
    }
}
