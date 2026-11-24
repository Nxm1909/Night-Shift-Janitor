using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressSaveBridge : MonoBehaviour
    {
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private PlayerDataManager playerDataManager;
        private bool _synchronizationSuspended;

        private void OnEnable()
        {
            if (stressSystem != null)
            {
                stressSystem.StressChanged += OnStressChanged;
            }
            BindPlayerDataManager();
            if (playerDataManager != null)
                playerDataManager.DataChanged += OnPlayerDataChanged;
        }

        private void Start()
        {
            BindPlayerDataManager();
            if (playerDataManager != null)
                playerDataManager.DataChanged -= OnPlayerDataChanged;
            if (playerDataManager != null)
                playerDataManager.DataChanged += OnPlayerDataChanged;
            SynchronizeFromSave();
        }

        public void BindPlayerDataManager()
        {
            PlayerDataManager liveManager = PlayerDataManager.Instance;
            if (liveManager != null && playerDataManager != liveManager)
            {
                if (playerDataManager != null)
                    playerDataManager.DataChanged -= OnPlayerDataChanged;
                playerDataManager = liveManager;
            }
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

        public void SetSynchronizationSuspended(bool suspended)
        {
            _synchronizationSuspended = suspended;
        }

        private void OnStressChanged(StressChange change)
        {
            if (_synchronizationSuspended || playerDataManager == null)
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
            if (!_synchronizationSuspended && playerDataManager != null && !playerDataManager.IsRestorePending && data != null && stressSystem != null)
            {
                stressSystem.SetStress(data.stress.currentStress, this);
            }
        }
    }
}
