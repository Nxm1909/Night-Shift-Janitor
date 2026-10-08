using UnityEngine;
using NightShiftJanitor.Gameplay.Economy;
using TMPro;

namespace NightShiftJanitor.UI
{
    public class WalletUI: MonoBehaviour
    {
        [SerializeField] private TMP_Text moneyText;
        private PlayerDataManager _playerDataManager;
        private void OnEnable()
        {
            EconomySystem.OnMoneyChanged += UpdateMoneyText; 
            BindPlayerDataManager();
        }
        private void OnDisable()
        {
            EconomySystem.OnMoneyChanged -= UpdateMoneyText; 
            if (_playerDataManager != null) _playerDataManager.DataChanged -= RefreshFromSave;
        }
        private void Start()
        {
            BindPlayerDataManager();
            if (EconomySystem.Instance != null)
            {
                UpdateMoneyText(EconomySystem.Instance.CurrentMoney);
            }
        }
        private void UpdateMoneyText(int currentTotalMoney)
        {
            moneyText.text = currentTotalMoney.ToString() + "$";
        }

        private void BindPlayerDataManager()
        {
            PlayerDataManager liveManager = PlayerDataManager.Instance;
            if (liveManager == null || liveManager == _playerDataManager) return;
            if (_playerDataManager != null) _playerDataManager.DataChanged -= RefreshFromSave;
            _playerDataManager = liveManager;
            _playerDataManager.DataChanged += RefreshFromSave;
        }

        private void RefreshFromSave(PlayerSaveData _)
        {
            if (EconomySystem.Instance != null) UpdateMoneyText(EconomySystem.Instance.CurrentMoney);
        }
    }
}
