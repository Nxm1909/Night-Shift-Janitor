using NightShiftJanitor.Gameplay.Items;

namespace NightShiftJanitor.Gameplay.Inventory
{
    [System.Serializable]
    //Plain class dùng để lưu giữ giá trị của slot hiện tại
    public class InventorySlot
    {
        public ItemDataSO itemData;
        public int quantity;

        public bool IsEmpty => itemData == null || quantity <= 0;

        public void Add(int amount) => quantity += amount;
        public void Remove(int amount) => quantity -= amount;
        public void Clear() { itemData = null; quantity = 0;  }
    }
}

