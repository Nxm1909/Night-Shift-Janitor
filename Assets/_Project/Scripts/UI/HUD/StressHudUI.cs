using TMPro;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public sealed class StressHudUI : MonoBehaviour
    {
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private TMP_Text stressText;

        private void OnEnable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged += OnStressChanged;
            }

            Refresh();
        }

        private void Start()
        {
            Refresh();
        }

        private void OnDisable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged -= OnStressChanged;
            }
        }

        private void OnStressChanged(StressChange change)
        {
            Refresh();
        }

        private void Refresh()
        {
            if (stressSystem != null && stressText != null)
            {
                stressText.SetText("{0}%", Mathf.RoundToInt(stressSystem.NormalizedStress * 100f));
            }
        }
    }
}
