using UnityEngine;
using NightShiftJanitor.Gameplay.Economy;
using TMPro;

namespace NightShiftJanitor.UI
{
    public class WalletUI: MonoBehaviour
    {
        [SerializeField] private TMP_Text moneyText;
        private void OnEnable()
        {
            EconomySystem.OnMoneyChanged += UpdateMoneyText; 
        }
        private void OnDisable()
        {
            EconomySystem.OnMoneyChanged -= UpdateMoneyText; 
        }
        private void Start()
        {
            if (EconomySystem.Instance != null)
            {
                UpdateMoneyText(EconomySystem.Instance.CurrentMoney);
            }
        }
        private void UpdateMoneyText(int currentTotalMoney)
        {
            moneyText.text = currentTotalMoney.ToString() + "$";
        }
    }
}
