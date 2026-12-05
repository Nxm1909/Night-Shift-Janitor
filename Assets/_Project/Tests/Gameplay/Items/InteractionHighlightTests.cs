using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    public sealed class InteractionHighlightTests
    {
        const string Useables = "Assets/_Project/Prefabs/WorldItems/Useables/";

        static WorldItemPickup Pickup(string prefab)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(Useables + prefab);
            Assert.That(asset, Is.Not.Null, prefab);
            var pickup = asset.GetComponentInChildren<WorldItemPickup>(true);
            Assert.That(pickup, Is.Not.Null, prefab);
            return pickup;
        }

        [TestCase("Flash Light_World.prefab")]
        [TestCase("Teddy_World.prefab")]
        [TestCase("Python A-Z.prefab")]
        [TestCase("ColaCan_World.prefab")]
        [TestCase("ColaCanSpecial_World.prefab")]
        public void CarriedItemsGlowInABlackout(string prefab) =>
            Assert.That(Pickup(prefab).GlowsInDarkness, Is.True);

        [TestCase("Broom_World.prefab")]
        [TestCase("Mop_World.prefab")]
        public void CleaningToolsNeverGlow(string prefab) =>
            Assert.That(Pickup(prefab).GlowsInDarkness, Is.False);

        [Test]
        public void HoverOutlineLeavesOutNestedInteractables()
        {
            var item = ScriptableObject.CreateInstance<ItemDataSO>();
            var cart = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var tool = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var outline = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                tool.transform.SetParent(cart.transform, false);
                outline.transform.SetParent(cart.transform, false);
                outline.name = "World Pickup Outline";
                var cartPickup = cart.AddComponent<WorldItemPickup>();
                var toolPickup = tool.AddComponent<WorldItemPickup>();
                typeof(WorldItemPickup).GetField("itemData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(toolPickup, item);

                var renderers = new List<Renderer>();
                InteractionHighlight.Collect(cartPickup, renderers, append: false);
                Assert.That(renderers, Is.EquivalentTo(new[] { cart.GetComponent<Renderer>() }),
                    "the cart's outline holds only its own mesh: not the tool stored in it, not outline helpers");

                InteractionHighlight.Collect(toolPickup, renderers, append: false);
                Assert.That(renderers, Is.EquivalentTo(new[] { tool.GetComponent<Renderer>() }));
            }
            finally
            {
                Object.DestroyImmediate(cart);
                Object.DestroyImmediate(item);
            }
        }
    }
}
