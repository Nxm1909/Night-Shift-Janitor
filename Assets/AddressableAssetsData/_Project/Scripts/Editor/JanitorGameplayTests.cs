using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class JanitorGameplayTests
{
    [UnityTearDown]
    public IEnumerator Exit() { if (Application.isPlaying) yield return new ExitPlayMode(); }
    [Test]
    public void Stamina_15SecondsDrain_30SecondsRefill_IdleDoesNotDrain()
    {
        var go = new GameObject("StaminaTest");
        try
        {
            var movement = go.AddComponent<PlayerMovement>();
            movement.TickStamina(true, false, 15);
            Assert.That(movement.StaminaNormalized, Is.EqualTo(1));
            movement.TickStamina(true, true, 15);
            Assert.That(movement.StaminaNormalized, Is.EqualTo(0).Within(.0001f));
            movement.TickStamina(true, true, 1);
            Assert.That(movement.IsSprinting, Is.False);
            movement.TickStamina(false, false, 30);
            Assert.That(movement.StaminaNormalized, Is.EqualTo(1));
            movement.TickStamina(true, true, 7.5f);
            Assert.That(movement.StaminaNormalized, Is.EqualTo(.5f).Within(.0001f));
        }
        finally { Object.DestroyImmediate(go); }
    }
    [UnityTest]
    public IEnumerator Trash_PickupDoesNotReport_BinConsumesAndReportsOnce()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode(); yield return null; yield return null;
        EditorApplication.isPaused = false;
        var player = new GameObject("TestPlayer");
        var inventory = player.AddComponent<InventorySystem>();
        var item = ScriptableObject.CreateInstance<ItemDataSO>();
        var can = new GameObject("TestTrash");
        var pickup = can.AddComponent<WorldItemPickup>();
        var so = new SerializedObject(pickup);
        so.FindProperty("itemData").objectReferenceValue = item;
        so.FindProperty("objectiveId").enumValueIndex = (int)ObjectiveId.CollectCan;
        so.ApplyModifiedPropertiesWithoutUndo();
        int progress = 0;
        System.Action<ObjectiveProgressEvent> handler = e => { if (e.ObjectiveId == ObjectiveId.CollectCan) progress++; };
        MissionEvents.ProgressReported += handler;
        try
        {
            pickup.Interact(player);
            Assert.That(progress, Is.Zero);
            inventory.TrySelectSlot(0);
            Assert.That(inventory.ActiveItemData, Is.SameAs(item));
            var bin = new GameObject("Bin").AddComponent<TrashBinInteractable>();
            bin.Interact(player);
            Assert.That(progress, Is.EqualTo(1));
            Assert.That(inventory.ActiveItemData, Is.Null);
            bin.Interact(player);
            Assert.That(progress, Is.EqualTo(1));
        }
        finally { MissionEvents.ProgressReported -= handler; Object.Destroy(item); }
    }
    [UnityTest]
    public IEnumerator Cart_StateEventSlowsLookAndBlocksSprintUntilReleased()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var player = new GameObject("CartStatePlayer");
        var cart = new GameObject("CartStateCart").AddComponent<PushableCart>();
        var states = new System.Collections.Generic.List<bool>();
        System.Action<bool> handler = states.Add;
        PushableCart.PushingStateChanged += handler;
        try
        {
            var look = player.AddComponent<PlayerLook>();
            var movement = player.AddComponent<PlayerMovement>();
            movement.TickStamina(true, true, 1f);
            Assert.That(movement.IsSprinting, Is.True);
            look.ProcessLook(Vector2.right);
            float normalYaw = player.transform.eulerAngles.y;
            player.transform.rotation = Quaternion.identity;

            cart.Interact(player);
            Assert.That(movement.IsSprinting, Is.False);
            float stamina = movement.StaminaNormalized;
            movement.TickStamina(true, true, 1f);
            Assert.That(movement.IsSprinting, Is.False);
            Assert.That(movement.StaminaNormalized, Is.GreaterThan(stamina));
            look.ProcessLook(Vector2.right);
            Assert.That(player.transform.eulerAngles.y, Is.EqualTo(normalYaw * .1f).Within(.001f));

            // Re-enabled listeners must also pick up the current state.
            player.SetActive(false);
            player.SetActive(true);
            movement.TickStamina(true, true, 1f);
            Assert.That(movement.IsSprinting, Is.False);

            cart.enabled = false;
            cart.Release();
            CollectionAssert.AreEqual(new[] { true, false }, states);
            movement.TickStamina(true, true, 1f);
            Assert.That(movement.IsSprinting, Is.True);
            player.transform.rotation = Quaternion.identity;
            look.ProcessLook(Vector2.right);
            Assert.That(player.transform.eulerAngles.y, Is.EqualTo(normalYaw).Within(.001f));
        }
        finally
        {
            PushableCart.PushingStateChanged -= handler;
            Object.DestroyImmediate(cart.gameObject);
            Object.DestroyImmediate(player);
        }
    }
    [UnityTest]
    public IEnumerator Cart_EReleasesWithoutLookingAtCart()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode(); yield return null; yield return null;
        var player = new GameObject("TestPlayer").AddComponent<PlayerInteraction>();
        var cart = new GameObject("Cart").AddComponent<PushableCart>();
        cart.Interact(player.gameObject);
        Assert.That(cart.IsPushing, Is.True);
        player.ProcessInteraction(false, false);
        player.ProcessInteraction(true, false);
        Assert.That(cart.IsPushing, Is.False);
        Assert.That(PushableCart.Active, Is.Null);
    }
    [Test]
    public void Scene_HasCartPrefab_TwoSockets_Bin_GuidanceAndStamina()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        var cart = Object.FindFirstObjectByType<PushableCart>();
        Assert.That(cart, Is.Not.Null);
        Assert.That(PrefabUtility.IsPartOfPrefabInstance(cart), Is.True);
        Assert.That(cart.GetComponentsInChildren<CartToolSlot>(true).Length, Is.EqualTo(2));
        Assert.That(cart.GetComponentInChildren<TrashBinInteractable>(), Is.Not.Null);
        Assert.That(Object.FindFirstObjectByType<DayGuidance>(), Is.Not.Null);
        Assert.That(Object.FindFirstObjectByType<NightShiftJanitor.UI.StaminaBarUI>(), Is.Not.Null);
        Assert.That(Shader.Find("NightShiftJanitor/GuidanceOutline").isSupported, Is.True);
    }
}
