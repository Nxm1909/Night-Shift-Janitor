using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Economy
{
    public class EconomySystem : MonoBehaviour
    {
        public static EconomySystem Instance { get; private set; }
        public int CurrentMoney => PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data.economy.money : 0;

        public static event Action<int, string> OnMoneyAdded;       // Số tiền vừa cộng + lý do
        public static event Action<int, string> OnMoneySubtracted;    // Số tiền vừa trừ + lý do
        public static event Action<int> OnMoneyChanged;             // Tổng số tiền mới sau khi thay đổi

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            OnMoneyAdded = null;
            OnMoneySubtracted = null;
            OnMoneyChanged = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public void AddMoney(int amount, string reason = "")
        {
            if (amount <= 0 || PlayerDataManager.Instance == null) return;

            PlayerDataManager.Instance.Data.economy.money += amount;

            OnMoneyAdded?.Invoke(amount, reason);
            OnMoneyChanged?.Invoke(CurrentMoney);
            Debug.Log($"[Economy] +${amount} ({reason}), now total amount is: ${CurrentMoney}");
        }

        public bool TrySubtractMoney(int amount, string reason = "")
        {
            if (amount <= 0 || PlayerDataManager.Instance == null) return false;

            if (CurrentMoney >= amount)
            {
                PlayerDataManager.Instance.Data.economy.money -= amount;

                OnMoneySubtracted?.Invoke(amount, reason);
                OnMoneyChanged?.Invoke(CurrentMoney);
                Debug.Log($"[Economy] -${amount} ({reason}), now total amount is: ${CurrentMoney}");
                return true;
            }

            Debug.LogWarning($"[Economy] Không đủ tiền để trừ ${amount}! Hiện có: ${CurrentMoney}");
            return false;
        }

#if UNITY_EDITOR
        [ContextMenu("Test add 50$")]
        private void DebugAdd50() => AddMoney(50, "Editor");

        [ContextMenu("Test add 500$")]
        private void DebugAdd500() => AddMoney(500, "Editor");

        [ContextMenu("Test subtract 50$")]
        private void DebugSubtract50() => TrySubtractMoney(50, "Editor");
#endif
    }
}
