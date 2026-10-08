using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using UnityEditor;
using UnityEngine;

public static class JanitorGameplaySetup
{
    private const string Root = "Assets/AddressableAssetsData/_Project";
    private static void Reference(Object component, string field, Object value)
    {
        var serialized = new SerializedObject(component);
        serialized.FindProperty(field).objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
    }
    private static GuidanceTarget Guide(GameObject target, GuidanceRole role, Material material, ObjectiveId objective = ObjectiveId.None)
    {
        var guide = target.GetComponent<GuidanceTarget>() ?? Undo.AddComponent<GuidanceTarget>(target);
        var so = new SerializedObject(guide);
        so.FindProperty("role").enumValueIndex = (int)role;
        so.FindProperty("objective").enumValueIndex = (int)objective;
        so.FindProperty("outlineMaterial").objectReferenceValue = material;
        so.ApplyModifiedProperties();
        return guide;
    }
    public static string Setup()
    {
        if (EditorApplication.isPlaying) throw new System.InvalidOperationException("Stop Play mode first.");
        if (GameObject.Find("JanitorCart") != null) throw new System.InvalidOperationException("Already configured; inspect instead of repeating.");
        var cartModel = GameObject.Find("Commercial Cart");
        var bin = GameObject.Find("TrashCan_LowPoly");
        var broom = GameObject.Find("broom World (1)");
        var mop = GameObject.Find("Mop_World (1)");
        var mission = Object.FindFirstObjectByType<MissionSystem>();
        var hotbar = Object.FindFirstObjectByType<HotbarUI>();
        if (cartModel == null || bin == null || broom == null || mop == null || mission == null || hotbar == null)
            throw new System.InvalidOperationException("Missing scene targets.");
        var material = new Material(Shader.Find("NightShiftJanitor/GuidanceOutline"));
        AssetDatabase.CreateAsset(material, Root + "/Materials/ShaderMat/GuidanceOutline.mat");
        var cartRoot = new GameObject("JanitorCart");
        Undo.RegisterCreatedObjectUndo(cartRoot, "Create janitor cart");
        cartRoot.transform.position = cartModel.transform.position;
        Undo.SetTransformParent(cartModel.transform, cartRoot.transform, "Group cart");
        var oldBody = cartModel.GetComponent<Rigidbody>();
        if (oldBody != null) Undo.DestroyObjectImmediate(oldBody);
        var cart = Undo.AddComponent<PushableCart>(cartRoot);
        Undo.AddComponent<ElevatorPassenger>(cartRoot);
        Guide(cartRoot, GuidanceRole.Cart, material);
        Undo.SetTransformParent(bin.transform, cartRoot.transform, "Attach bin");
        var binPickup = bin.GetComponent<WorldItemPickup>();
        if (binPickup != null) Undo.DestroyObjectImmediate(binPickup);
        if (bin.GetComponent<Rigidbody>() != null) Undo.DestroyObjectImmediate(bin.GetComponent<Rigidbody>());
        if (bin.GetComponent<Collider>() == null) Undo.AddComponent<BoxCollider>(bin);
        bin.layer = LayerMask.NameToLayer("Interactable");
        Undo.AddComponent<TrashBinInteractable>(bin);
        foreach (var tool in new[] { broom, mop })
        {
            var pickup = tool.GetComponentInChildren<WorldItemPickup>(true);
            if (pickup == null || pickup.ItemData == null) throw new System.InvalidOperationException("Tool has no item data.");
            var socket = new GameObject(tool.name + "Socket");
            socket.layer = bin.layer;
            socket.transform.SetParent(cartRoot.transform, false);
            socket.transform.SetPositionAndRotation(tool.transform.position, tool.transform.rotation);
            var slot = socket.AddComponent<CartToolSlot>();
            Reference(slot, "item", pickup.ItemData);
            Reference(slot, "socket", socket.transform);
            Reference(slot, "storedTool", tool);
            var collider = socket.AddComponent<BoxCollider>();
            collider.size = new Vector3(.3f, 1.5f, .3f);
            collider.isTrigger = true;
            Undo.SetTransformParent(tool.transform, socket.transform, "Attach tool");
            var slotData = new SerializedObject(slot);
            slotData.FindProperty("storedLocalScale").vector3Value = tool.transform.localScale;
            slotData.ApplyModifiedProperties();
            Reference(pickup, "pickupRoot", tool);
            foreach (var body in tool.GetComponentsInChildren<Rigidbody>(true)) Undo.DestroyObjectImmediate(body);
        }
        var cartPrefabPath = Root + "/Prefabs/WorldItems/JanitorCart.prefab";
        PrefabUtility.SaveAsPrefabAssetAndConnect(cartRoot, cartPrefabPath, InteractionMode.AutomatedAction);
        var note = Object.FindFirstObjectByType<ShiftNotebook>();
        if (note != null) Guide(note.gameObject, GuidanceRole.Note, material);
        var buttons = Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var button = buttons.OrderBy(x => Vector3.Distance(x.transform.position, cartRoot.transform.position)).First();
        var elevator = (ElevatorTeleporter)new SerializedObject(button).FindProperty("elevator").objectReferenceValue;
        Guide(button.gameObject, GuidanceRole.ElevatorButton, material);
        // Trigger has no mesh: outline the cabin model, not an invisible trigger.
        Guide(elevator.transform.parent.parent.gameObject, GuidanceRole.Elevator, material);
        var door = Object.FindFirstObjectByType<InteractableDoor>();
        if (door != null) Guide(door.gameObject, GuidanceRole.Door, material);
        foreach (var task in Object.FindObjectsByType<TaskInteractable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Guide(task.gameObject, GuidanceRole.Objective, material, task.Objective);
        foreach (var pickup in Object.FindObjectsByType<WorldItemPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (pickup.ItemData != null && pickup.ItemData.ItemType == NightShiftJanitor.Gameplay.Items.ItemType.Trash)
                Guide(pickup.gameObject, GuidanceRole.Objective, material, ObjectiveId.CollectCan);
        foreach (var lightSwitch in Object.FindObjectsByType<LightSwitchInteract>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Guide(lightSwitch.gameObject, GuidanceRole.Objective, material,
                (ObjectiveId)new SerializedObject(lightSwitch).FindProperty("objectiveId").enumValueIndex);
        var director = new GameObject("DayGuidance").AddComponent<DayGuidance>();
        Reference(director, "mission", mission);
        Reference(director, "cart", cart);
        Reference(director, "elevator", elevator);
        Reference(director, "door", door);
        var rect = (RectTransform)hotbar.transform;
        Undo.RecordObject(rect, "Raise inventory");
        rect.anchoredPosition += new Vector2(0, 24);
        var bar = new GameObject("StaminaBar", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        bar.transform.SetParent(hotbar.transform.parent, false);
        var barRect = (RectTransform)bar.transform;
        barRect.anchorMin = barRect.anchorMax = new Vector2(.5f, 0);
        barRect.pivot = new Vector2(.5f, 0);
        barRect.anchoredPosition = new Vector2(0, 8);
        barRect.sizeDelta = new Vector2(460, 5);
        var background = bar.GetComponent<UnityEngine.UI.Image>();
        background.color = new Color(1, 1, 1, .08f); background.raycastTarget = false;
        var fillObject = new GameObject("Fill", typeof(RectTransform), typeof(UnityEngine.UI.Image));
        fillObject.transform.SetParent(bar.transform, false);
        var fillRect = (RectTransform)fillObject.transform;
        fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
        var fill = fillObject.GetComponent<UnityEngine.UI.Image>();
        fill.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        fill.color = new Color(1, 1, 1, .5f); fill.raycastTarget = false;
        fill.type = UnityEngine.UI.Image.Type.Filled;
        fill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal; fill.fillOrigin = 0;
        var ui = bar.AddComponent<StaminaBarUI>();
        Reference(ui, "fill", fill);
        PrefabUtility.SaveAsPrefabAssetAndConnect(bar, Root + "/Prefabs/StaminaBar.prefab", InteractionMode.AutomatedAction);
        Reference(ui, "movement", Object.FindFirstObjectByType<PlayerMovement>());
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(cartRoot.scene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(cartRoot.scene);
        AssetDatabase.SaveAssets();
        return "Cart, bin, tool sockets, guidance and stamina HUD configured";
    }
}
