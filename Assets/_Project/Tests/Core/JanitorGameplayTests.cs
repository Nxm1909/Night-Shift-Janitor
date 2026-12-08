using System.Collections;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class JanitorGameplayTests
{
    [UnityTearDown]
    public IEnumerator Exit() { if (Application.isPlaying) yield return new ExitPlayMode(); SessionState.SetBool("NSJ.CampusArrivalTests",false); }

    [UnityTest]
    public IEnumerator ShopGreetsOnApproachAndThanksOnceWhenLeavingAfterPurchase()
    {
        SessionState.SetBool("NSJ.CampusArrivalTests",true);
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        yield return new EnterPlayMode();
        yield return null;
        var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
        PlayerDataManager.Instance.Data.run.campusArrivalSeen=true;
        typeof(DayBootstrapper).GetMethod("EnterGameplay",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(bootstrapper, new object[] { false });

        var shop = Object.FindAnyObjectByType<ShopStation>();
        var player = PlayerInputs.Instance;
        var inventory = player.GetComponent<InventorySystem>();
        var controller = player.GetComponent<CharacterController>();
        var dialogue = Object.FindAnyObjectByType<PlayerDialogueUI>();
        var text = dialogue.GetComponentInChildren<TMPro.TextMeshProUGUI>();
        var counter=(Transform)typeof(ShopStation).GetField("_tableTransform",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(shop);
        Vector3 near = counter.position + shop.transform.forward * 2f;
        Vector3 far = counter.position + shop.transform.forward * 6f;

        void SetPlayerPosition(Vector3 position)
        {
            controller.enabled = false;
            player.transform.position = position;
            controller.enabled = true;
            Physics.SyncTransforms();
        }

        SetPlayerPosition(far);
        dialogue.Clear();
        yield return null;
        Assert.That(dialogue.IsPlaying, Is.False);
        SetPlayerPosition(near);
        yield return null;
        Assert.That(text.text, Is.EqualTo(GameLocalization.Pair("Chào chú, cần gì cứ xem nhé.", "Hi there. Have a look around.")));
        Assert.That(PlayerDialogueUI.IsInteractionActive,Is.True);
        Assert.That(Object.FindFirstObjectByType<HotbarUI>().GetComponent<CanvasGroup>().alpha,Is.Zero);
        var interaction=player.GetComponent<PlayerInteraction>();
        interaction.GetType().GetMethod("ShowPrompt",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(interaction,new object[]{"Old pickup prompt"});
        interaction.ProcessInteraction(false,false);
        var prompt=(TMPro.TMP_Text)interaction.GetType().GetField("promptText",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(interaction);
        Assert.That(prompt.gameObject.activeSelf,Is.False);
        var frame=text.transform.parent.GetComponent<RectTransform>();Assert.That(frame.anchoredPosition.y,Is.EqualTo(64));
        dialogue.Clear();
        yield return null;
        Assert.That(dialogue.IsPlaying, Is.False);
        SetPlayerPosition(far);
        yield return null;
        SetPlayerPosition(near);
        yield return null;
        Assert.That(text.text, Is.EqualTo(GameLocalization.Pair("Chào chú, cần gì cứ xem nhé.", "Hi there. Have a look around.")));

        var item = shop.ItemForSale[0];
        EconomySystem.Instance.AddMoney(item.Price * 4);
        dialogue.Clear();
        var owners=(System.Collections.IDictionary)typeof(ShopUIController).GetField("Owners",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
        for(int i=0;i<3;i++)
        {
            shop.Interact(player.gameObject);
            var opened=Object.FindObjectsByType<ShopUIController>(FindObjectsSortMode.None).First(u=>u.IsOpen);
            opened.CloseForCancel();dialogue.Clear();
            Assert.That(owners.Count,Is.Zero,"Closing releases the shared panel owner.");
        }
        shop.Interact(player.gameObject);
        Assert.That(text.text,Is.EqualTo(GameLocalization.Pair("Chú muốn mua gì? Cứ xem qua nhé.","What can I get you? Have a look around.")));
        var ui=Object.FindObjectsByType<ShopUIController>(FindObjectsSortMode.None).First(u=>u.IsOpen);
        int balanceBefore=EconomySystem.Instance.CurrentMoney;
        var buy=(UnityEngine.UI.Button)typeof(ShopUIController).GetField("btn_buyButton",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(ui);
        buy.onClick.Invoke();
        Assert.That(EconomySystem.Instance.CurrentMoney,Is.EqualTo(balanceBefore-item.Price),"One click purchases only once after repeated reopen.");
        var pickup = Object.FindObjectsByType<WorldItemPickup>(FindObjectsSortMode.None)
            .Single(candidate => candidate.RuntimeSaveId?.StartsWith("shop-purchase-", System.StringComparison.Ordinal) == true);
        Assert.That(dialogue.IsPlaying, Is.True);
        StringAssert.Contains("$"+item.Price,text.text);
        ui.CloseForCancel();
        Assert.That(text.text, Is.EqualTo(GameLocalization.Pair("Cảm ơn chú, hẹn gặp lại.",
            "Thanks. See you again.")), "Leaving the shop after a purchase thanks the player once.");
        dialogue.Clear();
        buy.onClick.Invoke();
        Assert.That(EconomySystem.Instance.CurrentMoney,Is.EqualTo(balanceBefore-item.Price),"Closed panels retain no buy listener.");
        var bought = pickup.ItemData;
        pickup.Interact(player.gameObject);
        float pickedBy = Time.realtimeSinceStartup + 4f;   // a pick-up from the floor waits for its animation
        while (!inventory.ContainsItem(bought) && Time.realtimeSinceStartup < pickedBy) yield return null;
        Assert.That(inventory.ContainsItem(bought), Is.True);
        Assert.That(inventory.ActiveItemData, Is.SameAs(bought), "A picked-up item ends in the hand.");
        Assert.That(dialogue.IsPlaying, Is.False, "Picking up a purchase is not thanked again.");
        Assert.That(dialogue.GetComponent<AudioSource>().isPlaying, Is.False);
    }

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
            Assert.That(inventory.ActiveItemData, Is.SameAs(item), "A picked-up item goes straight into the hand.");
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
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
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
