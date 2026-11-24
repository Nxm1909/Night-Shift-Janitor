using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class CartCollisionTests
{
    [Test]
    public void SupportProbe_RemainsSafeAfterStoredToolColliderIsDestroyed()
    {
        var root = new GameObject("CartDestroyedToolProbe");
        try
        {
            root.transform.position = new Vector3(10000,10001,10000);
            root.AddComponent<BoxCollider>();
            var tool = new GameObject("StoredToolProbe");
            tool.transform.SetParent(root.transform,false);
            var toolCollider = tool.AddComponent<BoxCollider>();
            toolCollider.isTrigger = true;
            var cart = root.AddComponent<PushableCart>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(PushableCart).GetMethod("Awake", flags).Invoke(cart,null);
            Object.DestroyImmediate(tool);
            object[] args = { root.transform.position, root.transform.rotation, .85f, 0f };
            Assert.DoesNotThrow(()=>typeof(PushableCart).GetMethod("TryFindSupport",flags).Invoke(cart,args));
        }
        finally { Object.DestroyImmediate(root); Physics.SyncTransforms(); }
    }
    [Test]
    public void PoseProbe_RejectsPlayerEvenWhenItIsThePushingPlayer()
    {
        var root = new GameObject("CartPlayerProbe");
        var player = new GameObject("PlayerProbe");
        try
        {
            root.transform.position = new Vector3(10000, 10001, 10000);
            root.AddComponent<BoxCollider>();
            var cart = root.AddComponent<PushableCart>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(PushableCart).GetMethod("Awake", flags).Invoke(cart, null);
            player.transform.position = root.transform.position + Vector3.forward * 1.2f;
            player.AddComponent<CharacterController>();
            typeof(PushableCart).GetField("_player", flags).SetValue(cart, player.transform);
            Physics.SyncTransforms();
            bool clear = (bool)typeof(PushableCart).GetMethod("PoseIsClear", flags).Invoke(cart,
                new object[] { player.transform.position, Quaternion.identity, Vector3.forward * 1.2f, Quaternion.identity });
            Assert.That(clear, Is.False, "Cart must stop before the player, not rely on PhysX to push them aside.");
            object[] args = { root.transform.position, root.transform.position + Vector3.forward * .14f, Quaternion.identity, Vector3.zero };
            bool climb = (bool)typeof(PushableCart).GetMethod("TryStep", flags).Invoke(cart, args);
            Assert.That(climb, Is.False, "Player is not a stair or a support surface.");
        }
        finally
        {
            Object.DestroyImmediate(root); Object.DestroyImmediate(player); Physics.SyncTransforms();
        }
    }
    [TestCase(.2f, false, true)]
    [TestCase(.6f, false, true)]
    [TestCase(1.5f, false, false)]
    [TestCase(.2f, true, false)]
    public void StepProbe_ClimbsLowStaticStep_ButRejectsWallsAndLooseProps(float height, bool dynamic, bool expected)
    {
        // Far from the user's scene; no simulation or scene replacement is needed.
        Vector3 origin = new Vector3(10000, 10000, 10000);
        var root = new GameObject("CartStepProbe");
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var step = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try
        {
            root.transform.position = origin + Vector3.up * .55f;
            root.AddComponent<BoxCollider>();
            var cart = root.AddComponent<PushableCart>();
            typeof(PushableCart).GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(cart, null);
            floor.transform.position = origin + Vector3.down * .5f;
            floor.transform.localScale = new Vector3(10, 1, 10);
            step.transform.position = origin + new Vector3(0, height * .5f, 1.05f);
            step.transform.localScale = new Vector3(2, height, 1);
            if (dynamic) { var body = step.AddComponent<Rigidbody>(); body.useGravity = false; }
            Physics.SyncTransforms();
            object[] args = { root.transform.position, root.transform.position + Vector3.forward * .14f, Quaternion.identity, Vector3.zero };
            bool result = (bool)typeof(PushableCart).GetMethod("TryStep", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(cart, args);
            Assert.That(result, Is.EqualTo(expected));
            if (expected) Assert.That(((Vector3)args[3]).y - root.transform.position.y, Is.EqualTo(height).Within(.01f));
        }
        finally
        {
            Object.DestroyImmediate(root); Object.DestroyImmediate(floor); Object.DestroyImmediate(step);
            Physics.SyncTransforms();
        }
    }
    [UnityTearDown]
    public IEnumerator Exit() { if (Application.isPlaying) yield return new ExitPlayMode(); }
    [UnityTest]
    public IEnumerator Cart_StopsBeforeWall_AndDoesNotLaunchDynamicObstacle()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode(); yield return null; yield return null;
        EditorApplication.isPaused = false; Application.runInBackground = true;
        var root = new GameObject("TestCart");
        root.transform.position = Vector3.up;
        root.AddComponent<BoxCollider>();
        var cart = root.AddComponent<PushableCart>();
        var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obstacle.transform.position = new Vector3(0, 1, 2);
        var body = obstacle.AddComponent<Rigidbody>(); body.useGravity = false;
        Physics.SyncTransforms();
        Vector3 start = obstacle.transform.position;
        float deadline = Time.realtimeSinceStartup + 5;
        float finish = Time.time + 1.2f;
        while (Time.time < finish && Time.realtimeSinceStartup < deadline)
        {
            cart.MoveSafely(new Vector3(0, 1, 5), Quaternion.identity);
            yield return null;
        }
        Assert.That(root.transform.position.z, Is.LessThan(1f));
        Assert.That(Vector3.Distance(start, obstacle.transform.position), Is.LessThan(.01f));
        Assert.That(body.linearVelocity.magnitude, Is.LessThan(.01f));
        Object.Destroy(body); yield return null;
        finish = Time.time + .5f;
        while (Time.time < finish && Time.realtimeSinceStartup < deadline)
        {
            cart.MoveSafely(new Vector3(0, 1, 5), Quaternion.identity);
            yield return null;
        }
        Assert.That(root.transform.position.z, Is.LessThan(1f));
        Assert.That(root.GetComponent<BoxCollider>().enabled, Is.True);
    }
}
