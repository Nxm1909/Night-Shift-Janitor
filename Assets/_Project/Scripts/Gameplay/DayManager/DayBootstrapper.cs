using UnityEngine;
using NightShiftJanitor.UI;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Save;
using System.Collections.Generic;
using System.Collections;
using System;
using System.Linq;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Runs once at scene start (Start) to wire the correct per-day ShiftConfig
    /// into ShiftTimeManager, then kicks off the Day splash and screen fade-in.
    ///
    /// Execution order guarantee:
    ///   All Awake() calls finish first (ShiftTimeManager caches eventChannel, _clock stays null).
    ///   DayBootstrapper.Start() → InjectConfig() → _clock is built.
    ///   Player can only interact with TempShiftTrigger / Elevator after the splash fades
    ///   (~3 s), so TryStartShift() is always called after InjectConfig().
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Day Bootstrapper")]
    [DefaultExecutionOrder(-10000)]
    public sealed partial class DayBootstrapper : MonoBehaviour
    {
        [Header("Day Configuration")]
        [SerializeField] private DayConfigRegistry registry;

        [Header("Scene References")]
        [SerializeField] private ShiftTimeManager shiftTimeManager;
        [SerializeField] private DaySplashUI      daySplashUI;
        [SerializeField] private ScreenFader      screenFader;

        [Header("Classroom Tasks")]
        [SerializeField] private ShiftEventChannel classroomShiftEvents;
        [SerializeField] private GameObject classroomTrashRoot;
        [SerializeField] private TaskInteractable classroomPuddle;
        [SerializeField] private AbnormalArea classroomStainArea;
        [SerializeField] private Collider classroomStainFloor;
        [SerializeField] private BleedingEventController classroomStainBleeding;
        [SerializeField] private ClassroomStainArtwork[] classroomStainArtwork;
        [SerializeField] private Shader classroomStainChromaShader;
        [SerializeField] private Shader classroomCanOutlineShader;
        private Material _classroomCanOutline;
        private Material _classroomStainChromaMaterial;
        private readonly List<TaskInteractable> _classroomStains = new();
        // Day difficulty (task counts, where they go, whether stains bleed). Null for saves from before it existed.
        private DaySpawnPlanner _spawnPlanner;
        private readonly List<GameObject> _litterClones = new();
        private readonly Dictionary<Transform, (Vector3 Position, Quaternion Rotation)> _authoredLitter = new();
        private bool _classroomStainsConfigured;

        [Serializable]
        private struct ClassroomStainArtwork
        {
            public Sprite sprite;
            public bool removeNeutralBackground;
        }

        [Header("Menu Audio")]
        [SerializeField] private MenuScreenView menuViewPrefab;
        [Tooltip("Song heard from the elevator's small LCD speaker; it drives the menu music timeline cues.")]
        [SerializeField] private AudioClip menuAmbientClip;
        [SerializeField] private AudioClip menuButtonHoverClip;
        [SerializeField] private AudioClip menuButtonClickClip;
        [Tooltip("Plays the looping horror bed (2D). The elevator song gets its own spatial speaker source.")]
        [SerializeField] private AudioSource menuMusicSource;
        [SerializeField] private AudioSource menuButtonSource;
        [Tooltip("Looping horror ambience under the title screen, played by menuMusicSource.")]
        [SerializeField] private AudioClip menuHorrorBedClip;
        [Tooltip("Position of the elevator LCD speaker. Empty = the song plays 2D, still through the small-speaker filter.")]
        [SerializeField] private Transform menuElevatorSpeaker;
        [SerializeField, Range(0f, 1f)] private float menuElevatorSpeakerVolume = 0.6f;

        [Header("Menu Camera")]
        [SerializeField] private Camera menuCamera;
        [SerializeField] private Camera gameplayCamera;

        [Header("Threat Slow Pause")]
        [SerializeField, Range(0.01f, 0.5f)] private float _threatPauseMotionScale = 0.12f;

        private MenuScreenController _menu;
        private MenuMusicTimeline _menuMusicTimeline;
        private PlayerController _player;
        private PlayerMovement _movement;
        private StressEffectsController _stressEffects;
        private AbnormalEventDirector _abnormalDirector;
        private InventorySystem _inventory;
        private MissionSystem _mission;
        private GameplaySaveBridge _saveBridge;
        private float _timeScaleBeforePause = 1f;
        private bool _gameplayActive;
        private bool _paused;
        private static bool _startGameplayOnNextLoad;
        private static bool _showCompletionNoticeOnNextMenu;
        private bool _gameOverMenuShown;
        private Coroutine _resumeRoutine;
        private bool _ownsMenuCamera;
        private bool _gameplayCameraWasEnabled;
        private AudioListener _menuListener;
        private AudioListener _gameplayListener;
        private bool _menuListenerWasEnabled;
        private bool _gameplayListenerWasEnabled;
        private Canvas[] _hiddenGameplayCanvases;
        private bool[] _gameplayCanvasStates;
        private readonly List<IThreatSlowPauseParticipant> _threatSlowPauseParticipants = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTransientStatics()
        {
            _startGameplayOnNextLoad = false;
            _showCompletionNoticeOnNextMenu = false;
        }

        public bool IsGameplayActive => _gameplayActive;
        public bool IsGameplayPaused => _paused;
        public GameplaySaveBridge SaveBridge => _saveBridge;
        public event Action GameplaySessionStarted;
        public static bool StartGameplayOnNextLoad => _startGameplayOnNextLoad;
        public bool HasLiveMenuCamera => _ownsMenuCamera && menuCamera != null && menuCamera.enabled;

        public void SetMenuAtmosphereVisible(bool visible, UnityEngine.UI.Image fadeSurface = null)
        {
            if (menuCamera == null) return;
            MenuAtmosphereController atmosphere = menuCamera.GetComponent<MenuAtmosphereController>();
            if (atmosphere != null)
            {
                atmosphere.SetMusicTimeline(_menuMusicTimeline);
                atmosphere.SetMenuVisible(visible && HasLiveMenuCamera, fadeSurface);
            }
        }

        /// <summary>
        /// Dedicated source for the elevator song, so its small-speaker filters never touch button clicks
        /// or the horror bed that share the bootstrapper object.
        /// </summary>
        private AudioSource CreateElevatorSpeakerSource()
        {
            bool spatial = menuElevatorSpeaker != null;
            var speaker = new GameObject("ElevatorLcdSpeakerAudio");
            speaker.transform.SetParent(spatial ? menuElevatorSpeaker : transform, false);
            AudioSource source = speaker.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.ignoreListenerPause = true;
            source.volume = menuElevatorSpeakerVolume;
            NightShiftJanitor.Audio.AudioVolumes.Route(source, NightShiftJanitor.Audio.AudioCategory.Music);
            source.spatialBlend = spatial ? 0.85f : 0f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 2.5f;
            source.maxDistance = 30f;
            source.spread = 40f;
            source.dopplerLevel = 0f;
            // Filter order is the DSP order: cone crunch, then a narrow small-speaker band, then the hallway echo.
            speaker.AddComponent<AudioDistortionFilter>().distortionLevel = 0.18f;
            speaker.AddComponent<AudioHighPassFilter>().cutoffFrequency = 420f;
            AudioLowPassFilter lowPass = speaker.AddComponent<AudioLowPassFilter>();
            lowPass.cutoffFrequency = 3600f;
            lowPass.lowpassResonanceQ = 1.4f;
            speaker.AddComponent<AudioReverbFilter>().reverbPreset = AudioReverbPreset.Hallway;
            return source;
        }

        public bool StartMenuMusicTimeline() => _menuMusicTimeline != null && _menuMusicTimeline.StartTimeline();

        public void StopMenuMusicTimeline() => _menuMusicTimeline?.StopTimeline();

        private void Awake()
        {
            if (classroomCanOutlineShader != null)
            {
                _classroomCanOutline = new Material(classroomCanOutlineShader);
                _classroomCanOutline.SetFloat("_Width", 0.006f);
                _classroomCanOutline.SetColor("_Color", new Color(0.25f, 0.9f, 0.7f, 0.75f));
            }
            SetClassroomTasksVisible(ShiftPhase.PREPARING);
            _timeScaleBeforePause = Time.timeScale > 0f ? Time.timeScale : 1f;
            PlayerInputs.MenuEntryRequested = !_startGameplayOnNextLoad;
            Time.timeScale = 0f;
            AudioListener.pause = true;
        }

        private void Start()
        {
            _menuMusicTimeline = GetComponent<MenuMusicTimeline>();
            if (_menuMusicTimeline == null) _menuMusicTimeline = gameObject.AddComponent<MenuMusicTimeline>();
            AudioSource elevatorSpeakerSource = CreateElevatorSpeakerSource();
            NightShiftJanitor.Audio.AudioVolumes.Route(menuMusicSource, NightShiftJanitor.Audio.AudioCategory.Music);
            if (menuMusicSource != null && menuHorrorBedClip != null) menuMusicSource.clip = menuHorrorBedClip;
            _menuMusicTimeline.Configure(elevatorSpeakerSource, menuButtonSource,
                menuHorrorBedClip != null ? menuMusicSource : null);

            if (!_startGameplayOnNextLoad && menuCamera != null && gameplayCamera != null)
            {
                _gameplayCameraWasEnabled = gameplayCamera.enabled;
                gameplayCamera.enabled = false;
                menuCamera.enabled = true;
                _ownsMenuCamera = true;
                // A disabled Camera does not disable its AudioListener. Listen from the title
                // camera so the spatial elevator song is heard from the menu viewpoint.
                _gameplayListener = gameplayCamera.GetComponent<AudioListener>();
                _gameplayListenerWasEnabled = _gameplayListener != null && _gameplayListener.enabled;
                _menuListener = menuCamera.GetComponent<AudioListener>();
                _menuListenerWasEnabled = _menuListener != null && _menuListener.enabled;
                if (_menuListener == null) _menuListener = menuCamera.gameObject.AddComponent<AudioListener>();
                if (_gameplayListener != null) _gameplayListener.enabled = false;
                _menuListener.enabled = true;
                Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                Canvas hud = System.Array.Find(canvases, c => c != null && c.name == "HUD" && c.transform.parent != null && c.transform.parent.name == "-------------UI-------------");
                Canvas timer = System.Array.Find(canvases, c => c != null && c.name == "TimerUI" && c.transform.parent != null && c.transform.parent.name == "-------------UI-------------");
                _hiddenGameplayCanvases = new[] { hud, timer };
                _gameplayCanvasStates = new bool[_hiddenGameplayCanvases.Length];
                for (int i = 0; i < _hiddenGameplayCanvases.Length; i++)
                    if (_hiddenGameplayCanvases[i] != null)
                    {
                        _gameplayCanvasStates[i] = _hiddenGameplayCanvases[i].enabled;
                        _hiddenGameplayCanvases[i].enabled = false;
                    }
            }
            else if (menuCamera != null)
                menuCamera.enabled = false;
            _player = NightShiftJanitor.Core.SceneLookup.Find<PlayerController>();
            _movement = NightShiftJanitor.Core.SceneLookup.Find<PlayerMovement>();
            _stressEffects = NightShiftJanitor.Core.SceneLookup.Find<StressEffectsController>();
            _abnormalDirector = NightShiftJanitor.Core.SceneLookup.Find<AbnormalEventDirector>();
            _inventory = NightShiftJanitor.Core.SceneLookup.Find<InventorySystem>();
            _mission = NightShiftJanitor.Core.SceneLookup.Find<MissionSystem>();
            _menu = new GameObject("MenuScreenUI").AddComponent<MenuScreenController>();
            _menu.transform.SetParent(transform, false);
            _menu.ConfigureViewPrefab(menuViewPrefab);
            _menu.ConfigureAudio(menuAmbientClip, menuButtonHoverClip, menuButtonClickClip,
                elevatorSpeakerSource, menuButtonSource);
            _menu.Initialize(this);
            _stressEffects?.UseMenuGameOver();
            GameObject bridgeObject = new GameObject("GameplaySaveBridge");
            bridgeObject.transform.SetParent(transform, false);
            _saveBridge = bridgeObject.AddComponent<GameplaySaveBridge>();
            _saveBridge.Initialize(this);
            if (_showCompletionNoticeOnNextMenu)
            {
                _showCompletionNoticeOnNextMenu = false;
                _menu.ShowCompletionNotice();
            }

            int day = GetCurrentDay();
            InjectDay(day);
            BeginSaveFlow();

            if (_startGameplayOnNextLoad)
            {
                _startGameplayOnNextLoad = false;
                EnterGameplay(true);
            }
            else
            {
                if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchUIActionMap();
                if (_stressEffects != null) _stressEffects.SetGameplayPaused(true);
                if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(true);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void Update()
        {
            if (!_gameplayActive) return;
            if (_stressEffects != null && (_stressEffects.IsFaintSequenceStarted || _stressEffects.IsGameOverVisible))
            {
                ClearThreatSlowPauseParticipants();
                _abnormalDirector?.SetGameplayPaused(true);
            }
            if (!_gameOverMenuShown && _stressEffects != null && _stressEffects.IsGameOverVisible)
            {
                _gameOverMenuShown = true;
                var inputs = PlayerInputs.Instance;
                if (inputs != null)
                {
                    inputs.SwitchUIActionMap();
                    inputs.enabled = true;
                }
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (_menu != null)
                {
                    _menu.ShowGameOver(_stressEffects.GameOverHint);
                    _stressEffects.HandOffGameOverToMenu();
                }
            }
        }

        private void InjectDay(int day)
        {
            ShiftConfig config = registry != null ? registry.GetConfig(day) : null;
            if (config != null && shiftTimeManager != null) shiftTimeManager.InjectConfig(config);
            else Debug.LogWarning("[DayBootstrapper] Day configuration or ShiftTimeManager is missing.", this);
            var data = PlayerDataManager.Instance?.Data;
            RunSaveData run = data?.run;
            var schedule = DailyCanTaskSetup.CanSchedule.Progressive;
            if (run != null && data.gameplay?.hasResumeState == true && !run.usesProgressiveCanSchedule)
            {
                schedule = run.usesExpandedCanPool
                    ? DailyCanTaskSetup.CanSchedule.PreviousExpanded
                    : DailyCanTaskSetup.CanSchedule.Legacy;
            }
            if (run != null && schedule == DailyCanTaskSetup.CanSchedule.Progressive)
            {
                if (run.canScheduleSeed == 0) run.canScheduleSeed = Guid.NewGuid().GetHashCode() | 1;
                run.usesExpandedCanPool = true;
                run.usesProgressiveCanSchedule = true;
            }
            _spawnPlanner = null;
            if (schedule == DailyCanTaskSetup.CanSchedule.Progressive && classroomStainFloor != null)
            {
                int seed = run?.canScheduleSeed ?? 1;
                _spawnPlanner = new DaySpawnPlanner(DayDifficulty.For(day, seed), seed, classroomStainArea, classroomStainFloor,
                    FindObjectsByType<AbnormalArea>(FindObjectsInactive.Include, FindObjectsSortMode.None));
            }
            DailyCanTaskSetup.Configure(day, _mission, schedule, _classroomCanOutline, run?.canScheduleSeed ?? 0, _spawnPlanner);
            bool resume = data?.gameplay?.hasResumeState == true;
            ConfigureClassroomStains(day, run, resume);
            ConfigureLitter(day);
        }

        /// <summary>
        /// Sweeping: the authored litter piles plus copies as the day plan asks for more, each placed in the first
        /// classroom (authored spot) or on a free floor spot in another classroom or a hallway.
        /// </summary>
        private void ConfigureLitter(int day)
        {
            foreach (GameObject clone in _litterClones) if (clone != null) { clone.SetActive(false); Destroy(clone); }
            _litterClones.Clear();
            if (classroomTrashRoot == null || _spawnPlanner == null) return;
            var authored = new List<TaskInteractable>();
            foreach (TaskInteractable task in classroomTrashRoot.GetComponentsInChildren<TaskInteractable>(true))
                if (task.Objective == ObjectiveId.SweepTrash &&
                    !PersistentWorldObject.EnsureIdentity(task.gameObject).StableId.StartsWith("r:")) authored.Add(task);
            if (authored.Count == 0) return;
            authored.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (TaskInteractable task in authored)
            {
                Transform t = task.transform;
                if (!_authoredLitter.ContainsKey(t)) _authoredLitter[t] = (t.position, t.rotation);
                t.SetPositionAndRotation(_authoredLitter[t].Position, _authoredLitter[t].Rotation);
            }
            int count = Mathf.Max(1, _spawnPlanner.Plan.Litter);
            for (int i = 0; i < Mathf.Max(count, authored.Count); i++)
            {
                if (i >= count) { authored[i].gameObject.SetActive(false); continue; }
                TaskInteractable source = authored[i % authored.Count];
                GameObject pile = source.gameObject;
                if (i >= authored.Count)
                {
                    pile = Instantiate(source.gameObject, source.transform.parent);
                    pile.name = source.name + " (day " + day + " #" + i + ")";
                    PersistentWorldObject.EnsureIdentity(pile).SetRuntimeId($"litter:{day}:{i}");
                    _litterClones.Add(pile);
                }
                int tier = _spawnPlanner.NextTier();
                Vector3 authoredPosition = _authoredLitter[source.transform].Position;
                if (tier == 0 && i < authored.Count) _spawnPlanner.Reserve(authoredPosition);
                else if (_spawnPlanner.TryTake(tier, 1.8f, out Vector3 spot) || _spawnPlanner.TryTake(0, 1.8f, out spot))
                {
                    // Same height above the floor as the authored pile.
                    float lift = classroomStainFloor.Raycast(new Ray(authoredPosition + Vector3.up * .8f, Vector3.down), out var below, 3f)
                        ? authoredPosition.y - below.point.y : .01f;
                    pile.transform.SetPositionAndRotation(spot + Vector3.up * lift,
                        Quaternion.AngleAxis(_spawnPlanner.NextInt(360), Vector3.up) * _authoredLitter[source.transform].Rotation);
                }
                SnapLitterToFloor(pile.transform);
                string id = PersistentWorldObject.EnsureIdentity(pile).StableId;
                pile.SetActive(!PersistentWorldObject.IsRemoved(id));
            }
            _mission?.SetObjectiveTarget(ObjectiveId.SweepTrash, count);
        }

        /// <summary>
        /// Rests a litter pile's mesh on the floor right under it, as puddles and the player's feet are. The authored
        /// piles sit a little above the floor, and copies kept that height.
        /// </summary>
        private static void SnapLitterToFloor(Transform pile)
        {
            const float above = .004f;   // no z-fighting with the floor
            bool found = false;
            float minY = float.MaxValue;
            Vector3 center = Vector3.zero;
            int meshes = 0;
            // Mesh bounds, not renderer bounds: the pile may be inactive here, and inactive renderers report no bounds.
            foreach (MeshFilter filter in pile.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds local = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.center + Vector3.Scale(local.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    minY = Mathf.Min(minY, filter.transform.TransformPoint(corner).y);
                }
                center += filter.transform.TransformPoint(local.center);
                meshes++;
                found = true;
            }
            if (!found) return;
            center /= meshes;
            // Start just above the pile so a desk or bench it lies under is not taken for the floor.
            RaycastHit[] hits = Physics.RaycastAll(new Vector3(center.x, minY + .5f, center.z), Vector3.down, 2.5f, ~0,
                QueryTriggerInteraction.Ignore);
            float floor = float.NegativeInfinity, nearest = float.MaxValue;
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider.transform.IsChildOf(pile) || hit.collider is CharacterController ||
                    hit.rigidbody != null && !hit.rigidbody.isKinematic || hit.normal.y < .7f) continue;
                if (hit.distance < nearest) { nearest = hit.distance; floor = hit.point.y; }
            }
            if (float.IsNegativeInfinity(floor)) return;
            pile.position += Vector3.up * (floor + above - minY);
        }

        private void ConfigureClassroomStains(int day, RunSaveData run, bool resume)
        {
            if (classroomPuddle == null || classroomStainArea == null || classroomStainFloor == null ||
                classroomStainArtwork == null || classroomStainArtwork.Length == 0 ||
                Array.Exists(classroomStainArtwork, artwork => artwork.sprite == null))
                return;

            foreach (TaskInteractable stain in _classroomStains)
            {
                if (stain == null) continue;
                stain.gameObject.SetActive(false);
                Destroy(stain.gameObject);
            }
            _classroomStains.Clear();
            _classroomStainsConfigured = true;
            classroomPuddle.gameObject.SetActive(false);
            if (_classroomStainChromaMaterial == null && classroomStainChromaShader != null)
                _classroomStainChromaMaterial = new Material(classroomStainChromaShader);

            // Saves written before the stain pool keep their one-puddle objective for that shift.
            bool legacyShift = resume && run != null && run.waterStainSeed == 0;
            if (!legacyShift && run != null && run.waterStainSeed == 0)
                run.waterStainSeed = Guid.NewGuid().GetHashCode() | 1;
            int stainCount = legacyShift ? 1 : _spawnPlanner != null ? _spawnPlanner.Plan.Stains : Mathf.Max(1, day) + 2;
            bool bloodToday = _spawnPlanner != null ? _spawnPlanner.Plan.BloodAfterStains : day == 1;
            var random = new System.Random(unchecked(day * 48611 ^ (run?.waterStainSeed ?? 0)));
            float maximumStainSize = classroomStainArtwork.Max(a => Mathf.Max(a.sprite.bounds.size.x, a.sprite.bounds.size.y)) *
                DailyPuddleTaskSetup.MaximumArtworkScale;
            var sizeRandom = new System.Random(unchecked(day * 748796257 ^ (run?.waterStainSeed ?? 0)));
            // The day plan decides how many stains go to the first classroom; the rest go to other rooms / hallways.
            var tiers = new List<int>();
            for (int i = 0; i < stainCount; i++) tiers.Add(_spawnPlanner != null ? _spawnPlanner.NextTier() : 0);
            int inClassroom = tiers.FindAll(t => t == 0).Count;
            Bounds? firstClassroomBounds = DailyPuddleTaskSetup.TryGetFirstClassroomBounds(out Bounds interiorBounds)
                ? interiorBounds
                : null;
            List<Vector3> positions = DailyPuddleTaskSetup.SelectPositions(classroomStainArea, classroomStainFloor,
                inClassroom, random, bloodToday ? classroomStainBleeding : null, maximumStainSize,
                FindObjectsByType<AbnormalArea>(FindObjectsInactive.Include, FindObjectsSortMode.None),
                firstClassroomBounds);
            if (_spawnPlanner != null)
            {
                foreach (Vector3 point in positions) _spawnPlanner.Reserve(point);
                foreach (int tier in tiers)
                    if (tier != 0 && _spawnPlanner.TryTake(tier, maximumStainSize * 1.42f + .2f, out Vector3 spot))
                        positions.Add(spot);
            }
            if (positions.Count < stainCount)
                Debug.LogWarning($"[Classroom Water Stains] Found {positions.Count} of {stainCount} clear floor positions.", this);

            var artworkPool = (ClassroomStainArtwork[])classroomStainArtwork.Clone();
            for (int index = 0; index < positions.Count; index++)
            {
                int artworkIndex = index % artworkPool.Length;
                if (artworkIndex == 0)
                {
                    for (int i = artworkPool.Length - 1; i > 0; i--)
                    {
                        int swap = random.Next(i + 1);
                        (artworkPool[i], artworkPool[swap]) = (artworkPool[swap], artworkPool[i]);
                    }
                }
                ClassroomStainArtwork artwork = artworkPool[artworkIndex];
                Material material = _classroomStainChromaMaterial;
                string id = $"classroom-water-stain:{day}:{index}";
                float artworkScale = DailyPuddleTaskSetup.RandomArtworkScale(sizeRandom);
                float size = Mathf.Max(artwork.sprite.bounds.size.x, artwork.sprite.bounds.size.y) * artworkScale;
                TaskInteractable stain = DailyPuddleTaskSetup.Create(transform, classroomPuddle, _mission,
                    completed =>
                    {
                        // Not every day: only when today's plan says so, and only for a stain under the classroom
                        // ceiling the bleeding event was set up for.
                        if (bloodToday && completed != null &&
                            classroomStainArea.Contains(completed.transform.position + Vector3.up * .3f))
                            _abnormalDirector?.ArmGeneratedObjectiveEncounter(classroomPuddle, completed);
                    },
                    positions[index], artwork.sprite, material, random.Next(360), id,
                    size, artwork.removeNeutralBackground, artworkScale);
                _classroomStains.Add(stain);
            }
            _mission?.SetObjectiveTarget(ObjectiveId.CleanPuddle, _classroomStains.Count);
            if (shiftTimeManager != null) SetClassroomTasksVisible(shiftTimeManager.CurrentPhase);
        }

        public bool BeginNewGame(out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }
            if (!manager.TryNewGame(out error)) return false;
            _saveBridge?.ResetForNewGame();
            InjectDay(1);
            EnterGameplay(true);
            return true;
        }

        public bool LoadGame(string saveId, out string error) => LoadGame(saveId, out error, out _);

        /// <param name="dayStartAvailable">
        /// The save could not be resumed where it was made (the game changed too much since), but its day can be played
        /// from the start with <see cref="LoadGameAtDayStart"/>. The scene is untouched; the player decides.
        /// </param>
        public bool LoadGame(string saveId, out string error, out bool dayStartAvailable)
        {
            dayStartAvailable = false;
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }
            if (!manager.TryLoadGame(saveId, out error)) return false;
            if (manager.Data.run != null && manager.Data.run.completed)
            {
                manager.CancelPendingRestore();
                error = "This run is already completed and cannot be resumed.";
                return false;
            }
            bool resume = manager.Data.gameplay.hasResumeState;
            // Nothing cleaned in an earlier session may stay hidden: a mid-shift save brings its own list.
            if (!resume) PersistentWorldObject.ClearRemovedIds();
            InjectDay(manager.Data.run.currentDay);
            if (resume)
            {
                bool sceneChanged = false;
                if (_saveBridge == null || !_saveBridge.TryRestore(manager.Data, out error, out sceneChanged))
                {
                    Debug.LogWarning($"[Save] '{saveId}' could not be resumed mid-shift ({error}).", this);
                    if (sceneChanged)
                    {
                        // Part of the scene already took the save: play its day from the start on a fresh scene.
                        manager.ConvertPendingRestoreToDayStart();
                        manager.CompletePendingRestore();
                        ReloadSceneIntoGameplay();
                        error = null;
                        return true;
                    }
                    manager.CancelPendingRestore();
                    dayStartAvailable = true;
                    return false;
                }
            }
            manager.CompletePendingRestore();
            EnterGameplay(!resume);
            ResetAutosaveTimer();
            return true;
        }

        /// <summary>Plays the day of <paramref name="saveId"/> from its start (money, stress and the run are kept).</summary>
        public bool LoadGameAtDayStart(string saveId, out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }
            if (!manager.TryLoadGame(saveId, out error)) return false;
            if (manager.Data.run != null && manager.Data.run.completed)
            {
                manager.CancelPendingRestore();
                error = "This run is already completed and cannot be resumed.";
                return false;
            }
            manager.ConvertPendingRestoreToDayStart();
            PersistentWorldObject.ClearRemovedIds();
            InjectDay(manager.Data.run.currentDay);
            manager.CompletePendingRestore();
            EnterGameplay(true);
            ResetAutosaveTimer();
            return true;
        }

        private void ReloadSceneIntoGameplay()
        {
            ClearThreatSlowPauseParticipants();
            _gameplayActive = false;
            _paused = false;
            PersistentWorldObject.ClearRemovedIds();
            _startGameplayOnNextLoad = true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().path);
        }

        /// <param name="kind">Why the game is saved: the shift-start checkpoint, or the player's save and quit.</param>
        public bool SaveCurrent(SaveKind kind, out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }

            if (_saveBridge == null)
            {
                error = "The gameplay save bridge is unavailable.";
                return false;
            }
            PlayerSaveData candidate = manager.CreateSaveCandidate();
            if (!_saveBridge.TryCapture(candidate, out error)) return false;
            return manager.TrySaveGame(candidate, kind, out error);
        }

        public bool CanSaveCurrent(out string reason)
        {
            if (_saveBridge == null)
            {
                reason = "The gameplay save bridge is unavailable.";
                return false;
            }
            return _saveBridge.CanSave(out reason);
        }

        public bool CanPauseGameplay
        {
            get
            {
                if (!_gameplayActive || _paused || (_stressEffects != null &&
                    (_stressEffects.IsFaintSequenceStarted || _stressEffects.IsGameOverVisible))) return false;
                return NightShiftJanitor.Core.SceneLookup.Find<DayTransitionController>()?.IsTransitioning != true;
            }
        }

        private void EnterGameplay(bool showDaySplash)
        {
            ReleaseMenuCamera();
            if (shiftTimeManager != null) SetClassroomTasksVisible(shiftTimeManager.CurrentPhase);
            _gameplayActive = true;
            _paused = false;
            PlayerInputs.MenuEntryRequested = false;
            if (_menu != null) _menu.SetGameplayVisible(true);
            if (_player != null) _player.enabled = true;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchPlayerActionMap();
            if (_stressEffects != null) _stressEffects.SetGameplayPaused(false);
            if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(false);
            AudioListener.pause = false;
            Time.timeScale = _timeScaleBeforePause > 0f ? _timeScaleBeforePause : 1f;
            if (showDaySplash && daySplashUI != null) ShowDaySplashWhenShiftStarts();
            if (screenFader != null) StartCoroutine(screenFader.FadeIn());
            _stressEffects?.SetGameplaySessionActive(true);
            GameplaySessionStarted?.Invoke();
            NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.CampusArrivalCutscene>()?.TryBegin();
        }

        /// <summary>
        /// "Ca làm ngày X" appears when the shift clock starts (the player steps out of the elevator onto the work
        /// floor), not while the day loads and the arrival plays.
        /// </summary>
        private void ShowDaySplashWhenShiftStarts()
        {
            if (shiftTimeManager == null)
            {
                daySplashUI.Show(GetCurrentDay());
                return;
            }
            shiftTimeManager.ShiftStarted -= ShowDaySplashOnShiftStart;
            // A shift already running (or over) has no start left to announce.
            if (shiftTimeManager.CurrentPhase == NightShiftJanitor.Gameplay.TimeShift.ShiftPhase.PREPARING)
                shiftTimeManager.ShiftStarted += ShowDaySplashOnShiftStart;
        }

        private void ShowDaySplashOnShiftStart()
        {
            if (shiftTimeManager != null) shiftTimeManager.ShiftStarted -= ShowDaySplashOnShiftStart;
            if (daySplashUI != null) daySplashUI.Show(GetCurrentDay());
        }

        private void ReleaseMenuCamera()
        {
            if (!_ownsMenuCamera) return;
            if (_menuListener != null) _menuListener.enabled = _menuListenerWasEnabled;
            if (_gameplayListener != null) _gameplayListener.enabled = _gameplayListenerWasEnabled;
            if (menuCamera != null) menuCamera.enabled = false;
            if (gameplayCamera != null) gameplayCamera.enabled = _gameplayCameraWasEnabled;
            if (_hiddenGameplayCanvases != null)
                for (int i = 0; i < _hiddenGameplayCanvases.Length; i++)
                    if (_hiddenGameplayCanvases[i] != null) _hiddenGameplayCanvases[i].enabled = _gameplayCanvasStates[i];
            _hiddenGameplayCanvases = null;
            _gameplayCanvasStates = null;
            _ownsMenuCamera = false;
        }

        private void OnEnable()
        {
            if (classroomShiftEvents != null) classroomShiftEvents.OnPhaseChanged += SetClassroomTasksVisible;
            if (shiftTimeManager != null) SetClassroomTasksVisible(shiftTimeManager.CurrentPhase);
        }

        private void SetClassroomTasksVisible(ShiftPhase phase)
        {
            bool visible = phase == ShiftPhase.IN_PROGRESS;
            if (classroomTrashRoot != null) classroomTrashRoot.SetActive(visible);
            if (classroomPuddle != null)
            {
                GameObject puddle = classroomPuddle.gameObject;
                bool oldPuddleCleaned = PersistentWorldObject.IsRemoved(PersistentWorldObject.EnsureIdentity(puddle).StableId);
                puddle.SetActive(visible && !_classroomStainsConfigured && !oldPuddleCleaned);
                foreach (TaskInteractable stain in _classroomStains)
                {
                    if (stain == null) continue;
                    string id = PersistentWorldObject.EnsureIdentity(stain.gameObject).StableId;
                    stain.gameObject.SetActive(visible && !oldPuddleCleaned && !PersistentWorldObject.IsRemoved(id));
                }
            }
        }

        private void OnDisable()
        {
            if (classroomShiftEvents != null) classroomShiftEvents.OnPhaseChanged -= SetClassroomTasksVisible;
            ClearThreatSlowPauseParticipants();
            ReleaseMenuCamera();
        }

        private void OnDestroy()
        {
            EndSaveFlow();
            if (shiftTimeManager != null) shiftTimeManager.ShiftStarted -= ShowDaySplashOnShiftStart;
            if (_classroomCanOutline != null) Destroy(_classroomCanOutline);
            if (_classroomStainChromaMaterial != null) Destroy(_classroomStainChromaMaterial);
        }

        private void BeginThreatSlowPause()
        {
            ClearThreatSlowPauseParticipants();
            MonoBehaviour[] behaviours = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
            float motionScale = Mathf.Clamp(_threatPauseMotionScale, 0.01f, 0.5f);
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || !behaviour.isActiveAndEnabled ||
                    !(behaviour is IThreatSlowPauseParticipant participant) || !participant.IsThreatActive)
                    continue;

                _threatSlowPauseParticipants.Add(participant);
                participant.SetThreatSlowPaused(true, motionScale);
            }
        }

        private void ClearThreatSlowPauseParticipants()
        {
            for (int i = _threatSlowPauseParticipants.Count - 1; i >= 0; i--)
            {
                IThreatSlowPauseParticipant participant = _threatSlowPauseParticipants[i];
                MonoBehaviour behaviour = participant as MonoBehaviour;
                if (behaviour != null)
                    participant.SetThreatSlowPaused(false, 1f);
            }
            _threatSlowPauseParticipants.Clear();
        }

        public void PauseGameplay()
        {
            if (!CanPauseGameplay) return;
            _paused = true;
            _timeScaleBeforePause = Time.timeScale;
            PlayerInteraction interaction = _player != null ? _player.GetComponent<PlayerInteraction>() : null;
            interaction?.CancelCurrentInteraction();
            PlayerInputs.Instance?.ClearBufferedInputs();
            if (_player != null) _player.enabled = false;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchUIActionMap();
            if (_stressEffects != null) _stressEffects.SetGameplayPaused(true);
            if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(true);
            BeginThreatSlowPause();
            Time.timeScale = 0f;
            AudioListener.pause = true;
        }

        public void ResumeGameplay()
        {
            if (!_gameplayActive || !_paused || _resumeRoutine != null) return;
            _resumeRoutine = StartCoroutine(ResumeWhenControlsAreReleased());
        }

        private IEnumerator ResumeWhenControlsAreReleased()
        {
            while (PlayerInputs.HasAnyPhysicalButtonPressed()) yield return null;
            ClearThreatSlowPauseParticipants();
            _paused = false;
            if (_player != null) _player.enabled = true;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchPlayerActionMap();
            if (_stressEffects != null) _stressEffects.SetGameplayPaused(false);
            if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(false);
            AudioListener.pause = false;
            Time.timeScale = _timeScaleBeforePause > 0f ? _timeScaleBeforePause : 1f;
            _resumeRoutine = null;
        }

        public void ReturnToMenu(bool showCompletionNotice = false)
        {
            ClearThreatSlowPauseParticipants();
            _gameplayActive = false;
            _stressEffects?.SetGameplaySessionActive(false);
            _paused = false;
            _startGameplayOnNextLoad = false;
            _showCompletionNoticeOnNextMenu = showCompletionNotice;
            PlayerInputs.MenuEntryRequested = true;
            _abnormalDirector?.SetGameplayPaused(true);
            Time.timeScale = 0f;
            AudioListener.pause = false;
            // The title starts clean; a loaded save brings its own list of cleaned-up objects.
            PersistentWorldObject.ClearRemovedIds();
            SceneManager.LoadScene(SceneManager.GetActiveScene().path);
        }

        public static void ContinueGameplayAfterSceneReload()
        {
            _startGameplayOnNextLoad = true;
        }

        public void ShowCheckpointSaveFailure(System.Action retry, System.Action returnWithoutSaving)
        {
            _menu?.ShowCheckpointSaveFailure(retry, returnWithoutSaving);
        }

        private static int GetCurrentDay()
        {
            if (PlayerDataManager.Instance != null)
                return PlayerDataManager.Instance.Data.run.currentDay;

            Debug.LogWarning("[DayBootstrapper] PlayerDataManager not found — defaulting to Day 1.");
            return 1;
        }

        public int DevCurrentDay => GetCurrentDay();
        public int CurrentDay => GetCurrentDay();
        public int DevMaxDay => registry != null ? registry.MaxDay : 1;

        public void DevSetDayAndReload(int targetDay)
        {
            targetDay = Mathf.Clamp(targetDay, 1, Mathf.Max(1, DevMaxDay));
            if (PlayerDataManager.Instance != null)
            {
                if (!PlayerDataManager.Instance.TrySaveDayCheckpoint(targetDay, false, out string error))
                {
                    Debug.LogWarning($"[DayBootstrapper] Could not write developer day checkpoint: {error}");
                    return;
                }
            }

            Debug.Log($"[DayBootstrapper] Dev jump to Day {targetDay}. Reloading scene.");
            PersistentWorldObject.ClearRemovedIds();
            _startGameplayOnNextLoad = true;
            UnityEngine.SceneManagement.SceneManager.LoadScene(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
        }
    }
}
