using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Inventory.Editor
{
    public sealed class InventorySystemTests
    {
        [Test]
        public void TryConsumeActiveItemConsumesOnlyTheSelectedItem()
        {
            GameObject root = new("InventoryTestRoot");
            ItemDataSO activeItem = CreateItem("Active");
            ItemDataSO otherItem = CreateItem("Other");

            try
            {
                InventorySystem inventory = root.AddComponent<InventorySystem>();
                Assert.That(inventory.TryAddItem(activeItem), Is.True);
                Assert.That(inventory.TrySelectSlot(0), Is.True);

                Assert.That(inventory.TryConsumeActiveItem(otherItem), Is.False);
                Assert.That(inventory.ActiveItemData, Is.SameAs(activeItem));
                Assert.That(inventory.TryConsumeActiveItem(activeItem), Is.True);
                Assert.That(inventory.ActiveItemData, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(activeItem);
                Object.DestroyImmediate(otherItem);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ConsumingLastActiveItemUnequipsHeldVisual()
        {
            GameObject root = new("InventoryTestRoot");
            GameObject pivotObject = new("HandPivot");
            GameObject heldPrefab = new("HeldVisualPrefab");
            ItemDataSO item = CreateItem("HeldItem");

            try
            {
                pivotObject.transform.SetParent(root.transform);
                SetPrivateField(item, "heldPrefab", heldPrefab);

                InventorySystem inventory = root.AddComponent<InventorySystem>();
                SetPrivateField(inventory, "handPivot", pivotObject.transform);
                Assert.That(inventory.TryAddItem(item), Is.True);
                Assert.That(inventory.TrySelectSlot(0), Is.True);
                Assert.That(inventory.ActiveHeldVisual, Is.Not.Null);

                Assert.That(inventory.TryConsumeActiveItem(item), Is.True);
                Assert.That(inventory.ActiveItemData, Is.Null);
                Assert.That(inventory.ActiveHeldVisual, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(heldPrefab);
                Object.DestroyImmediate(root);
            }
        }

        private static ItemDataSO CreateItem(string name)
        {
            ItemDataSO item = ScriptableObject.CreateInstance<ItemDataSO>();
            item.name = name;
            return item;
        }

        private static void SetPrivateField(Object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing serialized field '{fieldName}'.");
            field.SetValue(target, value);
        }
    }
}
