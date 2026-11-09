using NUnit.Framework;
using UnityEngine;

public sealed class WeepingAngelObservationTests
{
    GameObject actor, cameraObject, obstacle;
    WeepingAngelController brain;
    Light beam;

    [SetUp]
    public void SetUp()
    {
        actor = new GameObject("Angel observation test");
        actor.SetActive(false);
        actor.transform.position = new Vector3(0, 0, 5);
        brain = actor.AddComponent<WeepingAngelController>();
        cameraObject = new GameObject("Observation camera");
        cameraObject.transform.position = new Vector3(0, 1.2f, 0);
        brain.playerCamera = cameraObject.AddComponent<Camera>();
        beam = cameraObject.AddComponent<Light>();
        beam.type = LightType.Spot;
        beam.range = 12;
        beam.spotAngle = 40;
        brain.observationLight = beam;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(actor);
        Object.DestroyImmediate(cameraObject);
        if (obstacle != null) Object.DestroyImmediate(obstacle);
    }

    [Test]
    public void ObservationRequiresCameraAndEnabledBeamWithinUsefulRange()
    {
        Assert.That(brain.IsObserved(), Is.True);
        beam.enabled = false;
        Assert.That(brain.IsObserved(), Is.False);
        beam.enabled = true;
        beam.range = 4;
        Assert.That(brain.IsObserved(), Is.False);
        beam.range = 12;
        cameraObject.transform.rotation = Quaternion.Euler(0, 180, 0);
        Assert.That(brain.IsObserved(), Is.False);
        cameraObject.transform.rotation = Quaternion.identity;
        brain.playerEyesClosed = true;
        Assert.That(brain.IsObserved(), Is.False);
    }

    [Test]
    public void WallBlocksObservationEvenWhenLightAndCameraFaceTarget()
    {
        obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obstacle.transform.position = new Vector3(0, 1.2f, 2.5f);
        Physics.SyncTransforms();
        Assert.That(brain.IsObserved(), Is.False);
        obstacle.SetActive(false);
        Physics.SyncTransforms();
        Assert.That(brain.IsObserved(), Is.True);
    }

    [Test]
    public void CameraVisibilityAloneDoesNotCountWhenBeamFacesAway()
    {
        var lightObject = new GameObject("Offset flashlight");
        lightObject.transform.SetParent(cameraObject.transform, false);
        var separateBeam = lightObject.AddComponent<Light>();
        separateBeam.type = LightType.Spot;
        separateBeam.range = 12;
        separateBeam.spotAngle = 40;
        lightObject.transform.rotation = Quaternion.Euler(0, 180, 0);
        brain.observationLight = separateBeam;
        Assert.That(brain.IsObserved(), Is.False);
        lightObject.transform.rotation = Quaternion.identity;
        Assert.That(brain.IsObserved(), Is.True);
    }
}
