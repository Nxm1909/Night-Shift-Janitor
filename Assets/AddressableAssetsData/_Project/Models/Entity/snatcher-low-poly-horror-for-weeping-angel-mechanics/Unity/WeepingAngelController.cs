// Weeping-Angel brain for the Snatcher. Moves ONLY while not observed; when observed it is frozen
// in a pose chosen by distance (escalating, never the same twice). Works with the
// Snatcher_WeepingAngel.controller produced by SnatcherAnimJsonImporter (state names = clip names).
using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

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
    [Range(0f, 0.3f)] public float viewportMargin = 0.08f;
    [Tooltip("Drive from your blink / eyes-closed / lights-out system.")]
    public bool playerEyesClosed;
    public Light observationLight;
    public UnityEvent onFinished = new UnityEvent();
    public bool IsKilling => state == State.Killing;
    public bool IsHunting => state == State.Hunting;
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

    public void ResetEncounter()
    {
        StopAllCoroutines();
        encounterEnabled = false;
        paused = false;
        awake = false;
        lastPose = -1;
        headDelta = Quaternion.identity;
        state = State.Dormant;
        if (!agent) agent = GetComponent<NavMeshAgent>();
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
    public float killDistance = 1.0f;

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
    [Tooltip("Fade to black this long after the bite lands.")]
    public float blackoutDelay = 0.04f;

    [Header("Head snap toward player on each freeze")]
    [Range(0f, 1f)] public float headLookWeight = 0.85f;
    public float headMaxAngle = 75f;

    [Header("Events (audio stingers, light flicker, camera shake)")]
    public UnityEvent onFirstSeen, onRepositioned, onStartHunting, onKill, onGrab, onLift, onHeadTilt, onHeadReturn, onBite, onBlackout;

    enum State { Dormant, Frozen, Hunting, Killing }
    State state = State.Dormant;
    NavMeshAgent agent;
    bool awake;
    int lastPose = -1;
    Quaternion headDelta = Quaternion.identity;
    Plane[] planes = new Plane[6];

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        if (!animator) animator = GetComponentInChildren<Animator>();
        if (!animator) { Debug.LogError("[Weeping Angel] Animator is required.", this); enabled = false; return; }
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.applyRootMotion = false;
        agent.speed = huntSpeed; agent.acceleration = 999f; agent.angularSpeed = 2000f;
        agent.updateRotation = false; agent.autoBraking = false;
        FreezeOn(dormantState);
        state = State.Dormant;
    }

    void Update()
    {
        if (!encounterEnabled || paused || Time.timeScale <= 0f || state == State.Killing || !player || !agent.enabled || !agent.isOnNavMesh) return;
        bool seen = IsObserved();
        float dist = Vector3.Distance(Flat(transform.position), Flat(player.position));

        if (seen)
        {
            if (state == State.Dormant && !awake) { awake = true; onFirstSeen.Invoke(); }
            if (state == State.Hunting)
            {
                agent.isStopped = true; agent.velocity = Vector3.zero;
                FacePlayer();
                int p = PickPose(dist);
                FreezeOn(poseStates[p]);
                lastPose = p;
                state = State.Frozen;
                onRepositioned.Invoke();
            }
            return;
        }

        if (!awake) return;
        if (state != State.Hunting)
        {
            state = State.Hunting;
            headDelta = Quaternion.identity;
            animator.speed = 1f;
            animator.Play(huntState, 0, Random.value);
            agent.isStopped = false;
            onStartHunting.Invoke();
        }
        if (!NavMesh.SamplePosition(player.position, out var destination, 2f, NavMesh.AllAreas) ||
            !agent.SetDestination(destination.position)) { agent.isStopped = true; return; }
        Vector3 v = agent.velocity; v.y = 0;
        if (v.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(v);
        if (dist <= killDistance && ClearLine(playerCamera.transform.position, transform.position + Vector3.up)) StartCoroutine(Kill());
    }

    void LateUpdate()
    {
        if (state == State.Frozen && headBone) headBone.rotation = headDelta * headBone.rotation;
    }

    void FreezeOn(string st)
    {
        animator.speed = 1f;
        animator.Play(st, 0, 0f);
        animator.Update(0f);          // pose is applied THIS frame -> the player never sees a blend
        animator.speed = 0f;
        ComputeHeadSnap();
    }

    int PickPose(float d)
    {
        int i = 0;
        for (int k = 0; k < bandMax.Length && k < poseStates.Length; k++) if (d <= bandMax[k]) i = k;
        if (i == lastPose) i = (i > 0 && Random.value < 0.5f) ? i - 1 : Mathf.Min(i + 1, poseStates.Length - 1);
        return i;
    }

    void ComputeHeadSnap()
    {
        headDelta = Quaternion.identity;
        if (!headBone || !playerCamera) return;
        Vector3 f = headBone.TransformDirection(headForwardLocal);
        Vector3 to = (playerCamera.transform.position - headBone.position).normalized;
        Quaternion d = Quaternion.FromToRotation(f, to);
        d.ToAngleAxis(out float ang, out Vector3 axis);
        if (ang > 180f) ang -= 360f;
        ang = Mathf.Clamp(ang, -headMaxAngle, headMaxAngle) * headLookWeight;
        headDelta = Quaternion.AngleAxis(ang, axis);
    }

    void FacePlayer()
    {
        Vector3 to = player.position - transform.position; to.y = 0;
        if (to.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(to);
    }

    IEnumerator Kill()
    {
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
            t += Time.deltaTime;
            if (!grabbed && t >= grabTime) { grabbed = true; onGrab.Invoke(); }
            if (!lifted && t >= liftTime) { lifted = true; onLift.Invoke(); }
            if (!tilted && t >= tiltTime) { tilted = true; onHeadTilt.Invoke(); }
            if (!back && t >= untiltTime) { back = true; onHeadReturn.Invoke(); }
            if (!bitten && t >= biteTime) { bitten = true; onBite.Invoke(); }
            if (!dark && t >= biteTime + blackoutDelay) { dark = true; onBlackout.Invoke(); }
            if (cam && headBone)
            {
                if (grabbed && leftHand && rightHand)   // neck in its hands: the player's eye rides with the grip (lifted up)
                {
                    Vector3 neck = (leftHand.position + rightHand.position) * 0.5f;
                    Vector3 eye = neck + Vector3.up * eyeAboveNeck + transform.forward * eyeBehindNeck;
                    cam.position = Vector3.Lerp(cam.position, eye, 30f * Time.deltaTime);
                }
                Vector3 mouth = headBone.TransformPoint(mouthLocal);   // stare into the mouth, never at the skull
                var look = Quaternion.LookRotation(mouth - cam.position);
                cam.rotation = Quaternion.Slerp(cam.rotation, look, 25f * Time.deltaTime);
            }
            yield return null;
        }
        onFinished.Invoke();
    }

    public bool IsObserved()
    {
        if (playerEyesClosed || PlayerBlinkInput.EyesClosed || !playerCamera || !observationLight || !observationLight.enabled || !observationLight.gameObject.activeInHierarchy) return false;
        GeometryUtility.CalculateFrustumPlanes(playerCamera, planes);
        Vector3 cam = playerCamera.transform.position;
        if (sightPoints == null || sightPoints.Length == 0) return PointSeen(transform.position + Vector3.up * 1.2f, cam);
        foreach (var p in sightPoints) if (p && PointSeen(p.position, cam)) return true;
        return false;
    }

    bool PointSeen(Vector3 p, Vector3 cam)
    {
        Vector3 vp = playerCamera.WorldToViewportPoint(p);
        if (vp.z <= 0f || vp.x < -viewportMargin || vp.x > 1f + viewportMargin || vp.y < -viewportMargin || vp.y > 1f + viewportMargin) return false;
        Vector3 beam = p - observationLight.transform.position;
        if (beam.sqrMagnitude > observationLight.range * observationLight.range * 0.81f ||
            Vector3.Angle(observationLight.transform.forward, beam) > observationLight.spotAngle * 0.5f) return false;
        return ClearLine(cam, p) && ClearLine(observationLight.transform.position, p);
    }

    bool ClearLine(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        if (delta.sqrMagnitude < 0.0001f) return true;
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

    static Vector3 Flat(Vector3 v) { v.y = 0; return v; }
}
