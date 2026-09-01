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
                stressSystem.SetStress(playerDataManager.Data.stress.currentStress, this);
            }
        }

        private void OnStressChanged(StressChange change)
        {
            if (playerDataManager == null)
            {
                return;
            }

            PlayerSaveData data = playerDataManager.Data;

            if (data.stress.currentStress == change.Current)
            {
                return;
            }

            data.stress.currentStress = change.Current;
            playerDataManager.ReplaceData(data);
        }

        private void OnPlayerDataChanged(PlayerSaveData data)
        {
            if (data != null && stressSystem != null)
            {
                stressSystem.SetStress(data.stress.currentStress, this);
            }
        }
    }
}
