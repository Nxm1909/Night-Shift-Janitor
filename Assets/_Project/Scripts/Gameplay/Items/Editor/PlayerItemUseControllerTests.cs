using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Stress;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    public sealed class PlayerItemUseControllerTests
    {
        private readonly List<Object> _owned = new();
        private GameObject _player;
        private InventorySystem _inventory;
        private PlayerItemUseController _controller;
        private PlayerEffectManager _effects;
        private StressSystem _stress;

        [UnityTest]
        public IEnumerator PythonAndTeddyRespectRefusalThresholds()
        {
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            yield return new EnterPlayMode();
            yield return null;
            yield return null;
            UnityEditor.EditorApplication.isPaused = false;
            Application.runInBackground = true;

            _player = new GameObject("ItemUseTestPlayer");
            _player.SetActive(false);
            _player.AddComponent<CharacterController>();
            _player.AddComponent<PlayerMovement>();
            _inventory = _player.AddComponent<InventorySystem>();
            _effects = _player.AddComponent<PlayerEffectManager>();
            _stress = _player.AddComponent<StressSystem>();
            _controller = _player.AddComponent<PlayerItemUseController>();

            StressSettings stressSettings = ScriptableObject.CreateInstance<StressSettings>();
            _owned.Add(stressSettings);
            SetPrivateField(_stress, "settings", stressSettings);
            SetPrivateField(_controller, "stressSystem", _stress);

            GameObject handPivot = new("HandPivot");
            handPivot.transform.SetParent(_player.transform, false);
            GameObject heldPrefab = new("HeldPrefab");
            _owned.Add(handPivot);
            _owned.Add(heldPrefab);
            SetPrivateField(_inventory, "handPivot", handPivot.transform);

            _player.SetActive(true);
            yield return null;

            ItemDataSO python = CreateItem("Python", ItemUseKind.PythonSleepy, heldPrefab);
            SetPrivateField(python.UseSettings, "safeStressTarget", 24);
            SetPrivateField(python.UseSettings, "sleepyDurationSeconds", 0.05f);
            Assert.That(_inventory.TryAddItem(python), Is.True);
            Assert.That(_inventory.TrySelectSlot(0), Is.True);

            _controller.Interact(_player);
            Assert.That(_inventory.ActiveItemData, Is.SameAs(python), "Python must not consume at or below the safe target.");

            Assert.That(_stress.SetStress(50, _controller), Is.True);
            _controller.Interact(_player);
            Assert.That(_stress.CurrentStress, Is.EqualTo(24));
            Assert.That(_inventory.ActiveItemData, Is.Null);
            Assert.That(_effects.IsSleepy, Is.True);

            yield return WaitGameTime(.1f);
            Assert.That(_effects.IsSleepy, Is.False);

            StressEventDefinition relief = ScriptableObject.CreateInstance<StressEventDefinition>();
            _owned.Add(relief);
            SetPrivateField(relief, "stressDelta", -15);
            ItemDataSO teddy = CreateItem("Teddy", ItemUseKind.TeddyStressRelief, heldPrefab);
            SetPrivateField(teddy.UseSettings, "stressDefinition", relief);
            Assert.That(_inventory.TryAddItem(teddy), Is.True);
            Assert.That(_inventory.TrySelectSlot(0), Is.True);

            Assert.That(_stress.SetStress(0, _controller), Is.True);
            _controller.Interact(_player);
            Assert.That(_inventory.ActiveItemData, Is.SameAs(teddy), "Teddy must not consume at zero stress.");

            Assert.That(_stress.SetStress(20, _controller), Is.True);
            _controller.Interact(_player);
            Assert.That(_stress.CurrentStress, Is.EqualTo(5));
            Assert.That(_inventory.ActiveItemData, Is.Null);

            ItemDataSO flashlight = CreateItem("Flashlight", ItemUseKind.FlashlightToggle, heldPrefab);
            Assert.That(_inventory.TryAddItem(flashlight), Is.True);
            Assert.That(_inventory.TrySelectSlot(0), Is.True);
            Assert.That(_controller.CanInteract, Is.False, "Flashlight must use the primary action, not hold-E.");

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ColaMultiplierShortensInteractionDuration()
        {
            UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            yield return new EnterPlayMode();
            yield return null;
            yield return null;
            UnityEditor.EditorApplication.isPaused = false;
            Application.runInBackground = true;

            _player = new GameObject("InteractionSpeedTestPlayer");
            _player.AddComponent<CharacterController>();
            _player.AddComponent<PlayerMovement>();
            _effects = _player.AddComponent<PlayerEffectManager>();
            _controller = _player.AddComponent<PlayerItemUseController>();
            yield return null;

            Assert.That(_controller.GetEffectiveHoldDuration(2f), Is.EqualTo(2f).Within(0.001f));

            _effects.ApplyCola(1.25f, 0.15f);
            Assert.That(_controller.InteractionSpeedMultiplier, Is.EqualTo(1.25f).Within(0.001f));
            Assert.That(_controller.GetEffectiveHoldDuration(2f), Is.EqualTo(1.6f).Within(0.001f));

            yield return WaitGameTime(.2f);
            Assert.That(_controller.InteractionSpeedMultiplier, Is.EqualTo(1f).Within(0.001f));
            Assert.That(_controller.GetEffectiveHoldDuration(2f), Is.EqualTo(2f).Within(0.001f));

            yield return new ExitPlayMode();
        }

        [Test]
        public void PrefabConfigOverridesLegacyUseSettings()
        {
            ItemDataSO item = ScriptableObject.CreateInstance<ItemDataSO>();
            GameObject worldPrefab = new("UsableWorldPrefab");
            UsableItemConfig config = worldPrefab.AddComponent<UsableItemConfig>();
            _owned.Add(item);
            _owned.Add(worldPrefab);

            SetPrivateField(item.UseSettings, "kind", ItemUseKind.ColaSpeed);
            SetPrivateField(config.UseSettings, "kind", ItemUseKind.FlashlightToggle);
            SetPrivateField(item, "worldPrefab", worldPrefab);

            Assert.That(item.UseSettings, Is.SameAs(config.UseSettings));
            Assert.That(item.UseSettings.Kind, Is.EqualTo(ItemUseKind.FlashlightToggle));
        }

        private ItemDataSO CreateItem(string name, ItemUseKind kind, GameObject heldPrefab)
        {
            ItemDataSO item = ScriptableObject.CreateInstance<ItemDataSO>();
            item.name = name;
            _owned.Add(item);
            SetPrivateField(item, "heldPrefab", heldPrefab);
            SetPrivateField(item.UseSettings, "kind", kind);
            return item;
        }

        private static IEnumerator WaitGameTime(float seconds)
        {
            float until = Time.time + seconds;
            float deadline = Time.realtimeSinceStartup + 3f;
            while (Time.time < until && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(Time.time, Is.GreaterThanOrEqualTo(until), "The test requires running game time, not a paused menu scene.");
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing serialized field '{fieldName}'.");
            field.SetValue(target, value);
        }

        [TearDown]
        public void TearDown()
        {
            if (_player != null)
            {
                Object.DestroyImmediate(_player);
            }

            for (int index = _owned.Count - 1; index >= 0; index--)
            {
                if (_owned[index] != null)
                {
                    Object.DestroyImmediate(_owned[index]);
                }
            }

            _owned.Clear();
            _player = null;
            _inventory = null;
            _controller = null;
            _effects = null;
            _stress = null;
        }
    }
}
