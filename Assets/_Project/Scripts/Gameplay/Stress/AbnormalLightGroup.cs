using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class AbnormalLightGroup : MonoBehaviour
    {
        [Serializable]
        public sealed class LightCandidate
        {
            public Light light = null;
            public Renderer emissiveRenderer = null;
            [Min(0)] public int materialIndex;
            public bool protectedLight;
            [Min(0f)] public float selectionWeight = 1f;
        }

        [SerializeField] private string stableId = "LightGroup";
        [SerializeField] private AbnormalArea area;
        [SerializeField, Min(0f)] private float selectionWeight = 1f;
        [SerializeField] private List<LightCandidate> candidates = new();
        private bool _reserved;

        public string StableId => stableId;
        public AbnormalArea Area => area;
        public float SelectionWeight => selectionWeight;
        public IReadOnlyList<LightCandidate> Candidates => candidates;

        public bool TryReserve()
        {
            if (_reserved)
            {
                return false;
            }

            _reserved = true;
            return true;
        }

        public void Release()
        {
            _reserved = false;
        }

        public bool Matches(in AbnormalContext context)
        {
            return area == null || area == context.CurrentArea;
        }
    }
}
