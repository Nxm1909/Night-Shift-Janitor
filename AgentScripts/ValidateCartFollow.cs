using System;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor;

public static class ValidateCartFollow
{
    public static string Test()
    {
        if(Application.isPlaying) throw new Exception("Run outside Play Mode.");
        var source = UnityEngine.Object.FindFirstObjectByType<PushableCart>();
        var controller = UnityEngine.Object.FindFirstObjectByType<CharacterController>();
        var root = UnityEngine.Object.Instantiate(source.gameObject);
        var player = new GameObject("CartFollowPlayerProbe");
        try
        {
            var origin = new Vector3(10000,10000,10000);
            player.transform.position = origin;
            var capsule = player.AddComponent<CharacterController>();
            capsule.radius = controller.radius;
            capsule.height = controller.height;
            capsule.center = controller.center;
            root.transform.position = origin + Vector3.forward * 5;
            Physics.SyncTransforms();
            var cart = root.GetComponent<PushableCart>();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(PushableCart).GetMethod("Awake",flags).Invoke(cart,null);
            var data = new SerializedObject(cart);
            float distance = data.FindProperty("pushDistance").floatValue;
            var facing = Quaternion.Euler(0,data.FindProperty("facingOffset").floatValue,0);
            var offset = (Vector3)typeof(PushableCart).GetField("_centerOffset",flags).GetValue(cart);
            var pose = typeof(PushableCart).GetMethod("PoseIsClear",flags);
            var target = origin + Vector3.forward * distance;
            bool corrected = (bool)pose.Invoke(cart,new object[]{target,facing,Vector3.zero,facing});
            bool previous = (bool)pose.Invoke(cart,new object[]{target-facing*offset,facing,Vector3.zero,facing});
            if(!corrected) throw new Exception("Pivot-based holding pose overlaps player or an obstacle.");
            return "PASS: pivot anchor "+distance+"m ahead is clear of player capsule (radius="+capsule.radius+"); old center-compensated pose clear="+previous;
        }
        finally { UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(player); Physics.SyncTransforms(); }
    }
}
