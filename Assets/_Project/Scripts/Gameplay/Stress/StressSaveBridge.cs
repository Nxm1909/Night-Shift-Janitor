using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressSaveBridge : MonoBehaviour
    {
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private PlayerDataManager playerDataManager;

        private void OnEnable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged += OnStressChanged;
            }

            if (playerDataManager != null)
            {
                playerDataManager.DataChanged += OnPlayerDataChanged;
            }
        }

        private void Start()
        {
            SynchronizeFromSave();
        }

        private void OnDisable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged -= OnStressChanged;
            }

            if (playerDataManager != null)
            {
                playerDataManager.DataChanged -= OnPlayerDataChanged;
            }
        }

        public void SynchronizeFromSave()
        {
            if (stressSystem != null && playerDataManager != null)
            {
                stressSystem.SetStress(playerDataManager.Data.stress, this);
            }
        }

        private void OnStressChanged(StressChange change)
        {
            if (playerDataManager != null)
            {
                playerDataManager.SetStress(change.Current);
            }
        }

        private void OnPlayerDataChanged(PlayerSaveData data)
        {
            if (data != null && stressSystem != null)
            {
                stressSystem.SetStress(data.stress, this);
            }
        }
    }
}
