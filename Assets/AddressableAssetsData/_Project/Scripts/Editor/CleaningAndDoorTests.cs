using System.Collections;
using System.Linq;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class CleaningAndDoorTests
{
    [UnityTearDown]
    public IEnumerator Exit() { if (Application.isPlaying) yield return new ExitPlayMode(); }

    private static void Set(Object target, string name, Object value)
    {
        var serialized = new SerializedObject(target);
        serialized.FindProperty(name).objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static PlayerInteraction Player(Transform camera)
    {
        var player = new GameObject("InteractionTestPlayer").AddComponent<PlayerInteraction>();
        Set(player, "playerCamera", camera);
        var serialized = new SerializedObject(player);
        serialized.FindProperty("interactableLayer").intValue = 1 << LayerMask.NameToLayer("Interactable");
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return player;
    }

    [UnityTest]
    public IEnumerator Puddle_HoldShrinks_CancelRestores_CompleteRemoves()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return null;
        yield return null;
        EditorApplication.isPaused = false;
        Application.runInBackground = true;
        var camera = new GameObject("InteractionTestCamera").transform;
        var player = Player(camera);
        var puddle = new GameObject("TestPuddle");
        puddle.SetActive(false);
        puddle.transform.position = new Vector3(0, 0, 1.5f);
        puddle.layer = LayerMask.NameToLayer("Interactable");
        var collider = puddle.AddComponent<BoxCollider>();
        var task = puddle.AddComponent<TaskInteractable>();
        var serialized = new SerializedObject(task);
        serialized.FindProperty("_interactionPrompt").stringValue = "[E] Lau bãi nước";
        serialized.FindProperty("_holdDuration").floatValue = .5f;
        serialized.FindProperty("objectiveId").intValue = (int)ObjectiveId.CleanPuddle;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        var visual = new GameObject("CleaningVisual").transform;
        visual.SetParent(puddle.transform, false);
        var progress = puddle.AddComponent<PuddleCleaningVisual>();
        Set(progress, "visual", visual);
        puddle.SetActive(true);
        Physics.SyncTransforms();
        yield return null;
        Vector3 colliderSize = collider.bounds.size;
        player.ProcessInteraction(true, false);
        Assert.That(visual.localScale.x, Is.LessThan(1f));
        Assert.That(visual.localScale.x, Is.GreaterThan(0f));
        Assert.That(visual.localScale.z, Is.EqualTo(1f));
        Assert.That(collider.bounds.size, Is.EqualTo(colliderSize));
        float firstScale = visual.localScale.x;
        yield return null;
        player.ProcessInteraction(true, false);
        Assert.That(visual.localScale.x, Is.LessThan(firstScale));
        player.ProcessInteraction(false, false);
        Assert.That(visual.localScale, Is.EqualTo(Vector3.one));
        float deadline = Time.realtimeSinceStartup + 3f;
        while (puddle != null && Time.realtimeSinceStartup < deadline)
        {
            player.ProcessInteraction(true, false);
            yield return null;
        }
        Assert.That(puddle == null, Is.True, "Task completion must remove the puddle through the original task flow.");
        Object.Destroy(player.gameObject);
        Object.Destroy(camera.gameObject);
    }

    [UnityTest]
    public IEnumerator Door_StartsClosed_HandleE_OpensGradually()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return null;
        yield return null;
        EditorApplication.isPaused = false;
        Application.runInBackground = true;
        var parent = new GameObject("DoorFrameTest").transform;
        parent.rotation = Quaternion.Euler(0, 30, 0);
        var hinge = new GameObject("DoorHinge").transform;
        hinge.SetParent(parent, false);
        var door = hinge.gameObject.AddComponent<InteractableDoor>();
        var closed = hinge.rotation;
        var handle = new GameObject("DoorHandleInteraction");
        handle.transform.SetParent(hinge, false);
        handle.AddComponent<BoxCollider>().size = Vector3.one * .3f;
        handle.layer = LayerMask.NameToLayer("Interactable");
        var interaction = handle.AddComponent<DoorHandleInteractable>();
        Set(interaction, "door", door);
        var camera = new GameObject("InteractionTestCamera").transform;
        camera.position = handle.transform.position - handle.transform.forward;
        camera.rotation = handle.transform.rotation;
        var player = Player(camera);
        Physics.SyncTransforms();
        yield return null;
        Assert.That(Quaternion.Angle(hinge.localRotation, Quaternion.Euler(0, 90, 0)), Is.LessThan(.01f));
        Assert.That(door.IsOpen, Is.False);
        player.ProcessInteraction(false, false);
        Assert.That(door.IsOpen, Is.False);
        player.ProcessInteraction(true, false);
        Assert.That(door.IsOpen, Is.True, "The existing E interaction ray must hit the handle.");
        Assert.That(Quaternion.Angle(hinge.rotation, closed), Is.LessThan(.01f), "Opening must not snap immediately.");
        float until = Time.time + .25f;
        float deadline = Time.realtimeSinceStartup + 3f;
        while (Time.time < until && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(Quaternion.Angle(hinge.rotation, closed), Is.InRange(1f, 89f));
        until = Time.time + .8f;
        deadline = Time.realtimeSinceStartup + 3f;
        while (Time.time < until && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(Quaternion.Angle(hinge.localRotation, Quaternion.identity), Is.LessThan(.1f));
        Assert.That(interaction.InteractionPrompt, Is.Empty);
        Object.Destroy(parent.gameObject);
        Object.Destroy(player.gameObject);
        Object.Destroy(camera.gameObject);
    }

    [Test]
    public void SampleScene_ConfiguresOnlyRequestedDoorAndPuddle()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var puddle = Object.FindObjectsByType<TaskInteractable>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Single(task => task.name == "PuddleColor").gameObject;
        Assert.That(puddle.activeInHierarchy, Is.False, "The puddle is hidden before the shift starts.");
        Assert.That(puddle.GetComponent<PuddleCleaningVisual>(), Is.Not.Null);
        Assert.That(puddle.GetComponent<BoxCollider>(), Is.Not.Null);
        Assert.That(puddle.GetComponent<MeshFilter>(), Is.Null);
        Assert.That(puddle.transform.Find("CleaningVisual").GetComponent<MeshRenderer>(), Is.Not.Null);
        var hinge = GameObject.Find("PortalDoor (11)").transform.Find("DoorHinge");
        Assert.That(hinge, Is.Not.Null);
        Assert.That(hinge.GetComponent<InteractableDoor>(), Is.Not.Null);
        Assert.That(hinge.Find("Cube.001").GetComponent<BoxCollider>(), Is.Not.Null);
        Assert.That(hinge.Find("DoorHandleInteraction").GetComponent<DoorHandleInteractable>(), Is.Not.Null);
        Assert.That(Quaternion.Angle(hinge.localRotation, Quaternion.Euler(0, 90, 0)), Is.LessThan(.01f));
    }
}
