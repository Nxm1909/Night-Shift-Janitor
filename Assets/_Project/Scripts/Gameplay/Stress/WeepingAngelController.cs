// Weeping-Angel brain for the Snatcher (SCP-173 / "quantum locked" rules). It moves ONLY while nobody sees it, and
// while seen nothing about it moves at all: not the body, not the animation, not the head. Seen means: the player's
// eyes are open, some part of it is on screen, no wall is in between, and it can be made out (close by, in the
// flashlight beam or under any lamp that is on). Its head turns toward the player only while unseen, so each glance
// back finds it already staring.
// Works with the Snatcher_WeepingAngel.controller produced by SnatcherAnimJsonImporter (state names = clip names).
using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

// After PlayerLook (20) has turned the camera this frame: the last check uses the view that is about to be drawn.
[DefaultExecutionOrder(100)]
[RequireComponent(typeof(NavMeshAgent))]
public class WeepingAngelController : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;
    public Transform player;
    public Animator animator;
    public Transform headBone;                       // mixamorig:Head
    [Tooltip("Mouth point in Head-bone local space (glTF/glTFast: (0, 3.5, 7); UnityGLTF flips Z: (0, 3.5, -7)). Camera looks here during the kill.")]
    public Vector3 mouthLocal = new Vector3(0f, 3.5f, 7f);
    public Transform leftHand, rightHand;            // mixamorig:LeftHand / RightHand (camera rides between them during the kill)
    public Vector3 headForwardLocal = Vector3.forward;
    [Tooltip("Points tested for visibility (head, chest, hips, both hands). Empty = this transform + 1.2 m.")]
    public Transform[] sightPoints;

    [Header("Visibility")]
    public LayerMask occluders = ~0;
    [Range(0f, 0.3f)] public float viewportMargin = 0f;
    [Tooltip("Set by an eyes-closed / lights-out system: while true the player sees nothing.")]
    public bool playerEyesClosed;
    public Light observationLight;
    [Tooltip("Within this distance the player can make out its shape without any light: looking at it is enough.")]
    [Min(0f)] public float dimSightDistance = 10f;
    [Tooltip("Farther away it must be lit by the observation light: share of the light's range that counts.")]
    [Range(0.1f, 1.5f)] public float beamRangeFactor = 1f;
    [Tooltip("Scales the light's cone: 1.25 also counts the dimmer edge just outside the spot.")]
    [Range(0.5f, 2f)] public float beamConeScale = 1.25f;
    [Tooltip("Any lamp that is on (corridor, classroom, emergency light) also reveals it, at any distance.")]
    public bool sceneLightsReveal = true;
    [Tooltip("Share of a lamp's range in which it is bright enough to make the Snatcher out.")]
    [Range(0.1f, 1f)] public float sceneLightRangeFactor = 0.75f;
    public UnityEvent onFinished = new UnityEvent();
    public bool IsKilling => state == State.Killing;
    public bool IsHunting => state == State.Hunting;
    public bool IsMoving => IsHunting && !paused && agent != null && agent.isActiveAndEnabled &&
        agent.isOnNavMesh && !agent.isStopped && agent.velocity.sqrMagnitude > 0.01f;
    bool encounterEnabled;
    bool paused;
    float animatorSpeedBeforePause;
    readonly RaycastHit[] sightHits = new RaycastHit[32];

    public void BeginEncounter()
    {
        ResetEncounter();
        encounterEnabled = true;
        awake = true;
    }

    private NightShiftJanitor.Gameplay.Stress.EncounterCinematic killCinematic;
    public void ResetEncounter()
    {
        killCinematic?.Dispose();killCinematic=null;
        StopAllCoroutines();
        encounterEnabled = false;
        paused = false;
        awake = false;
        lastPose = -1;
        headDelta = Quaternion.identity;
        headYawSide = 0f;
        nextRepathAt = 0f;
        state = State.Dormant;
        menace = 0f;
        stuckSeconds = 0f;
        holdCatch = false;
        stalkDistance = 0f;
        if (hasMenace && animator) animator.SetFloat(menaceHash, 0f);
        if (!agent) agent = GetComponent<NavMeshAgent>();
        ApplyAgentSettings();
        if (agent && agent.enabled && agent.isOnNavMesh) { agent.isStopped = true; agent.ResetPath(); }
        if (animator) FreezeOn(dormantState);
    }

    public void SetPaused(bool value)
    {
        if (paused == value) return;
        paused = value;
        if (animator)
        {
            if (value) { animatorSpeedBeforePause = animator.speed; animator.speed = 0f; }
            else animator.speed = animatorSpeedBeforePause;
        }
        if (agent && agent.enabled && agent.isOnNavMesh) agent.isStopped = value || state != State.Hunting;
    }

    [Header("Movement (unobserved)")]
    public float huntSpeed = 9f;
    [Tooltip("m/s^2. It needs huntSpeed / huntAcceleration seconds to reach full speed, so a quick glance away moves it "
             + "less than a long look away. 999 = the old instant start.")]
    public float huntAcceleration = 40f;
    [Tooltip("Degrees per second the body turns toward its movement direction (was an instant snap).")]
    public float turnSpeed = 720f;
    [Tooltip("Seconds to blend from the frozen pose into the hunt loop (was an instant cut).")]
    public float huntBlendTime = 0.12f;
    [Tooltip("Hunt loop playback speed while it is still accelerating (1 at full speed), so the legs do not race on the spot.")]
    [Range(0.2f, 1f)] public float huntAnimMinSpeed = 0.55f;
    [Tooltip("Seconds between path updates; also updated when the player moves more than 0.3 m.")]
    public float repathInterval = 0.1f;
    [Tooltip("Seen again after moving less than this (a one-frame flicker of the beam): "
             + "keep the same pose and facing instead of jumping to a new pose.")]
    public float minRepositionDistance = 0.35f;
    [Tooltip("Lit again while the player could already see it moving (in view, outside the beam): blend into the pose "
             + "and turn to face the player over this time. A reveal after a look away always cuts. 0 = always cut.")]
    public float freezeBlendTime = 0.12f;

    [Header("Menace: calm stalk far away -> feral stalk up close")]
    [Tooltip("Float parameter of the hunt blend tree: 0 = WA_Hunt_Loop (tall, arms hanging), 1 = WA_Hunt_Feral (folded forward, claws reaching).")]
    public string menaceParameter = "Menace";
    [Tooltip("At or beyond this distance it moves calmly.")]
    public float menaceFarDistance = 14f;
    [Tooltip("At or within this distance it is fully feral.")]
    public float menaceNearDistance = 4f;
    [Tooltip("Seconds to turn fully feral while closing in.")]
    [Min(0.05f)] public float menaceRiseSeconds = 1.2f;
    [Tooltip("Seconds to settle back to calm once the player has got away. Slower than the rise on purpose.")]
    [Min(0.05f)] public float menaceFallSeconds = 3.5f;
    public float Menace => menace;
    int menaceHash;
    bool hasMenace;
    float menace;

    [Header("Shared hunt (set at runtime by the night hunt)")]
    [Tooltip("Multiplies huntSpeed and huntAcceleration. The night hunt raises it during its rage phase.")]
    [Min(0.1f)] public float speedMultiplier = 1f;
    [Tooltip("Another hunter. While farther than flankUntilDistance, the Snatcher aims for the side of the player "
             + "opposite this transform so both monsters do not arrive along the same corridor.")]
    public Transform flankAvoid;
    public float flankOffset = 7f;
    public float flankUntilDistance = 9f;
    [Tooltip("Set by the night hunt while the player is inside a door animation: it keeps coming but cannot bite yet.")]
    [HideInInspector] public bool holdCatch;
    [Tooltip("Set at runtime: while > 0 it creeps up (unseen) to this distance from the player and waits there.")]
    [HideInInspector] public float stalkDistance;
    /// <summary>Seconds it has been hunting unseen without getting any closer (no full path, or not moving).</summary>
    public float StuckSeconds => stuckSeconds;
    float stuckSeconds;

    [Header("Catch (tune these when the model or its size changes; shown as gizmos when selected)")]
    [Tooltip("Red circle. It grabs the player when its root gets this close while unobserved.")]
    public float catchDistance = 1.0f;
    [Tooltip("Yellow circle. Distance the kill animation was made for. Caught closer than this, it steps back to it while coiling.")]
    public float killStandDistance = 1.0f;
    [Tooltip("When it freezes, no bone of the model may be closer to the player's camera than this; it is set back along "
             + "the line to the player until that holds. Use the camera near plane + half the body thickness. "
             + "Works for any model, size and pose. 0 = off.")]
    public float cameraClearance = 0.6f;

    [Header("Pose escalation (far -> near)")]
    public string[] poseStates = { "WA_Pose_01_Lurk", "WA_Pose_02_Crawl", "WA_Pose_03_Stalk", "WA_Pose_04_Charge", "WA_Pose_05_Lunge", "WA_Pose_06_Snatch" };
    [Tooltip("Pose i is used while distance <= bandMax[i]; pick the nearest band that matches.")]
    public float[] bandMax = { 999f, 12f, 8f, 5f, 3f, 1.5f };
    public string dormantState = "WA_Pose_00_Weep";
    public string huntState = "WA_Hunt_Loop";
    public string killState = "WA_Kill_Snatch";
    public float killDuration = 3.2f;
    [Tooltip("Clip time when both hands close on the player's neck; the camera is attached from here.")]
    public float grabTime = 0.38f;
    public float liftTime = 0.5f, tiltTime = 1.15f, untiltTime = 1.95f, biteTime = 2.4f;
    [Tooltip("Player eye relative to the grip (neck) point: up / back toward the player. Values for a 2.4x scaled Snatcher.")]
    public float eyeAboveNeck = 0.13f, eyeBehindNeck = 0.1f;
    [Tooltip("During the kill the view never comes closer than this to the mouth, nor to the axis of the body " +
             "(feet to head), so the camera never ends up inside the model.")]
    public float mouthClearance = 0.8f, bodyClearance = 0.55f;
    [Tooltip("Unused: the view now goes black on the bite itself.")]
    public float blackoutDelay = 0.04f;
    [Tooltip("The bite lands (and the view goes black) once the mouth is this close to the grip on the player's neck.")]
    public float biteReachDistance = 0.5f;

    [Header("Head turns toward the player while unseen (it never moves while seen)")]
    [Tooltip("Off = the head keeps its animated pose.")]
    public bool headFollowsPlayer = true;
    [Range(0f, 1f)] public float headLookWeight = 0.85f;
    [Tooltip("Largest turn left / right from the frozen pose, in degrees.")]
    public float headMaxAngle = 75f;
    [Tooltip("Largest tilt up / down from the frozen pose, in degrees.")]
    public float headMaxPitchUp = 35f, headMaxPitchDown = 60f;
    [Tooltip("Seconds the head needs to settle on a new target (smaller = snappier).")]
    public float headSmoothTime = 0.16f;
    [Tooltip("Top speed of the head turn, degrees per second.")]
    public float headTurnSpeed = 240f;
    [Tooltip("Bones that share the turn, counted from the head upward: 2 = head + neck. A long-necked model can use 3-5. "
             + "Found by walking up from the head bone, so it does not depend on bone names.")]
    [Range(1, 6)] public int lookChainLength = 2;
    [Tooltip("Share of the turn taken by the bones below the head (spread evenly); the head does the rest.")]
    [Range(0f, 0.8f)] public float neckShare = 0.35f;

    [Header("Events (audio stingers, light flicker, camera shake)")]
    public UnityEvent onFirstSeen, onRepositioned, onStartHunting, onKill, onGrab, onLift, onHeadTilt, onHeadReturn, onBite, onBlackout;

    enum State { Dormant, Frozen, Hunting, Killing }
    State state = State.Dormant;
    NavMeshAgent agent;
    bool awake;
    int lastPose = -1;
    Quaternion headDelta = Quaternion.identity;
    float headYawSide;                // which shoulder it looks over when the player is behind it
    float nextRepathAt;
    Vector3 lastRepathTarget;
    float huntClipLength = 0.6f;
    Transform[] lookChain = new Transform[0];      // neck ... head (head last)
    Quaternion[] lookPosed = new Quaternion[0];
    Transform[] bodyBones = new Transform[0];
    Transform[] boneSamples = new Transform[0];   // spread over the whole body: a hand or the head peeking out counts
    Plane[] planes = new Plane[6];
    Vector3 frameStartPosition;
    Light[] sceneLights = new Light[0];
    float nextLightScan;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        if (!animator) animator = GetComponentInChildren<Animator>();
        if (!animator) { Debug.LogError("[Weeping Angel] Animator is required.", this); enabled = false; return; }
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.applyRootMotion = false;
        BuildLookChain();
        var bones = new System.Collections.Generic.HashSet<Transform>();
        foreach (var skin in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            foreach (var bone in skin.bones) if (bone) bones.Add(bone);
        if (bones.Count == 0) foreach (var t in animator.GetComponentsInChildren<Transform>(true)) bones.Add(t);
        bodyBones = new Transform[bones.Count];
        bones.CopyTo(bodyBones);
        int sampleCount = Mathf.Min(16, bodyBones.Length);
        boneSamples = new Transform[sampleCount];
        for (int i = 0; i < sampleCount; i++) boneSamples[i] = bodyBones[i * bodyBones.Length / sampleCount];
        if (animator.runtimeAnimatorController)
            foreach (var clip in animator.runtimeAnimatorController.animationClips)
                if (clip && clip.name == huntState && clip.length > 0.01f) huntClipLength = clip.length;
        menaceHash = Animator.StringToHash(menaceParameter);
        foreach (var parameter in animator.parameters)
            if (parameter.nameHash == menaceHash && parameter.type == AnimatorControllerParameterType.Float) hasMenace = true;
        ApplyAgentSettings();
        FreezeOn(dormantState);
        state = State.Dormant;
    }

    void BuildLookChain()
    {
        var chain = new System.Collections.Generic.List<Transform>();
        for (Transform t = headBone; t && t != animator.transform && chain.Count < lookChainLength; t = t.parent) chain.Insert(0, t);
        lookChain = chain.ToArray();
        lookPosed = new Quaternion[lookChain.Length];
    }

    void ApplyAgentSettings()
    {
        if (!agent) return;
        agent.speed = HuntSpeedNow; agent.acceleration = Mathf.Max(1f, huntAcceleration * speedMultiplier); agent.angularSpeed = 2000f;
        agent.updateRotation = false; agent.autoBraking = false;
        agent.stoppingDistance = Mathf.Max(0.1f, catchDistance - 0.3f);   // must end up inside catchDistance
    }

    void Update()
    {
        if (!encounterEnabled || paused || Time.timeScale <= 0f || state == State.Killing || !player || !agent.enabled || !agent.isOnNavMesh) return;
        frameStartPosition = transform.position;
        bool seen = IsObserved();
        float dist = Vector3.Distance(Flat(transform.position), Flat(player.position));

        if (seen)
        {
            if (state == State.Dormant && !awake) { awake = true; onFirstSeen.Invoke(); }
            if (state == State.Hunting) FreezeSeen(false);
            return;
        }

        if (!awake) return;
        if (state != State.Hunting)
        {
            bool resumeFrozenMotion = state == State.Frozen;
            state = State.Hunting;
            nextRepathAt = 0f;
            animator.speed = huntAnimMinSpeed;
            if (!resumeFrozenMotion)
            {
                if (huntBlendTime > 0f) animator.CrossFadeInFixedTime(huntState, huntBlendTime, 0, Random.value * huntClipLength);
                else animator.Play(huntState, 0, Random.value);
            }
            agent.isStopped = false;
            onStartHunting.Invoke();
        }
        agent.speed = HuntSpeedNow;
        agent.acceleration = Mathf.Max(1f, huntAcceleration * speedMultiplier);
        UpdateMenace(dist);
        if (stalkDistance > 0f && dist <= stalkDistance)
        {
            // Close enough to be waiting there the next time the player turns around.
            agent.isStopped = true; agent.velocity = Vector3.zero;
            animator.speed = 0f;
            stuckSeconds = 0f;
            return;
        }
        // Asking for a new path every frame makes the agent hesitate; ask on a timer or when the player has moved.
        if (Time.time >= nextRepathAt || (player.position - lastRepathTarget).sqrMagnitude > 0.09f)
        {
            nextRepathAt = Time.time + repathInterval;
            lastRepathTarget = player.position;
            if (!TryGetHuntDestination(dist, out Vector3 destination) || !agent.SetDestination(destination))
            { agent.isStopped = true; stuckSeconds += Time.deltaTime; return; }
            agent.isStopped = false;
        }
        Vector3 v = agent.desiredVelocity; v.y = 0;
        if (v.sqrMagnitude < 0.01f) { v = agent.velocity; v.y = 0; }
        if (v.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(v), turnSpeed * Time.deltaTime);
        // Faster than its authored speed (rage): the hunt loop plays faster too instead of sliding.
        animator.speed = Mathf.Lerp(huntAnimMinSpeed, 1f, Mathf.Clamp01(agent.velocity.magnitude / Mathf.Max(0.01f, huntSpeed)))
            * Mathf.Max(1f, Mathf.Min(speedMultiplier, agent.velocity.magnitude / Mathf.Max(0.01f, huntSpeed)));
        // Stuck: the path ends short of the player (a ledge it cannot climb) or it is not moving while far away.
        bool blocked = !agent.pathPending && dist > catchDistance + 0.6f &&
            (agent.pathStatus != NavMeshPathStatus.PathComplete || agent.velocity.sqrMagnitude < 0.25f * 0.25f);
        stuckSeconds = blocked ? stuckSeconds + Time.deltaTime : 0f;
        if (!holdCatch && dist <= catchDistance && ClearLine(playerCamera.transform.position, transform.position + Vector3.up)) StartCoroutine(Kill());
    }

    /// <summary>
    /// Seen: stop dead on this exact frame. A sighting found only now, after the camera turned this frame, also
    /// undoes this frame's step, so the player never catches it in motion.
    /// </summary>
    void FreezeSeen(bool undoThisFrame)
    {
        agent.isStopped = true; agent.velocity = Vector3.zero;
        if (undoThisFrame && (transform.position - frameStartPosition).sqrMagnitude > 0.000001f) agent.Warp(frameStartPosition);
        agent.ResetPath();
        FreezeCurrentMotion();
        onRepositioned.Invoke();
    }

    void LateUpdate()
    {
        if (state == State.Hunting && encounterEnabled && !paused && Time.timeScale > 0f && agent.enabled && agent.isOnNavMesh &&
            IsObserved())
            FreezeSeen(true);
        if ((state != State.Frozen && state != State.Hunting) || !headBone) return;
        // Quantum locked: while seen the head keeps exactly the turn it had when it was caught.
        if (state == State.Hunting && headFollowsPlayer && playerCamera && !paused && Time.deltaTime > 0f)
        {
            // The animator has just written this frame's pose, so the bones are back at the animated pose here.
            Quaternion target = HeadLookDelta();
            Quaternion eased = Quaternion.Slerp(headDelta, target, 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, headSmoothTime)));
            headDelta = Quaternion.RotateTowards(headDelta, eased, headTurnSpeed * Time.deltaTime);
        }
        // Spread the turn along the chain: each bone below the head takes an equal part of neckShare, the head ends
        // exactly on the target. World rotations are read first because turning a parent also turns its children.
        int n = lookChain.Length;
        for (int i = 0; i < n; i++) lookPosed[i] = lookChain[i].rotation;
        for (int i = 0; i < n; i++)
        {
            float share = i == n - 1 ? 1f : neckShare * (i + 1) / (n - 1);
            lookChain[i].rotation = Quaternion.Slerp(Quaternion.identity, headDelta, share) * lookPosed[i];
        }
    }

    // Stop at the exact current run/transition frame. Do not Play, CrossFade, face the
    // player or push the actor back: each would replace the posture/position just seen.
    void FreezeCurrentMotion()
    {
        state = State.Frozen;
        animator.speed = 0f;
        // The head keeps its current turn: resetting it here would move it in front of the player.
    }

    void FreezeOn(string st)
    {
        animator.speed = 1f;
        animator.Play(st, 0, 0f);
        animator.Update(0f);
        animator.speed = 0f;
        ComputeHeadSnap();
    }

    /// <summary>
    /// Sets the body back along the line to the player until no bone is closer to the camera than cameraClearance,
    /// so a pose that reaches forward never ends up inside the camera, whatever the model, its size or the pose.
    /// </summary>
    void KeepCameraClear()
    {
        if (cameraClearance <= 0f || bodyBones.Length == 0 || !playerCamera || !agent.enabled || !agent.isOnNavMesh) return;
        Vector3 cam = playerCamera.transform.position;
        Vector3 away = Flat(transform.position) - Flat(cam);
        if (away.sqrMagnitude < 0.0001f) away = -transform.forward;
        away.Normalize();
        float push = 0f;
        for (int pass = 0; pass < 4; pass++)   // stepping back by the shortfall gains less than the step for bones above / beside the camera
        {
            float nearest = float.MaxValue;
            Vector3 offset = away * push;
            foreach (var bone in bodyBones)
                if (bone) nearest = Mathf.Min(nearest, (bone.position + offset - cam).sqrMagnitude);
            float shortfall = cameraClearance - Mathf.Sqrt(nearest);
            if (shortfall <= 0.005f) break;
            push += shortfall;
        }
        if (push > 0.005f) agent.Move(away * Mathf.Min(push, 2f));
    }

    int PickPose(float d)
    {
        int i = 0;
        for (int k = 0; k < bandMax.Length && k < poseStates.Length; k++) if (d <= bandMax[k]) i = k;
        int last = Mathf.Min(bandMax.Length, poseStates.Length) - 1;
        // Nearest band: stay on its pose. The pose before it reaches further forward and would end up inside the camera.
        if (i == lastPose && i < last) i = (i > 0 && Random.value < 0.5f) ? i - 1 : i + 1;
        return i;
    }

    // Called right after a pose is applied: the head already looks at the player on the first frame it is seen.
    void ComputeHeadSnap()
    {
        headDelta = Quaternion.identity;
        headYawSide = 0f;
        if (!headBone || !playerCamera) return;
        headDelta = HeadLookDelta();
    }

    /// <summary>
    /// World-space rotation that turns the posed head toward the player's camera: a turn left / right about the
    /// body's up axis and a tilt up / down, each limited, so the head never twists further than a neck could.
    /// </summary>
    public Quaternion HeadLookDelta()
    {
        Vector3 up = transform.up;
        Vector3 facing = headBone.TransformDirection(headForwardLocal).normalized;
        Vector3 to = playerCamera.transform.position - headBone.position;
        if (to.sqrMagnitude < 0.0001f) return headDelta;
        to.Normalize();
        Vector3 facingFlat = Vector3.ProjectOnPlane(facing, up), toFlat = Vector3.ProjectOnPlane(to, up);
        if (facingFlat.sqrMagnitude < 0.0001f) facingFlat = Vector3.ProjectOnPlane(transform.forward, up);   // head pointing straight up / down
        facingFlat.Normalize();
        float yaw = toFlat.sqrMagnitude > 0.0001f ? Vector3.SignedAngle(facingFlat, toFlat, up) : 0f;
        // Player almost directly behind: keep looking over the same shoulder instead of flipping side every frame.
        if (Mathf.Abs(yaw) > 155f && headYawSide != 0f) yaw = Mathf.Abs(yaw) * headYawSide;
        else if (Mathf.Abs(yaw) > 1f) headYawSide = Mathf.Sign(yaw);
        float pitchNow = Mathf.Asin(Mathf.Clamp(Vector3.Dot(facing, up), -1f, 1f)) * Mathf.Rad2Deg;
        float pitchTo = Mathf.Asin(Mathf.Clamp(Vector3.Dot(to, up), -1f, 1f)) * Mathf.Rad2Deg;
        yaw = Mathf.Clamp(yaw, -headMaxAngle, headMaxAngle) * headLookWeight;
        float pitch = Mathf.Clamp(pitchTo - pitchNow, -headMaxPitchDown, headMaxPitchUp) * headLookWeight;
        Quaternion turn = Quaternion.AngleAxis(yaw, up);
        Vector3 right = Vector3.Cross(up, turn * facingFlat);
        return Quaternion.AngleAxis(-pitch, right) * turn;     // Unity: a positive angle about +right tilts down
    }

    void FacePlayer()
    {
        Vector3 to = player.position - transform.position; to.y = 0;
        if (to.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(to);
    }

    void OnDisable(){StopAllCoroutines();killCinematic?.Dispose();killCinematic=null;}

    IEnumerator Kill()
    {
        killCinematic=new NightShiftJanitor.Gameplay.Stress.EncounterCinematic(this,NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager>());
        state = State.Killing;
        agent.isStopped = true; agent.velocity = Vector3.zero;
        FacePlayer();
        headDelta = Quaternion.identity;
        animator.speed = 1f;
        animator.Play(killState, 0, 0f);
        onKill.Invoke();
        float t = 0;
        bool grabbed = false, lifted = false, tilted = false, back = false, bitten = false, dark = false;
        var cam = playerCamera ? playerCamera.transform : null;
        while (t < killDuration)
        {
            if (paused || Time.timeScale <= 0f) { yield return null; continue; }
            t += killCinematic.DeltaTime;
            if (!grabbed && t >= grabTime) { grabbed = true; onGrab.Invoke(); }
            if (!lifted && t >= liftTime) { lifted = true; onLift.Invoke(); }
            if (!tilted && t >= tiltTime) { tilted = true; onHeadTilt.Invoke(); }
            if (!back && t >= untiltTime) { back = true; onHeadReturn.Invoke(); }
            Vector3 mouth = headBone ? headBone.TransformPoint(mouthLocal) : transform.position;
            Vector3 neck = leftHand && rightHand ? (leftHand.position + rightHand.position) * 0.5f : cam ? cam.position : mouth;
            // The bite pulls the victim's head into the mouth: cut to black the moment the mouth reaches the grip
            // (or at the authored bite time), so the view never ends up inside the jaws.
            bool mouthOnVictim = grabbed && (neck - mouth).sqrMagnitude < biteReachDistance * biteReachDistance;
            if (!bitten && (t >= biteTime || mouthOnVictim)) { bitten = true; onBite.Invoke(); }
            if (!dark && bitten) { dark = true; onBlackout.Invoke(); }
            if (cam && headBone && !dark)
            {
                // Neck in its hands: the player's eye stays exactly where it is held (lifted with the grip). It is
                // never pushed away from the body, or the hands would be seen closing on thin air.
                if (grabbed && leftHand && rightHand)
                {
                    Vector3 eye = neck + Vector3.up * eyeAboveNeck + transform.forward * eyeBehindNeck;
                    cam.position = Vector3.Lerp(cam.position, eye, 30f * Time.deltaTime);
                }
                else cam.position = KeepOutside(cam.position, mouth);   // still reaching: do not walk into it
                var look = Quaternion.LookRotation(mouth - cam.position);   // stare into the mouth, never at the skull
                cam.rotation = Quaternion.Slerp(cam.rotation, look, 25f * Time.deltaTime);
            }
            yield return null;
        }
        killCinematic?.Dispose();killCinematic=null;
        onFinished.Invoke();
    }

    /// <summary>The view pushed out of the Snatcher: clear of its mouth and of its body's feet-to-head axis.</summary>
    Vector3 KeepOutside(Vector3 eye, Vector3 mouth)
    {
        Vector3 fromMouth = eye - mouth;
        if (fromMouth.sqrMagnitude < mouthClearance * mouthClearance)
        {
            if (fromMouth.sqrMagnitude < .0001f) fromMouth = -transform.forward;
            eye = mouth + fromMouth.normalized * mouthClearance;
        }
        Vector3 feet = transform.position, top = headBone.position;
        Vector3 axis = top - feet;
        float along = Mathf.Clamp01(Vector3.Dot(eye - feet, axis) / Mathf.Max(.0001f, axis.sqrMagnitude));
        Vector3 closest = feet + axis * along;
        Vector3 away = Vector3.ProjectOnPlane(eye - closest, Vector3.up);
        if (away.sqrMagnitude < bodyClearance * bodyClearance)
        {
            if (away.sqrMagnitude < .0001f) away = Vector3.ProjectOnPlane(player.position - feet, Vector3.up);
            if (away.sqrMagnitude < .0001f) away = transform.forward;
            eye += away.normalized * (bodyClearance - away.magnitude);
        }
        return eye;
    }

    /// <summary>
    /// Seen = eyes open, some part of the body in the camera view and not behind a wall, and that part can be made
    /// out: close enough without light (dimSightDistance), in the observation light (its full range, a slightly wider
    /// cone) or under a lamp that is on.
    /// </summary>
    public bool IsObserved()
    {
        if (playerEyesClosed || !playerCamera) return false;
        Vector3 cam = playerCamera.transform.position;
        if (sightPoints == null || sightPoints.Length == 0)
        {
            if (PointSeen(transform.position + Vector3.up * 1.2f, cam)) return true;
        }
        else foreach (var p in sightPoints) if (p && PointSeen(p.position, cam)) return true;
        foreach (var bone in boneSamples) if (bone && PointSeen(bone.position, cam)) return true;
        return false;
    }

    /// <summary>True when the player could see it right now, lit or not: eyes open, in view, not behind a wall.</summary>
    public bool InPlayerView()
    {
        if (playerEyesClosed || !playerCamera) return false;
        Vector3 cam = playerCamera.transform.position;
        if (sightPoints == null || sightPoints.Length == 0)
        {
            Vector3 centre = transform.position + Vector3.up * 1.2f;
            return InViewport(centre) && ClearLine(cam, centre);
        }
        foreach (var p in sightPoints) if (p && InViewport(p.position) && ClearLine(cam, p.position)) return true;
        return false;
    }

    bool InViewport(Vector3 p)
    {
        Vector3 vp = playerCamera.WorldToViewportPoint(p);
        return vp.z > 0f && vp.x >= -viewportMargin && vp.x <= 1f + viewportMargin && vp.y >= -viewportMargin && vp.y <= 1f + viewportMargin;
    }

    bool PointSeen(Vector3 p, Vector3 cam)
    {
        if (!InViewport(p) || !ClearLine(cam, p)) return false;
        if ((p - cam).sqrMagnitude <= dimSightDistance * dimSightDistance) return true;
        return LitByObservationLight(p) || LitBySceneLight(p);
    }

    bool LitBySceneLight(Vector3 p)
    {
        if (!sceneLightsReveal) return false;
        if (Time.unscaledTime >= nextLightScan)
        {
            sceneLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            nextLightScan = Time.unscaledTime + 1f;
        }
        foreach (var lamp in sceneLights)
        {
            if (!lamp || !lamp.enabled || !lamp.gameObject.activeInHierarchy || lamp.intensity <= 0.05f ||
                lamp == observationLight || lamp.type == LightType.Directional || lamp.transform.IsChildOf(transform) ||
                (player && lamp.transform.IsChildOf(player))) continue;
            Vector3 beam = p - lamp.transform.position;
            float range = lamp.range * sceneLightRangeFactor;
            if (beam.sqrMagnitude > range * range) continue;
            if (lamp.type == LightType.Spot && Vector3.Angle(lamp.transform.forward, beam) > lamp.spotAngle * 0.5f) continue;
            if (ClearLine(lamp.transform.position, p)) return true;
        }
        return false;
    }

    bool LitByObservationLight(Vector3 p)
    {
        if (!observationLight || !observationLight.enabled || !observationLight.gameObject.activeInHierarchy) return false;
        Vector3 beam = p - observationLight.transform.position;
        float range = observationLight.range * beamRangeFactor;
        if (beam.sqrMagnitude > range * range) return false;
        if (observationLight.type == LightType.Spot &&
            Vector3.Angle(observationLight.transform.forward, beam) > observationLight.spotAngle * 0.5f * beamConeScale)
            return false;
        return ClearLine(observationLight.transform.position, p);
    }

    bool ClearLine(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        if (delta.sqrMagnitude < 0.0001f) return true;
        bool previousBackfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            int count = Physics.RaycastNonAlloc(from, delta.normalized, sightHits, delta.magnitude, occluders, QueryTriggerInteraction.Ignore);
            if (count == sightHits.Length) return false;
            for (int i = 0; i < count; i++)
            {
                var hit = sightHits[i].transform;
                if (hit.IsChildOf(transform) || (player && hit.IsChildOf(player))) continue;
                return false;
            }
            return true;
        }
        finally
        {
            Physics.queriesHitBackfaces = previousBackfaces;
        }
    }

    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

    float HuntSpeedNow => huntSpeed * Mathf.Max(0.1f, speedMultiplier);

    /// <summary>
    /// Only while it moves unseen: the closer it gets the more it folds into the feral stalk, and it eases back to
    /// the calm one slowly when the player gets away. While observed the parameter is left alone, so the frozen pose
    /// keeps exactly the blend it was caught in.
    /// </summary>
    void UpdateMenace(float distanceToPlayer)
    {
        if (!hasMenace) return;
        float near = Mathf.Min(menaceNearDistance, menaceFarDistance - 0.01f);
        float target = 1f - Mathf.InverseLerp(near, menaceFarDistance, distanceToPlayer);
        target = target * target * (3f - 2f * target);
        float seconds = target > menace ? menaceRiseSeconds : menaceFallSeconds;
        menace = Mathf.MoveTowards(menace, target, Time.deltaTime / Mathf.Max(0.05f, seconds));
        animator.SetFloat(menaceHash, menace);
    }

    NavMeshQueryFilter AgentFilter => new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };

    /// <summary>
    /// Straight at the player when close. Farther away and with another hunter assigned, aim for the side of the
    /// player opposite that hunter so the two arrive from different directions.
    /// </summary>
    bool TryGetHuntDestination(float distanceToPlayer, out Vector3 destination)
    {
        destination = default;
        if (!NavMesh.SamplePosition(player.position, out var direct, 2f, AgentFilter)) return false;
        destination = direct.position;
        if (!flankAvoid || !flankAvoid.gameObject.activeInHierarchy || distanceToPlayer <= flankUntilDistance) return true;

        Vector3 away = Flat(player.position - flankAvoid.position);
        if (away.sqrMagnitude < 0.25f) return true;
        Vector3 flank = player.position + away.normalized * Mathf.Min(flankOffset, distanceToPlayer * 0.6f);
        if (NavMesh.SamplePosition(flank, out var side, 3f, AgentFilter) &&
            !NavMesh.Raycast(side.position, direct.position, out _, AgentFilter))
            destination = side.position;
        return true;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.matrix = Matrix4x4.TRS(transform.position, Quaternion.identity, new Vector3(1f, 0.01f, 1f));
        Gizmos.color = Color.red; Gizmos.DrawWireSphere(Vector3.zero, catchDistance);
        Gizmos.color = Color.yellow; Gizmos.DrawWireSphere(Vector3.zero, killStandDistance);
        Gizmos.matrix = Matrix4x4.identity;
    }
}
