using UnityEngine;
using UnityEngine.Serialization;
using NightShiftJanitor.Gameplay.Items;
namespace NightShiftJanitor.Core
{
    [CreateAssetMenu(fileName = "Item_", menuName = "ScriptableObjects/Item Data", order = 0)]
    public class ItemDataSO : ScriptableObject
    {
        [Header("--- Định danh & Hiển thị ---")]
        [Tooltip("ID của vật phẩm")]
        [SerializeField] private string itemId;

        [Tooltip("Tên của vật phẩm")]
        [SerializeField] private string itemName = "Name";

        [Tooltip("Loại vật phẩm để phân luồng behaviour")]
        [SerializeField] private ItemType itemType = ItemType.Trash;

        [Tooltip("Hình ảnh icon vật phẩm")]
        [SerializeField] private Sprite icon;

        [Header("Thuộc tính Kho đồ & Vật lý")]
        [Tooltip("Số lượng tối đa có thể stack vật phẩm")]
        [SerializeField] private int maxStack = 1;

        [Tooltip("Vật phẩm có thể bị drop hay không")]
        [SerializeField] private bool isDropable = false;

        [Header("--- Prefabs ---")]
        [Tooltip("Prefab khi vật phẩm nằm dưới sàn")]
        [SerializeField] private GameObject worldPrefab;

        [Tooltip("Prefab khi hiển thị trên tay nhân vật")]
        [SerializeField] private GameObject heldPrefab;
        [SerializeField] private AudioClip pickupSfx;
        [Tooltip("Played when the dropped item hits the floor. Empty = the shared drop sound.")]
        [SerializeField] private AudioClip dropSfx;

        [Header("--- Sử dụng ---")]
        [FormerlySerializedAs("useSettings")]
        [SerializeField, HideInInspector] private ItemUseSettings legacyUseSettings = new();

        //Public Getters
        public string ItemId => itemId;
        public string ItemName => NightShiftJanitor.Localization.GameLocalization.Text(itemName);
        public ItemType ItemType => itemType;
        public int MaxStack => maxStack;
        public Sprite Icon => icon;
        public GameObject HeldPrefab => heldPrefab;
        public GameObject WorldPrefab => worldPrefab;
        public AudioClip PickupSfx => pickupSfx;
        public AudioClip DropSfx => dropSfx;
        public bool IsDropable => isDropable;
        public ItemUseSettings UseSettings
        {
            get
            {
                if (worldPrefab != null && worldPrefab.TryGetComponent(out UsableItemConfig config) &&
                    config.UseSettings != null)
                {
                    return config.UseSettings;
                }

                return legacyUseSettings;
            }
        }

        public bool CanUse => UseSettings != null && UseSettings.Kind != ItemUseKind.None;


        //Nếu như itemId bị để trống thì gắn theo tên file
        private void OnValidate()
        {
            if (string.IsNullOrEmpty(itemId))
            {
                itemId = name.ToLower().Replace(" ", "_");
            }

            legacyUseSettings ??= new ItemUseSettings();
            legacyUseSettings.ClampValues();
        }

    }
}


