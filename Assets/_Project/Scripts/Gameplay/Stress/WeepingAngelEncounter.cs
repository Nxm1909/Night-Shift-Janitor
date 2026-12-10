using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Manual/cloud test owner; the supplied Snatcher brain owns observation and motion.</summary>
public sealed class WeepingAngelEncounter : MonoBehaviour
{
    [SerializeField] private WeepingAngelController brain;
    [SerializeField] private Transform spawnAnchor;
    [SerializeField] private PlayerController player;
    [SerializeField] private Camera playerCamera;
    [SerializeField] private InventorySystem inventory;
    [SerializeField] private DayBootstrapper bootstrapper;
    [SerializeField] private ShiftTimeManager shift;
    [SerializeField] private AbnormalEventDirector director;
    [SerializeField] private StressSystem stress;
    [SerializeField] private ScreenFader fader;
    [SerializeField] private LightSwitchInteract[] hallwayLights;
    [SerializeField] private AudioSource footsteps;
    [Tooltip("One isolated foot strike, played at the hunt animation's left/right contacts (phases 0 and 0.5).")]
    [SerializeField] private AudioClip footstepSfx;
    [SerializeField] private Light killFill;
    [SerializeField, Min(.01f)] private float blinkSeconds = .15f;
    [Tooltip("Power outage, before the breaker repair: unseen it creeps up to this distance from the player and waits.")]
    [SerializeField, Min(0f)] private float outageStalkDistance = 6f;
    [Header("Audio")]
    [Tooltip("High-pitched scream when it appears during the night hunt. Empty = The Thing's scream, pitched up.")]
    [SerializeField] private AudioClip spawnScream;
    [SerializeField, Range(0f, 1f)] private float spawnScreamVolume = 1f;
    [SerializeField, Range(1f, 3f)] private float fallbackScreamPitch = 1.75f;
    [Tooltip("Played when the bite lands. Empty = The Thing's kill sound.")]
    [SerializeField] private AudioClip killSfx;
    [SerializeField, Range(0f, 1f)] private float killSfxVolume = 1f;
    [Tooltip("Played during the kill grab cutscene before the bite.")]
    [SerializeField] private AudioClip killRoarSfx;
    [SerializeField, Range(0f, 1f)] private float killRoarVolume = 1f;
    [Header("Night Hunt")]
    [Tooltip("Hunting unseen this long without getting closer (a ledge, a dead end) makes it reappear elsewhere, out of sight.")]
    [SerializeField, Min(0.5f)] private float stuckRelocateSeconds = 3f;
    [SerializeField] private Vector2 relocateDistance = new(9f, 18f);
    private float _nextRelocateAttempt;
    private FlashlightHeldVisual _flashlight;
    private AudioSource _sfx;
    private AudioClip _fallbackScream;
    private AudioClip _fallbackKill;
    private bool _huntMode;
    private Component _powerOutageOwner;
    private bool _outageAwakened;
    private bool[] _lightStates;
    private bool _flashlightWasOn;
    private bool _active;
    private bool _trackingFootsteps;
    private int _lastFootstepHalfCycle;
    private bool _warning;
    private bool _ownsControls;
    private bool _playerWasEnabled;
    private bool _interactionWasEnabled;
    private bool _itemUseWasEnabled;
    private Vector3 _cameraLocalPosition;
    private Quaternion _cameraLocalRotation;
    private float _cameraNearClip;
    private PlayerInteraction _interaction;
    private PlayerItemUseController _itemUse;
    private Coroutine _warningRoutine;
    private bool _blackout;
    public bool IsActive => _active;
    public bool IsHuntActive => _active && _huntMode;
    public bool IsKilling => _active && brain != null && brain.IsKilling;
    /// <summary>False while it is watched (frozen): the dread drone holds still with it.</summary>
    public bool IsMoving => _active && brain != null && brain.IsMoving;
    public Transform Body => brain != null ? brain.transform : null;
    public int AgentTypeId => brain != null && brain.TryGetComponent(out NavMeshAgent agent) ? agent.agentTypeID : 0;

