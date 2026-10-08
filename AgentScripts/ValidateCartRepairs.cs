using System;
using System.Reflection;
using System.Linq;
using UnityEngine;
using UnityEditor;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Core;

public static class ValidateCartRepairs
{
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    static void Assign(UnityEngine.Object obj, string name, UnityEngine.Object value)
    {
        var data = new SerializedObject(obj);
        data.FindProperty(name).objectReferenceValue = value;
        data.ApplyModifiedPropertiesWithoutUndo();
    }
    public static string TestCabin()
    {
        var elevator = UnityEngine.Object.FindObjectsByType<NightShiftJanitor.Gameplay.TimeShift.ElevatorTeleporter>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Single(e=>e.transform.parent.parent.name=="elevator_X0_1");
        var cabin = elevator.GetComponent<Collider>().bounds;
        var root = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AddressableAssetsData/_Project/Prefabs/WorldItems/JanitorCart.prefab"));
        try
        {
            root.transform.position = new Vector3(10000,10000,10000);
            Physics.SyncTransforms();
            var cart = root.GetComponent<PushableCart>();
            typeof(PushableCart).GetMethod("Awake",Flags).Invoke(cart,null);
            var offset = cart.Center-root.transform.position;
            var pose = typeof(PushableCart).GetMethod("PoseIsClear",Flags);
            int clear = 0;
            float firstY = 0;
            for (float y=cabin.min.y-.5f; y<cabin.min.y+.75f; y+=.05f)
            {
                var p = new Vector3(cabin.center.x,y,cabin.center.z)-offset;
                if ((bool)pose.Invoke(cart,new object[]{p,root.transform.rotation,Vector3.zero,root.transform.rotation}))
                { if(clear==0)firstY=y; clear++; }
            }
            Require(clear>0,"Real cart has no collision-free pose in target elevator cabin.");
            return "PASS: real cart geometry fits target elevator cabin; clear heights="+clear+"; lowest root Y="+firstY;
        }
        finally { UnityEngine.Object.DestroyImmediate(root); Physics.SyncTransforms(); }
    }
    public static string TestTools()
    {
        Require(!Application.isPlaying, "Run this isolated probe outside Play Mode.");
        var cartRoot = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/AddressableAssetsData/_Project/Prefabs/WorldItems/JanitorCart.prefab"));
        cartRoot.transform.position = new Vector3(10000,10000,10000);
        var player = new GameObject("IsolatedInventoryProbe");
        var inventory = player.AddComponent<InventorySystem>();
        var singleton = typeof(InventorySystem).GetField("<Instance>k__BackingField",BindingFlags.Static|BindingFlags.NonPublic);
        var previous = singleton.GetValue(null);
        try
        {
            typeof(InventorySystem).GetMethod("Awake",Flags).Invoke(inventory,null);
            var cart = cartRoot.GetComponent<PushableCart>();
            typeof(PushableCart).GetMethod("Awake",Flags).Invoke(cart,null);
            foreach (var slot in cartRoot.GetComponentsInChildren<CartToolSlot>(true))
            {
                var source = (ItemDataSO)new SerializedObject(slot).FindProperty("item").objectReferenceValue;
                var item = UnityEngine.Object.Instantiate(source);
                var template = UnityEngine.Object.Instantiate(source.WorldPrefab);
                template.transform.position = new Vector3(11000,11000,11000);
                try
                {
                    // Remove bodies only from this isolated template so EditMode Destroy is never invoked.
                    foreach (var body in template.GetComponentsInChildren<Rigidbody>(true)) UnityEngine.Object.DestroyImmediate(body);
                    Assign(item,"worldPrefab",template);
                    Assign(slot,"item",item);
                    Assign(template.GetComponentInChildren<WorldItemPickup>(true),"itemData",item);
                    var stored = (GameObject)new SerializedObject(slot).FindProperty("storedTool").objectReferenceValue;
                    UnityEngine.Object.DestroyImmediate(stored);
                    Require(inventory.TryAddItem(item),"Cannot add tool to isolated inventory.");
                    Require(inventory.TrySelectSlot(0),"Cannot select tool.");
                    Require(slot.CanReturn(inventory),"Empty socket doesn't accept held tool.");
                    cart.Interact(player);
                    Require(inventory.ActiveItemData==null,"Returned tool was not consumed.");
                    Require(!cart.IsPushing,"Returning a tool unexpectedly started pushing.");
                    var returned = (GameObject)new SerializedObject(slot).FindProperty("storedTool").objectReferenceValue;
                    Require(returned!=null,"Tool not attached to cart.");
                    Require(returned.GetComponentsInChildren<Collider>(true).All(c=>c.isTrigger),"Tool has a physical collider on cart.");
                    Require(returned.GetComponentInChildren<WorldItemPickup>().PersistenceRoot==returned,"Pickup root doesn't cover entire tool.");
                    Require(!slot.TryReturnTool(player),"Return can duplicate tool.");
                }
                finally { UnityEngine.Object.DestroyImmediate(template); UnityEngine.Object.DestroyImmediate(item); }
            }
            return "PASS: both real tool models return through cart body, consume inventory once, remain pickable with trigger colliders, and do not start pushing.";
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(cartRoot);
            UnityEngine.Object.DestroyImmediate(player);
            singleton.SetValue(null,previous);
            Physics.SyncTransforms();
        }
    }
}
