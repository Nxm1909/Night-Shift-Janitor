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
    [SerializeField] private Light killFill;
    [SerializeField, Min(.01f)] private float blinkSeconds = .15f;
    private FlashlightHeldVisual _flashlight;
    private bool[] _lightStates;
    private bool _flashlightWasOn;
    private bool _active;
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

    private void Start()
    {
        if (brain == null) return;
        brain.onKill.AddListener(BeginKill);
        brain.onBlackout.AddListener(Blackout);
        brain.onFinished.AddListener(FinishKill);
        brain.gameObject.SetActive(false);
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
        if (agent == null || brain.animator == null || !NavMesh.SamplePosition(spawnAnchor.position, out var spawn, 3f, NavMesh.AllAreas))
        { reason = "Snatcher animator or navigation/spawn is unavailable."; return false; }
        var path = new NavMeshPath();
        if (!NavMesh.SamplePosition(player.transform.position, out var playerFloor, 2f, NavMesh.AllAreas) ||
            !NavMesh.CalculatePath(spawn.position, playerFloor.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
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
    }

    private void Update()
    {
        if (!_active) return;
        if (bootstrapper == null || !bootstrapper.IsGameplayActive || shift.CurrentPhase == ShiftPhase.ENDED ||
            (stress.CurrentLevel == StressLevel.Fainted && !brain.IsKilling)) { StopEncounter(); return; }
        bool paused = bootstrapper.IsGameplayPaused || Time.timeScale <= 0f;
        brain.SetPaused(paused);
        if (!_warning)
        {
            foreach (var light in hallwayLights) if (light != null && light.LightsOn) light.SetLights(false);
            brain.observationLight = _flashlight != null && inventory.ActiveHeldVisual != null &&
                _flashlight.transform.IsChildOf(inventory.ActiveHeldVisual.transform) ? _flashlight.BeamLight : null;
        }
        if (footsteps != null)
        {
            bool moving = !_warning && !paused && brain.IsHunting;
            if (moving && !footsteps.isPlaying) footsteps.Play();
            else if (!moving && footsteps.isPlaying) footsteps.Stop();
        }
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
        stress.SetStress(stress.MaximumStress, this);
    }

    private void StopEncounter()
    {
        if (killFill != null) killFill.enabled = false;
        if (!_active) return;
        _active = false;
        if (_warningRoutine != null) StopCoroutine(_warningRoutine);
        _warningRoutine = null;
        _warning = false;
        if (brain != null) { brain.ResetEncounter(); brain.gameObject.SetActive(false); }
        if (footsteps != null) footsteps.Stop();
        if (_lightStates != null)
            for (int i = 0; i < hallwayLights.Length; i++) if (hallwayLights[i] != null) hallwayLights[i].SetLights(_lightStates[i]);
        if (_flashlight != null) _flashlight.SetLit(_flashlightWasOn);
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
        brain.onBlackout.RemoveListener(Blackout);
        brain.onFinished.RemoveListener(FinishKill);
    }
}