    private void Start()
    {
        if (brain == null) return;
        brain.onKill.AddListener(BeginKill);
        brain.onKill.AddListener(PlayKillRoarSfx);
        brain.onBite.AddListener(PlayKillSfx);
        brain.onBlackout.AddListener(Blackout);
        brain.onFinished.AddListener(FinishKill);
        brain.gameObject.SetActive(false);
    }

    /// <summary>Sounds borrowed from The Thing when this encounter has none of its own.</summary>
    public void SetFallbackAudio(AudioClip scream, AudioClip kill)
    {
        _fallbackScream = scream;
        _fallbackKill = kill;
    }

    /// <summary>
    /// Night-hunt spawn: no flashlight requirement, no hallway-light takeover and no warning blink.
    /// It appears at <paramref name="position"/> with a scream and starts stalking at once.
    /// </summary>
    public bool TrySpawnForHunt(Vector3 position, Transform otherHunter, out string reason, bool playSpawnScream = true)
    {
        reason = null;
        if (_active) { reason = "The Snatcher is already active."; return false; }
        if (!Application.isPlaying || brain == null || player == null || playerCamera == null || inventory == null ||
            stress == null || fader == null || bootstrapper == null || shift == null)
        { reason = "Required encounter scene references are missing."; return false; }
        if (stress.CurrentLevel == StressLevel.Fainted) { reason = "Player is already defeated."; return false; }
        var agent = brain.GetComponent<NavMeshAgent>();
        if (agent == null || brain.animator == null) { reason = "Snatcher animator or agent is missing."; return false; }
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        if (!NavMesh.SamplePosition(position, out var spawn, 4f, filter))
        { reason = "No Snatcher navigation near the spawn point."; return false; }

        Vector3 facing = Vector3.ProjectOnPlane(player.transform.position - spawn.position, Vector3.up);
        _huntMode = true;
        _lightStates = null;
        _flashlight = CurrentFlashlight();
        brain.player = player.transform;
        brain.playerCamera = playerCamera;
        brain.observationLight = _flashlight != null ? _flashlight.BeamLight : null;
        brain.flankAvoid = otherHunter;
        brain.speedMultiplier = 1f;
        brain.transform.SetPositionAndRotation(spawn.position,
            facing.sqrMagnitude > 0.01f ? Quaternion.LookRotation(facing) : brain.transform.rotation);
        brain.gameObject.SetActive(true);
        agent.enabled = true;
        if (!agent.Warp(spawn.position) || !agent.isOnNavMesh)
        {
            agent.enabled = false;
            brain.gameObject.SetActive(false);
            _huntMode = false;
            reason = "Could not place the Snatcher on navigation.";
            return false;
        }

        _active = true;
        _warning = false;
        brain.BeginEncounter();
        if (playSpawnScream) PlayScream();
        return true;
    }

    public bool TrySpawnForPowerOutage(Vector3 position, Component owner, out string reason)
    {
        if (owner == null) { reason = "Missing power outage owner."; return false; }
        if (!TrySpawnForHunt(position, null, out reason, playSpawnScream: true)) return false;
        _huntMode = false;
        _powerOutageOwner = owner;
        _outageAwakened = false;
        brain.BeginEncounter();             // stays stationary until the player first interacts with the electrical cabinet
        brain.SetPaused(true);
        brain.stalkDistance = outageStalkDistance;
        brain.holdCatch = true;
        return true;
    }

    public void BeginPowerOutageHunt(Component owner)
    {
        if (!_active || _powerOutageOwner != owner || _outageAwakened) return;
        _outageAwakened = true;
        brain.SetPaused(false);
        // From now on it may move, close in and bite (no reset, which would snap it to a new pose).
        brain.stalkDistance = 0f;
        brain.holdCatch = false;
    }

    public void EndPowerOutage(Component owner)
    {
        if (_powerOutageOwner == owner) StopEncounter();
    }

    public void SetSpeedMultiplier(float multiplier)
    {
        if (brain != null) brain.speedMultiplier = Mathf.Max(0.1f, multiplier);
    }

