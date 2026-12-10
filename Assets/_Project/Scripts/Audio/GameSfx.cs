using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.Audio
{
    public enum SfxId
    {
        ItemPickup, ToolPickup, ItemDrop, HotbarSwitch, TrashDeposit, ToolRack, CartGrab,
        NotebookOpen, ShiftSign, TaskChecked, TasksComplete,
        MoneyGain, ShopPurchase, ShopBell,
        ElevatorDoorsOpen, ElevatorDoorsClose,
        PowerCut, PowerRestore, BreakerPanelOpen, LightsDie,
        StressSting, FaintCollapse,
        NotePickup, NoteFlip, SigilSuccess, SigilFail,
        PlayerJump, PlayerLand, PlayerExhausted,
        DoorOpen, ItemEquip, ItemStow, NpcMurmur, ShopSelect, LockedDoor
    }

    /// <summary>
    /// The game's small sounds that have no AudioSource of their own: item handling, the shift notebook and tasks,
    /// money, elevator doors, the building power, stress, jumps and landings. Gameplay code calls
    /// <see cref="Play"/> / <see cref="PlayAt"/>; the events the game already raises (missions, money,
    /// shop, elevator doors, stress, cart, breaker) are listened to here. One instance in the gameplay scene.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameSfx : MonoBehaviour
    {
        [Serializable]
        public sealed class Entry
        {
            public SfxId id;
            public AudioClip[] clips = Array.Empty<AudioClip>();
            [Range(0f, 1f)] public float volume = .8f;
            [Tooltip("Random pitch spread around 1, so repeats do not sound identical.")]
            [Range(0f, .2f)] public float pitchJitter = .04f;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();
        [Header("Positioned sounds")]
        [SerializeField, Min(.1f)] private float minDistance = 1.5f;
        [SerializeField, Min(1f)] private float maxDistance = 18f;
        [Tooltip("Ignore event sounds for this long after the scene starts or a save is restored (state, not action).")]
        [SerializeField, Min(0f)] private float settleSeconds = 2.5f;
        [Header("Breathing (stamina)")]
        [Tooltip("Tired mouth breathing, looped: fades in once stamina drops below tiredBelow, louder as it runs out.")]
        [SerializeField] private AudioClip tiredBreathLoop;
        [Tooltip("Hard panting, looped: from the moment stamina is gone until it has recovered to tiredBelow.")]
        [SerializeField] private AudioClip exhaustedBreathLoop;
        [SerializeField, Range(0.05f, 0.9f)] private float tiredBelow = 0.3f;
        [SerializeField, Range(0f, 1f)] private float tiredBreathVolume = 0.45f;
        [SerializeField, Range(0f, 1f)] private float exhaustedBreathVolume = 0.7f;
        [SerializeField, Min(0.05f)] private float breathFadeSeconds = 0.8f;

        private static GameSfx _instance;
        private readonly Dictionary<SfxId, Entry> _map = new Dictionary<SfxId, Entry>();
        private readonly Dictionary<SfxId, int> _lastClip = new Dictionary<SfxId, int>();
        private AudioSource _flat, _flatUnpaused, _voice, _tiredBreath, _exhaustedBreath;
        private bool _panting;
        private readonly List<AudioSource> _spatial = new List<AudioSource>();
        private float _settledAt;

        private MissionSystem _mission;
        private StressSystem _stress;
        private PlayerMovement _movement;
        private PlayerController _player;
        private readonly HashSet<MissionObjectiveDefinition> _completed = new HashSet<MissionObjectiveDefinition>();
        private readonly List<(ElevatorDoorController door, Action opened, Action closing)> _doors = new();
        private bool _powerWasCut, _wasGrounded = true;
        private float _fallSpeed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _instance = null;

        public static void Play(SfxId id, float volumeScale = 1f, bool ignorePause = false)
        {
            if (_instance == null || !_instance.TryPick(id, out AudioClip clip, out Entry entry)) return;
            AudioSource source = ignorePause ? _instance._flatUnpaused : _instance._flat;
            source.pitch = 1f + UnityEngine.Random.Range(-entry.pitchJitter, entry.pitchJitter);
            source.PlayOneShot(clip, entry.volume * volumeScale);
        }

        public static void PlayAt(SfxId id, Vector3 position, float volumeScale = 1f)
        {
            if (_instance == null || !_instance.TryPick(id, out AudioClip clip, out Entry entry)) return;
            AudioSource source = _instance.FreeSpatialSource();
            source.transform.position = position;
            source.pitch = 1f + UnityEngine.Random.Range(-entry.pitchJitter, entry.pitchJitter);
            source.PlayOneShot(clip, entry.volume * volumeScale);
        }

        public static void PlayPickup(AudioClip clip, Vector3 position, float volumeScale = 1f)
        {
            if (_instance == null || clip == null) return;
            AudioSource source = _instance.FreeSpatialSource();
            source.transform.position = position;
            source.pitch = 1f;
            source.PlayOneShot(clip, .65f * volumeScale);
        }

        /// <summary>One mumbled syllable of an NPC talking (NpcMurmur clips), at the speaker's pitch.</summary>
        public static void PlayVoiceSyllable(float pitch)
        {
            if (_instance == null || !_instance.TryPick(SfxId.NpcMurmur, out AudioClip clip, out Entry entry)) return;
            // Its own source: changing the pitch here must not bend other sounds that are still playing.
            _instance._voice.pitch = pitch * (1f + UnityEngine.Random.Range(-entry.pitchJitter, entry.pitchJitter));
            _instance._voice.PlayOneShot(clip, entry.volume);
        }

        private bool Settled => Time.time >= _settledAt;

        private void Awake()
        {
            _instance = this;
            foreach (Entry entry in entries)
                if (entry != null && entry.clips != null && entry.clips.Length > 0) _map[entry.id] = entry;
            _flat = NewSource("Sfx 2D", false);
            _flatUnpaused = NewSource("Sfx 2D (menus)", true);
            _voice = NewSource("NPC voice", true);
            AudioVolumes.Route(_voice, AudioCategory.Voice);
            _tiredBreath = NewLoop("Breathing (tired)", tiredBreathLoop);
            _exhaustedBreath = NewLoop("Breathing (exhausted)", exhaustedBreathLoop);
            _settledAt = Time.time + settleSeconds;
        }

        private AudioSource NewSource(string sourceName, bool ignorePause)
        {
            var go = new GameObject(sourceName);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = ignorePause;
            return source;
        }

        private AudioSource NewLoop(string sourceName, AudioClip clip)
        {
            AudioSource source = NewSource(sourceName, false);
            source.clip = clip;
            source.loop = true;
            source.volume = 0f;
            return source;
        }

        private AudioSource FreeSpatialSource()
        {
            foreach (AudioSource source in _spatial)
                if (!source.isPlaying) return source;
            if (_spatial.Count >= 10) return _spatial[0];
            AudioSource created = NewSource("Sfx 3D", false);
            created.spatialBlend = 1f;
            created.rolloffMode = AudioRolloffMode.Linear;
            created.minDistance = minDistance;
            created.maxDistance = maxDistance;
            created.dopplerLevel = 0f;
            _spatial.Add(created);
            return created;
        }

        private bool TryPick(SfxId id, out AudioClip clip, out Entry entry)
        {
            clip = null;
            if (!_map.TryGetValue(id, out entry)) return false;
            int count = entry.clips.Length;
            int index = count == 1 ? 0 : UnityEngine.Random.Range(0, count);
            // Never the same variation twice in a row.
            if (count > 1 && _lastClip.TryGetValue(id, out int last) && index == last) index = (index + 1) % count;
            _lastClip[id] = index;
            clip = entry.clips[index];
            return clip != null;
        }

        private void Start()
        {
            _mission = NightShiftJanitor.Core.SceneLookup.Find<MissionSystem>();
            if (_mission != null)
            {
                _mission.OnObjectiveUpdated += OnObjectiveUpdated;
                _mission.AllObjectivesCompleted += OnAllObjectivesCompleted;
                _mission.MissionAccepted += OnMissionAccepted;
                _mission.StateRestored += RememberCompletedObjectives;
                RememberCompletedObjectives();
            }
            _stress = NightShiftJanitor.Core.SceneLookup.Find<StressSystem>();
            if (_stress != null)
            {
                _stress.StressLevelChanged += OnStressLevelChanged;
                _stress.Fainted += OnFainted;
            }
            EconomySystem.OnMoneyAdded += OnMoneyAdded;
            EconomySystem.OnMoneySubtracted += OnMoneySubtracted;
            ShopStation.OnShopOpened += OnShopOpened;
            PushableCart.PushingStateChanged += OnCartPushing;
            foreach (ElevatorDoorController door in FindObjectsByType<ElevatorDoorController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                ElevatorDoorController captured = door;
                Action opened = () => { if (Settled) PlayAt(SfxId.ElevatorDoorsOpen, captured.transform.position); };
                Action closing = () => PlayAt(SfxId.ElevatorDoorsClose, captured.transform.position);
                door.DoorOpening += opened;   // with the doors, not after they have finished opening
                door.DoorClosing += closing;
                _doors.Add((door, opened, closing));
            }
            _player = NightShiftJanitor.Core.SceneLookup.Find<PlayerController>();
            _movement = _player != null ? _player.GetComponent<PlayerMovement>() : null;
            _powerWasCut = LightSwitchInteract.AnyBreakerCut;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (_mission != null)
            {
                _mission.OnObjectiveUpdated -= OnObjectiveUpdated;
                _mission.AllObjectivesCompleted -= OnAllObjectivesCompleted;
                _mission.MissionAccepted -= OnMissionAccepted;
                _mission.StateRestored -= RememberCompletedObjectives;
            }
            if (_stress != null)
            {
                _stress.StressLevelChanged -= OnStressLevelChanged;
                _stress.Fainted -= OnFainted;
            }
            EconomySystem.OnMoneyAdded -= OnMoneyAdded;
            EconomySystem.OnMoneySubtracted -= OnMoneySubtracted;
            ShopStation.OnShopOpened -= OnShopOpened;
            PushableCart.PushingStateChanged -= OnCartPushing;
            foreach (var (door, opened, closing) in _doors)
                if (door != null) { door.DoorOpening -= opened; door.DoorClosing -= closing; }
            _doors.Clear();
        }

        private void RememberCompletedObjectives()
        {
            _completed.Clear();
            if (_mission == null) return;
            foreach (MissionObjectiveState state in _mission.ObjectiveStates)
                if (state.IsCompleted) _completed.Add(state.Defintion);
            _settledAt = Mathf.Max(_settledAt, Time.time + .5f);
        }

        private void OnObjectiveUpdated(MissionObjectiveState state)
        {
            if (state == null || state.Defintion == null) return;
            if (!state.IsCompleted) { _completed.Remove(state.Defintion); return; }
            if (_completed.Add(state.Defintion) && Settled) Play(SfxId.TaskChecked);
        }

        private void OnAllObjectivesCompleted()
        {
            if (Settled) Invoke(nameof(PlayTasksComplete), .7f);   // after the last tick
        }

        private void PlayTasksComplete() => Play(SfxId.TasksComplete);

        private void OnMissionAccepted()
        {
            RememberCompletedObjectives();
            Play(SfxId.ShiftSign, ignorePause: true);
        }

        private void OnMoneyAdded(int amount, string reason) { if (Settled && amount > 0) Play(SfxId.MoneyGain, ignorePause: true); }
        private void OnMoneySubtracted(int amount, string reason) { if (Settled && amount > 0) Play(SfxId.ShopPurchase, ignorePause: true); }
        private void OnShopOpened(ShopStation station) { if (station != null) PlayAt(SfxId.ShopBell, station.transform.position); }
        private void OnCartPushing(bool pushing) { if (pushing && Settled) Play(SfxId.CartGrab, .7f); }

        private void OnStressLevelChanged(StressChange change)
        {
            if (!Settled || change.Level == StressLevel.Fainted) return;
            if (change.Transition.CurrentLevel > change.Transition.PreviousLevel) Play(SfxId.StressSting);
        }

        private void OnFainted(StressChange change) => Play(SfxId.FaintCollapse);

        private void Update()
        {
            bool cut = LightSwitchInteract.AnyBreakerCut;
            if (cut != _powerWasCut)
            {
                _powerWasCut = cut;
                bool snatcherCut = cut && SnatcherPowerOutage.Active?.HasPowerCut == true;
                if (Settled || snatcherCut) Play(cut ? SfxId.PowerCut : SfxId.PowerRestore);
            }
            TrackPlayerBody();
        }

        /// <summary>Jumps, landings and running out of breath, from the movement state.</summary>
        private void TrackPlayerBody()
        {
            if (_movement == null || _player == null || Time.timeScale <= 0f) return;
            bool controlled = _player.isActiveAndEnabled && !_player.HasScriptedControls;
            bool grounded = _movement.IsGrounded;
            float vertical = _movement.CurrentVelocity.y;
            if (!grounded) _fallSpeed = Mathf.Min(_fallSpeed, vertical);
            if (controlled && Settled)
            {
                if (!_wasGrounded && grounded && _fallSpeed < -4f) Play(SfxId.PlayerLand, Mathf.InverseLerp(-4f, -12f, _fallSpeed) * .5f + .5f);
            }
            if (grounded) _fallSpeed = 0f;
            _wasGrounded = grounded;

            UpdateBreathing(controlled, _movement.StaminaNormalized);
        }

        /// <summary>
        /// Below tiredBelow the player starts breathing through the mouth, louder as stamina runs out; once it is gone
        /// they pant hard until it has come back up to tiredBelow. The two loops cross-fade.
        /// </summary>
        private void UpdateBreathing(bool controlled, float stamina)
        {
            if (stamina <= 0.001f) _panting = true;
            else if (stamina >= tiredBelow) _panting = false;
            float tired = 0f, exhausted = 0f;
            if (controlled)
            {
                if (_panting) exhausted = exhaustedBreathVolume;
                else if (stamina < tiredBelow)
                    tired = tiredBreathVolume * Mathf.Lerp(0.4f, 1f, 1f - stamina / tiredBelow);
            }
            Fade(_tiredBreath, tired);
            Fade(_exhaustedBreath, exhausted);
        }

        private void Fade(AudioSource source, float target)
        {
            if (source == null || source.clip == null) return;
            source.volume = Mathf.MoveTowards(source.volume, target, Time.deltaTime / breathFadeSeconds);
            if (source.volume > 0.001f && !source.isPlaying)
            {
                source.time = UnityEngine.Random.Range(0f, source.clip.length * 0.9f);
                source.Play();
            }
            else if (source.volume <= 0.001f && source.isPlaying) source.Stop();
        }
    }
}
