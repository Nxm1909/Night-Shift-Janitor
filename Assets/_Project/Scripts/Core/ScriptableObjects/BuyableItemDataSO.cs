using NightShiftJanitor.Gameplay.Items;
using UnityEngine;

namespace NightShiftJanitor.Core
{
    [CreateAssetMenu(fileName = "BuyableItem_", menuName ="ScriptableObjects/Items/Buyable Item")]
    public class BuyableItemDataSO : ItemDataSO
    {
        [Header("--- Thông tin cửa hàng ---")]
        [SerializeField] private int price;
        [TextArea]
        [SerializeField] private string description;

        public int Price => price;
        public string Description => NightShiftJanitor.Localization.GameLocalization.Text(description);
    }
}