    /// <summary>While true it keeps hunting but cannot start a kill (the player is in a door animation).</summary>
    public void SetCatchHeld(bool held)
    {
        if (brain != null) brain.holdCatch = held;
    }

    /// <summary>
    /// Stuck on a ledge or a dead end while unseen: it reappears on floor that does reach the player, behind or
    /// beside them and never in view, like it simply found another way round.
    /// </summary>
    private void RelocateIfStuck()
    {
        if (brain.StuckSeconds < stuckRelocateSeconds || Time.time < _nextRelocateAttempt || brain.IsKilling) return;
        _nextRelocateAttempt = Time.time + 1f;
        var agent = brain.GetComponent<NavMeshAgent>();
        if (agent == null || !agent.enabled) return;
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        if (!NavMesh.SamplePosition(player.transform.position, out var playerFloor, 2f, filter)) return;

        var path = new NavMeshPath();
        Vector3 back = -Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up).normalized;
        if (back.sqrMagnitude < 0.01f) back = -player.transform.forward;
        float near = Mathf.Min(relocateDistance.x, relocateDistance.y);
        float far = Mathf.Max(relocateDistance.x, relocateDistance.y);
        for (int i = 0; i < 40; i++)
        {
            // Behind the player first, then anywhere around them.
            float angle = i < 20 ? Random.Range(-70f, 70f) : Random.Range(0f, 360f);
            Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * back;
            Vector3 point = playerFloor.position + direction * Random.Range(near, far);
            if (!NavMesh.SamplePosition(point, out var hit, 2.5f, filter) ||
                Mathf.Abs(hit.position.y - playerFloor.position.y) > 1.5f ||
                Vector3.ProjectOnPlane(hit.position - playerFloor.position, Vector3.up).sqrMagnitude < near * near * 0.6f ||
                InPlayerView(hit.position) ||
                !NavMesh.CalculatePath(hit.position, playerFloor.position, filter, path) ||
                path.status != NavMeshPathStatus.PathComplete)
                continue;

            Vector3 facing = Vector3.ProjectOnPlane(playerFloor.position - hit.position, Vector3.up);
            if (!agent.Warp(hit.position)) continue;
            if (facing.sqrMagnitude > 0.01f) brain.transform.rotation = Quaternion.LookRotation(facing);
            agent.ResetPath();
            return;
        }
    }

    public bool IsPointInPlayerView(Vector3 floorPoint) => InPlayerView(floorPoint);

    private bool InPlayerView(Vector3 floorPoint)
    {
        if (playerCamera == null) return false;
        Vector3 eye = playerCamera.transform.position;
        LayerMask occluders = brain != null ? brain.occluders : ~0;
        bool previousBackfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            for (float height = 0.4f; height <= 2.2f; height += 0.9f)
            {
                Vector3 point = floorPoint + Vector3.up * height;
                Vector3 viewport = playerCamera.WorldToViewportPoint(point);
                if (viewport.z <= 0f || viewport.x < -0.05f || viewport.x > 1.05f || viewport.y < -0.05f || viewport.y > 1.05f)
                    continue;
                if (!IsOccluded(eye, point, occluders)) return true;
            }
        }
        finally
        {
            Physics.queriesHitBackfaces = previousBackfaces;
        }
        return false;
    }

    private bool IsOccluded(Vector3 from, Vector3 to, LayerMask occluders)
    {
        Vector3 delta = to - from;
        float dist = delta.magnitude;
        if (dist < 0.0001f) return false;
        foreach (var hit in Physics.RaycastAll(from, delta / dist, dist, occluders, QueryTriggerInteraction.Ignore))
        {
            Transform hitTransform = hit.transform;
            if ((player != null && hitTransform.IsChildOf(player.transform)) ||
                (brain != null && hitTransform.IsChildOf(brain.transform)))
                continue;
            return true;
        }
        return false;
    }

    /// <summary>Ends a night-hunt Snatcher (escape, capture by The Thing, shift reset). Manual tests are left alone.</summary>
    public void StopHunt()
    {
        if (_huntMode) StopEncounter();
    }

    private FlashlightHeldVisual CurrentFlashlight() => inventory != null && inventory.ActiveHeldVisual != null
        ? inventory.ActiveHeldVisual.GetComponentInChildren<FlashlightHeldVisual>(true) : null;

    private AudioSource Sfx
    {
        get
        {
            if (_sfx != null) return _sfx;
            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _sfx.spatialBlend = 0f;
            _sfx.priority = 8;
            return _sfx;
        }
    }

    private void PlayScream()
    {
        AudioClip clip = spawnScream != null ? spawnScream : _fallbackScream;
        if (clip == null) return;
        // One-shots share the source pitch; the scream is the only sound this source plays before the kill.
        Sfx.pitch = spawnScream != null ? 1f : fallbackScreamPitch;
        Sfx.PlayOneShot(clip, spawnScreamVolume);
    }

    private void PlayKillRoarSfx()
    {
        if (killRoarSfx == null) return;
        Sfx.pitch = 1f;
        Sfx.PlayOneShot(killRoarSfx, killRoarVolume);
    }

    private void PlayKillSfx()
    {
        AudioClip clip = killSfx != null ? killSfx : _fallbackKill;
        if (clip == null) return;
        Sfx.pitch = 1f;
        Sfx.PlayOneShot(clip, killSfxVolume);
    }

    [ContextMenu("Start Weeping Angel Test")]
    private void StartTest()
    {
        if (!Application.isPlaying) { Debug.LogWarning("[Weeping Angel] Enter gameplay first.", this); return; }
        if (!SetCloudActive(true, out string reason)) Debug.LogWarning("[Weeping Angel] " + reason, this);
    }

    [ContextMenu("Stop / Reset Weeping Angel Test")]
    public void StopTest() => StopEncounter();

    public bool SetCloudActive(bool active, out string reason)
    {
        reason = null;
        if (!active) { StopEncounter(); return true; }
        if (_active) return true;
        if (!Application.isPlaying || bootstrapper == null || !bootstrapper.IsGameplayActive ||
            bootstrapper.IsGameplayPaused || shift == null || shift.CurrentPhase != ShiftPhase.IN_PROGRESS)
        { reason = "Enter an active shift before starting this manual test."; return false; }
        if (brain == null || spawnAnchor == null || player == null || playerCamera == null ||
            inventory == null || director == null || stress == null || fader == null || hallwayLights == null || hallwayLights.Length != 6)
        { reason = "Required encounter scene references are missing."; return false; }
        if (stress.CurrentLevel == StressLevel.Fainted)
        { reason = "Player is already defeated."; return false; }
        foreach (var smilly in FindObjectsByType<SmillyChaseEncounter>(FindObjectsSortMode.None))
            if (smilly.IsActive) { reason = "Smilly is already active."; return false; }
        foreach (var marce in FindObjectsByType<MarceLittleGame>(FindObjectsSortMode.None))
            if (marce.IsCloudAbnormalActive) { reason = "Marce is already active."; return false; }
        _flashlight = inventory.ActiveHeldVisual != null
            ? inventory.ActiveHeldVisual.GetComponentInChildren<FlashlightHeldVisual>(true) : null;
        var agent = brain.GetComponent<NavMeshAgent>();
        if (_flashlight == null || _flashlight.BeamLight == null)
        { reason = "Equip the flashlight first."; return false; }
        if (agent == null || brain.animator == null)
        { reason = "Snatcher animator or navigation/spawn is unavailable."; return false; }
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        if (!NavMesh.SamplePosition(spawnAnchor.position, out var spawn, 3f, filter))
        { reason = "Snatcher animator or navigation/spawn is unavailable."; return false; }
        var path = new NavMeshPath();
        if (!NavMesh.SamplePosition(player.transform.position, out var playerFloor, 2f, filter) ||
            !NavMesh.CalculatePath(spawn.position, playerFloor.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
        { reason = "No complete navigation path to the player."; return false; }
        if (!director.TryReserveExternalEncounter(this, out reason)) return false;
        _lightStates = new bool[hallwayLights.Length];
        for (int i = 0; i < hallwayLights.Length; i++)
        {
            if (hallwayLights[i] == null) { director.ReleaseExternalEncounter(this); reason = "A hallway switch is missing."; return false; }
            _lightStates[i] = hallwayLights[i].LightsOn;
        }
        _flashlightWasOn = _flashlight.IsOn;
        _cameraLocalPosition = playerCamera.transform.localPosition;
        _cameraLocalRotation = playerCamera.transform.localRotation;
        brain.player = player.transform;
        brain.playerCamera = playerCamera;
        brain.observationLight = _flashlight.BeamLight;
        brain.transform.SetPositionAndRotation(spawn.position, spawnAnchor.rotation);
        _active = true;
        _warning = true;
        _warningRoutine = StartCoroutine(WarnAndActivate());
        return true;
    }

    private IEnumerator WarnAndActivate()
    {
        for (int i = 0; i < 8; i++)
        {
            if (_flashlight == null) { StopEncounter(); yield break; }
            _flashlight.SetLit(i % 2 == 1);
            yield return new WaitForSeconds(blinkSeconds);
        }
        foreach (var light in hallwayLights) light.SetLights(false);
        _flashlight.SetLit(true);
        brain.gameObject.SetActive(true);
        var agent = brain.GetComponent<NavMeshAgent>();
        agent.enabled = true;
        if (!agent.Warp(brain.transform.position) || !agent.isOnNavMesh)
        { Debug.LogWarning("[Weeping Angel] Could not place actor on navigation.", this); StopEncounter(); yield break; }
        brain.BeginEncounter();
        _warning = false;
        _warningRoutine = null;
        PlayScream();
    }

    private void Update()
    {
        if (!_active) return;
        if (bootstrapper == null || !bootstrapper.IsGameplayActive || shift.CurrentPhase == ShiftPhase.ENDED ||
            (stress.CurrentLevel == StressLevel.Fainted && !brain.IsKilling)) { StopEncounter(); return; }
        bool paused = bootstrapper.IsGameplayPaused || Time.timeScale <= 0f;
        if (_powerOutageOwner != null)
        {
            // Before the player first touches the electrical cabinet, Snatcher stays stationary at its spawn.
            brain.SetPaused(paused || !_outageAwakened);
            brain.stalkDistance = _outageAwakened ? 0f : outageStalkDistance;
            if (!_outageAwakened) brain.holdCatch = true;
            _flashlight = CurrentFlashlight();
            brain.observationLight = _flashlight != null ? _flashlight.BeamLight : null;
            return;
        }
        brain.SetPaused(paused);
        if (_huntMode)
        {
            // The player may equip or drop the flashlight at any time during the hunt.
            _flashlight = CurrentFlashlight();
            brain.observationLight = _flashlight != null ? _flashlight.BeamLight : null;
            if (!paused) RelocateIfStuck();
        }
        else if (!_warning)
        {
            foreach (var light in hallwayLights) if (light != null && light.LightsOn) light.SetLights(false);
            brain.observationLight = _flashlight != null && inventory.ActiveHeldVisual != null &&
                _flashlight.transform.IsChildOf(inventory.ActiveHeldVisual.transform) ? _flashlight.BeamLight : null;
        }
    }

    private void LateUpdate()
    {
        if(footsteps==null)return;
        var animator=brain!=null?brain.animator:null;
        bool moving=_active&&!_warning&&brain!=null&&brain.IsMoving&&animator!=null&&
            Time.timeScale>0f&&!AudioListener.pause;
        if(!moving||!animator.isActiveAndEnabled||footstepSfx==null)
        {
            if(footsteps.isPlaying)footsteps.Stop();
            _trackingFootsteps=false;
            return;
        }
        var state=animator.GetCurrentAnimatorStateInfo(0);
        if(!state.IsName(brain.huntState))
        {
            if(footsteps.isPlaying)footsteps.Stop();
            _trackingFootsteps=false;
            return;
        }
        // Both hunt blend clips share foot contacts at 0 and 0.5. Animator time
        // already includes its speed / rage multiplier and freezes when observed.
        int halfCycle=Mathf.FloorToInt(state.normalizedTime*2f);
        bool strike=_trackingFootsteps&&halfCycle>_lastFootstepHalfCycle;
        _lastFootstepHalfCycle=halfCycle;
        _trackingFootsteps=true;
        if(!strike)return;
        footsteps.loop=false;
        footsteps.clip=footstepSfx;
        footsteps.pitch=1f;
        footsteps.Play();
    }

    private void BeginKill()
    {
        if (killFill != null) killFill.enabled = true;
        else Debug.LogWarning("[Weeping Angel] Kill fill light is missing.", this);
        _ownsControls = true;
        _cameraLocalPosition = playerCamera.transform.localPosition;
        _cameraLocalRotation = playerCamera.transform.localRotation;
        _cameraNearClip = playerCamera.nearClipPlane;
        playerCamera.nearClipPlane = Mathf.Min(_cameraNearClip, .05f);
        _playerWasEnabled = player.enabled;
        _interaction = player.GetComponent<PlayerInteraction>();
        _itemUse = player.GetComponent<PlayerItemUseController>();
        _interactionWasEnabled = _interaction != null && _interaction.enabled;
        _itemUseWasEnabled = _itemUse != null && _itemUse.enabled;
        _interaction?.CancelCurrentInteraction();
        player.enabled = false;
        if (_interaction != null) _interaction.enabled = false;
        if (_itemUse != null) _itemUse.enabled = false;
        if (footsteps != null) footsteps.Stop();
        _trackingFootsteps = false;
    }

    private void Blackout()
    {
        _blackout = true;
        fader.gameObject.SetActive(true);
        fader.SetImmediate(1f);
    }

    private void FinishKill()
    {
        StopEncounter();
        // The Thing locks stress increases while it chases; SetStress was silently refused then and the player
        // survived the bite.
        if (!stress.ForceStress(stress.MaximumStress, this) && stress.CurrentLevel != StressLevel.Fainted)
            Debug.LogWarning("[Weeping Angel] The kill could not raise stress to the maximum.", this);
    }

    private void StopEncounter()
    {
        if (killFill != null) killFill.enabled = false;
        if (!_active) return;
        _active = false;
        if (_warningRoutine != null) StopCoroutine(_warningRoutine);
        _warningRoutine = null;
        _warning = false;
        if (brain != null)
        {
            brain.ResetEncounter();
            brain.flankAvoid = null;
            brain.speedMultiplier = 1f;
            brain.gameObject.SetActive(false);
        }
        if (footsteps != null) footsteps.Stop();
        _trackingFootsteps = false;
        if (_lightStates != null)
            for (int i = 0; i < hallwayLights.Length; i++) if (hallwayLights[i] != null) hallwayLights[i].SetLights(_lightStates[i]);
        if (_flashlight != null && !_huntMode && _powerOutageOwner == null) _flashlight.SetLit(_flashlightWasOn);
        _lightStates = null;
        _huntMode = false;
        _powerOutageOwner = null;
        _outageAwakened = false;
        if (_ownsControls)
        {
            playerCamera.transform.localPosition = _cameraLocalPosition;
            playerCamera.transform.localRotation = _cameraLocalRotation;
            playerCamera.nearClipPlane = _cameraNearClip;
            bool alive = stress != null && stress.CurrentLevel != StressLevel.Fainted && bootstrapper != null && bootstrapper.IsGameplayActive;
            player.enabled = _playerWasEnabled && alive;
            if (_interaction != null) _interaction.enabled = _interactionWasEnabled && alive;
            if (_itemUse != null) _itemUse.enabled = _itemUseWasEnabled && alive;
            _ownsControls = false;
        }
        if (_blackout && fader != null) { fader.SetImmediate(0f); fader.gameObject.SetActive(false); _blackout = false; }
        director?.ReleaseExternalEncounter(this);
    }

    private void OnDisable() => StopEncounter();
    private void OnDestroy()
    {
        if (brain == null) return;
        brain.onKill.RemoveListener(BeginKill);
        brain.onKill.RemoveListener(PlayKillRoarSfx);
        brain.onBite.RemoveListener(PlayKillSfx);
        brain.onBlackout.RemoveListener(Blackout);
        brain.onFinished.RemoveListener(FinishKill);
    }
}
