using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Economy
{
    public class EconomySystem : MonoBehaviour
    {
        public static EconomySystem Instance { get; private set; }
        private int CurrentMoney => PlayerDataManager.Instance.Data.economy.money;
        public static event Action<int, string> OnMoneyAdded; //Amount money just added and the reason 
        public static event Action<int> OnMoneyChanged; //New total amount of money

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Update()
        {
            for (int i = 1; i<5; i++)
            {
                int tempAmount = UnityEngine.Random.Range(20, 50);
                Instance.AddMoney(tempAmount, "haha");
            }
            for (int i = 1; i<5; i++)
            {
                int tempAmount = UnityEngine.Random.Range(20, 50);
                Instance.TrySubtractMoney(tempAmount);
            }

        }

        public void AddMoney(int amount, string reason = "")
        {
            if (amount <= 0) return;

            PlayerDataManager.Instance.Data.economy.money += amount;

            OnMoneyAdded?.Invoke(amount, reason);
            OnMoneyChanged?.Invoke(CurrentMoney);
            Debug.Log($"+{amount} money ({reason}), now total amount is : {CurrentMoney}");
        }
        public bool TrySubtractMoney(int amount)
        {
            if (amount <= 0) return false;

            if (CurrentMoney >= amount)
            {
                PlayerDataManager.Instance.Data.economy.money -= amount;
                OnMoneyChanged?.Invoke(CurrentMoney);
                return true;
            }

            return false;
        }
    }
}

