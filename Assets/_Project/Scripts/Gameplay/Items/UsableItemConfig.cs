using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    [AddComponentMenu("Night Shift Janitor/Items/Usable Item Config")]
    [DisallowMultipleComponent]
    public sealed class UsableItemConfig : MonoBehaviour
    {
        [SerializeField] private ItemUseSettings useSettings = new();

        public ItemUseSettings UseSettings => useSettings;

        private void OnValidate()
        {
            useSettings ??= new ItemUseSettings();
            useSettings.ClampValues();
        }
    }
}
