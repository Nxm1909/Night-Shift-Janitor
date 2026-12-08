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
        // Beyond dimSightDistance (10 m): from here only the beam can reveal it.
        actor.transform.position = new Vector3(0, 0, 15);
        brain = actor.AddComponent<WeepingAngelController>();
        cameraObject = new GameObject("Observation camera");
        cameraObject.transform.position = new Vector3(0, 1.2f, 0);
        brain.playerCamera = cameraObject.AddComponent<Camera>();
        beam = cameraObject.AddComponent<Light>();
        beam.type = LightType.Spot;
        beam.range = 20;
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
        beam.range = 12;
        Assert.That(brain.IsObserved(), Is.False);
        beam.range = 20;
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
        obstacle.transform.position = new Vector3(0, 1.2f, 7.5f);
        Physics.SyncTransforms();
        Assert.That(brain.IsObserved(), Is.False);
        obstacle.SetActive(false);
        Physics.SyncTransforms();
        Assert.That(brain.IsObserved(), Is.True);
    }

    [Test]
    public void CameraVisibilityAloneDoesNotCountWhenBeamFacesAway()
    {
        beam.enabled = false;   // only the offset flashlight lights the scene in this test
        var lightObject = new GameObject("Offset flashlight");
        lightObject.transform.SetParent(cameraObject.transform, false);
        var separateBeam = lightObject.AddComponent<Light>();
        separateBeam.type = LightType.Spot;
        separateBeam.range = 20;
        separateBeam.spotAngle = 40;
        lightObject.transform.rotation = Quaternion.Euler(0, 180, 0);
        brain.observationLight = separateBeam;
        Assert.That(brain.IsObserved(), Is.False);
        lightObject.transform.rotation = Quaternion.identity;
        Assert.That(brain.IsObserved(), Is.True);
    }

    [Test]
    public void ALampThatIsOnRevealsItFarAwayAndALampThatIsOffDoesNot()
    {
        beam.enabled = false;
        var lampObject = new GameObject("Corridor lamp");
        lampObject.transform.position = new Vector3(0, 3f, 14f);
        var lamp = lampObject.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.range = 8f;
        try
        {
            Assert.That(brain.IsObserved(), Is.True, "Standing under a lit lamp 15 m away it can be seen: it must not move.");
            lamp.enabled = false;
            Assert.That(brain.IsObserved(), Is.False, "With the lamp off it is back in the dark.");
        }
        finally { Object.DestroyImmediate(lampObject); }
    }

    [Test]
    public void InPlayerViewIgnoresTheBeamButNotClosedEyes()
    {
        beam.enabled = false;
        Assert.That(brain.IsObserved(), Is.False);
        Assert.That(brain.InPlayerView(), Is.True);
        brain.playerEyesClosed = true;
        Assert.That(brain.InPlayerView(), Is.False);
    }

    [Test]
    public void WithinDimSightDistanceLookingIsEnoughWithoutLight()
    {
        actor.transform.position = new Vector3(0, 0, 8);
        beam.enabled = false;
        Assert.That(brain.IsObserved(), Is.True, "Within 10 m its shape is visible without the flashlight.");
        brain.playerEyesClosed = true;
        Assert.That(brain.IsObserved(), Is.False, "Closed eyes still let it move.");
        brain.playerEyesClosed = false;
        cameraObject.transform.rotation = Quaternion.Euler(0, 180, 0);
        Assert.That(brain.IsObserved(), Is.False, "Looking away still lets it move.");
        cameraObject.transform.rotation = Quaternion.identity;
        obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obstacle.transform.position = new Vector3(0, 1.2f, 4f);
        Physics.SyncTransforms();
        Assert.That(brain.IsObserved(), Is.False, "A wall still hides it.");
        obstacle.SetActive(false);
        Physics.SyncTransforms();
        actor.transform.position = new Vector3(0, 0, 11);
        Assert.That(brain.IsObserved(), Is.False, "Past 10 m in the dark it cannot be seen.");
    }

    [Test]
    public void BeamCountsItsFullRangeAndADimEdgeAroundTheSpot()
    {
        // 22 degrees off the beam axis: outside the 20 degree half-angle, inside the 25 degree widened edge.
        float angle = 22f * Mathf.Deg2Rad;
        actor.transform.position = new Vector3(Mathf.Sin(angle) * 15f, 0, Mathf.Cos(angle) * 15f);
        Assert.That(brain.IsObserved(), Is.True);
        brain.beamConeScale = 1f;
        Assert.That(brain.IsObserved(), Is.False);
        brain.beamConeScale = 1.25f;
        actor.transform.position = new Vector3(0, 0, 19.5f);
        Assert.That(brain.IsObserved(), Is.True, "The whole light range counts, not 90% of it.");
    }

    [Test]
    public void HuntStateBlendsCalmToFeralStalkByMenace()
    {
        var controller = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(
            "Assets/_Project/Models/Snatcher/Snatcher_WeepingAngel.controller");
        Assert.That(controller, Is.Not.Null);
        Assert.That(System.Array.Exists(controller.parameters,
            p => p.name == "Menace" && p.type == AnimatorControllerParameterType.Float), Is.True);
        var hunt = System.Array.Find(controller.layers[0].stateMachine.states, s => s.state.name == "WA_Hunt_Loop").state;
        Assert.That(hunt, Is.Not.Null, "The controller still plays the hunt by its old state name.");
        var tree = hunt.motion as UnityEditor.Animations.BlendTree;
        Assert.That(tree, Is.Not.Null);
        Assert.That(tree.blendParameter, Is.EqualTo("Menace"));
        Assert.That(tree.children.Length, Is.EqualTo(2));
        Assert.That(tree.children[0].motion.name, Is.EqualTo("WA_Hunt_Loop"));
        Assert.That(tree.children[0].threshold, Is.EqualTo(0f));
        Assert.That(tree.children[1].motion.name, Is.EqualTo("WA_Hunt_Feral"));
        Assert.That(tree.children[1].threshold, Is.EqualTo(1f));
        Assert.That(tree.children[1].motion.averageDuration,
            Is.EqualTo(tree.children[0].motion.averageDuration).Within(0.001f), "Both loops share one cycle so their steps line up.");
    }

    Transform AddHeadFacingCamera()
    {
        actor.transform.position = new Vector3(0, 0, 5);           // the head-look angles below are measured from 5 m
        var head = new GameObject("Head").transform;
        head.SetParent(actor.transform, false);
        head.localPosition = new Vector3(0, 1.2f, 0);              // camera height
        actor.transform.rotation = Quaternion.Euler(0, 180, 0);    // body and head face the camera at the origin
        brain.headBone = head;
        brain.headLookWeight = 1f;
        return head;
    }

    [Test]
    public void HeadLookPointsAtPlayerInsideTheLimits()
    {
        var head = AddHeadFacingCamera();
        Assert.That(Quaternion.Angle(brain.HeadLookDelta(), Quaternion.identity), Is.LessThan(0.5f));
        cameraObject.transform.position = new Vector3(3, 2.4f, 0);  // about 31 degrees to the side and 12 degrees up
        Vector3 looking = brain.HeadLookDelta() * head.forward;
        Assert.That(Vector3.Angle(looking, cameraObject.transform.position - head.position), Is.LessThan(0.5f));
    }

    [Test]
    public void HeadLookStopsAtTheTurnAndTiltLimits()
    {
        var head = AddHeadFacingCamera();
        brain.headMaxAngle = 75;
        brain.headMaxPitchDown = 60;
        cameraObject.transform.position = new Vector3(0, 1.2f, 10);     // directly behind it
        Vector3 looking = brain.HeadLookDelta() * head.forward;
        Assert.That(Vector3.Angle(looking, head.forward), Is.EqualTo(75f).Within(0.5f));
        Assert.That(looking.y, Is.EqualTo(0f).Within(0.01f));
        cameraObject.transform.position = new Vector3(0, -3, 4.5f);     // almost straight below its head
        looking = brain.HeadLookDelta() * head.forward;
        Assert.That(Mathf.Asin(looking.y) * Mathf.Rad2Deg, Is.EqualTo(-60f).Within(0.5f));
    }
    [Test]
    public void ObservationFreezesTheCurrentRunFrameAndCanResumeIt()
    {
        const string folder = "Assets/_Project/Models/Snatcher/";
        var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(folder + "Snatcher_WeepingAngel.fbx");
        var model = Object.Instantiate(prefab);
        try
        {
            var animation = model.GetComponentInChildren<Animator>();
            if (animation == null) animation = model.AddComponent<Animator>();
            animation.runtimeAnimatorController = UnityEditor.AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(folder + "Snatcher_WeepingAngel.controller");
            animation.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animation.Rebind();
            animation.Play("WA_Hunt_Loop", 0, 0.37f);
            animation.Update(0f);
            brain.animator = animation;
            var bones = model.GetComponentsInChildren<Transform>();
            var positions = System.Array.ConvertAll(bones, b => b.localPosition);
            var rotations = System.Array.ConvertAll(bones, b => b.localRotation);
            var before = animation.GetCurrentAnimatorStateInfo(0);
            typeof(WeepingAngelController).GetMethod("FreezeCurrentMotion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(brain, null);
            animation.Update(0.25f);
            var frozen = animation.GetCurrentAnimatorStateInfo(0);
            Assert.That(frozen.fullPathHash, Is.EqualTo(before.fullPathHash));
            Assert.That(frozen.normalizedTime, Is.EqualTo(before.normalizedTime).Within(0.0001f));
            for (int j = 0; j < bones.Length; j++)
            {
                Assert.That(Vector3.Distance(bones[j].localPosition, positions[j]), Is.LessThan(0.0001f), bones[j].name);
                Assert.That(Quaternion.Angle(bones[j].localRotation, rotations[j]), Is.LessThan(0.05f), bones[j].name);
            }
            animation.speed = 1f;
            animation.Update(0.05f);
            Assert.That(animation.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.GreaterThan(frozen.normalizedTime));
        }
        finally { Object.DestroyImmediate(model); }
    }
}
