using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using UnityEngine.Serialization;

namespace NightShiftJanitor.Audio
{
    public enum MusicCue { Abnormal, Scare, Spotted, Caught, SnatcherJoin, Berserk, Reveal, DaySplash, ShiftEnd }

    /// <summary>
    /// Music and ambience between the scares, the way Alien: Isolation and Phasmophobia do it: a quiet bed of real
    /// recordings that follows where the player is and the hour, rare short musical moments while nothing is
    /// happening, and short cues only when a monster acts. The bed is three field recordings, as a Vietnamese campus
    /// at night really sounds: crickets and wind outside (heard faintly through the open corridors indoors) and the
    /// 50 Hz buzz of the tube lights inside. The bed drops away before and during a scare, so silence is the
    /// warning. Encounters keep their own sounds (chase music, screams, heartbeat); this only reads their public
    /// state. One instance in the gameplay scene.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameAudioDirector : MonoBehaviour
    {
        [Header("Ambience beds (field-recording loops)")]
        [FormerlySerializedAs("campusNight")]
        [SerializeField] private AudioClip crickets;
        [SerializeField, Range(0f, 1f)] private float cricketsVolume = .3f;
        [Tooltip("Crickets heard from inside, through the open corridors, relative to outside.")]
        [SerializeField, Range(0f, 1f)] private float cricketsIndoors = .2f;
        [Tooltip("Game hours over which the crickets come in with dusk (a few are already singing before).")]
        [SerializeField] private Vector2 duskHours = new(18.25f, 19.5f);
        [SerializeField] private AudioClip wind;
        [SerializeField, Range(0f, 1f)] private float windVolume = .22f;
        [SerializeField, Range(0f, 1f)] private float windIndoors = .45f;
        [Tooltip("Indoors the wind is only the air moving through the corridors: its highs are gone.")]
        [SerializeField, Min(200f)] private float windIndoorCutoff = 1500f;
        [FormerlySerializedAs("floorNight")]
        [SerializeField] private AudioClip lightHum;
        [SerializeField, Range(0f, 1f)] private float lightHumVolume = .18f;
        [SerializeField, Min(.05f)] private float bedFadeSeconds = 2.5f;
        [Tooltip("How fast the beds die when the power goes: the hum stops with the lights.")]
        [SerializeField, Min(.05f)] private float powerCutFadeSeconds = .25f;

        [Header("Snatcher dread drone")]
        [SerializeField] private AudioClip snatcherDrone;
        [SerializeField, Range(0f, 1f)] private float droneVolume = .8f;
        [Tooltip("Full drone at the first distance, faint at the second (metres).")]
        [SerializeField] private Vector2 droneDistance = new(4f, 26f);

        [Header("Musical moments (rare, only while nothing is happening)")]
        [SerializeField] private AudioClip[] moments = System.Array.Empty<AudioClip>();
        [SerializeField, Range(0f, 1f)] private float momentVolume = .5f;
        [SerializeField] private Vector2 momentIntervalSeconds = new(110f, 220f);

        [Header("Cues")]
        [SerializeField] private AudioClip[] abnormalStingers = System.Array.Empty<AudioClip>();
        [Tooltip("Not every small event gets a sting, or the player stops hearing them.")]
        [SerializeField, Range(0f, 1f)] private float abnormalStingerChance = .55f;
        [SerializeField, Min(0f)] private float abnormalStingerGap = 40f;
        [SerializeField] private AudioClip spotted;
        [SerializeField] private AudioClip caught;
        [SerializeField] private AudioClip snatcherJoin;
        [SerializeField] private AudioClip berserk;
        [SerializeField] private AudioClip reveal;
        [SerializeField] private AudioClip daySplash;
        [SerializeField] private AudioClip shiftEnd;
        [SerializeField, Range(0f, 1f)] private float cueVolume = .8f;

        [Header("Marce's music box")]
        [SerializeField] private AudioClip marceLullaby;
        [SerializeField, Range(0f, 1f)] private float lullabyVolume = .6f;
        [SerializeField, Min(2f)] private float lullabyMaxDistance = 11f;
        [Tooltip("Each ignored invitation in the run slows the music box down a little.")]
        [SerializeField, Range(0f, .1f)] private float lullabyPitchDropPerIgnore = .05f;
        [SerializeField, Range(.5f, 1f)] private float lullabyLowestPitch = .8f;

        [Header("Scene (found automatically when empty)")]
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private ShiftEventChannel shiftEvents;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private SmillyChaseEncounter hunt;
        [SerializeField] private WeepingAngelEncounter snatcher;
        [SerializeField] private MarceClassroomEncounter marce;
        [SerializeField] private SmillyFirstEntryEncounter smilly;
        [SerializeField] private StressSystem stress;
        [SerializeField] private CampusArrivalCutscene arrival;

        private const float SettleSeconds = 2.5f;
        private const float RoofProbeMetres = 25f;
        private const float WallProbeMetres = 10f;
        private static readonly Vector3[] Sides = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };

        private static GameAudioDirector _instance;
        private AudioSource _crickets, _wind, _hum, _drone, _moment, _cue, _cueUnpaused, _lullaby;
        private AudioLowPassFilter _windFilter;
        private float _open;
        private PlayerController _player;
        private AbnormalEvent[] _abnormals = System.Array.Empty<AbnormalEvent>();
        private bool[] _abnormalWasActive = System.Array.Empty<bool>();
        private PropertyInfo _introPlaying;
        private float _settledAt, _duckUntil, _duckLevel = 1f, _nextMomentIn, _lastAbnormalSting = float.NegativeInfinity;
        private float _lastCueAt = float.NegativeInfinity, _lastCaughtAt = float.NegativeInfinity, _nextRoofProbe, _outdoors;
        private int _lastMoment = -1, _lastAbnormal = -1, _lastStage;
        private SmillyChaseEncounter.ChasePhase _lastPhase;
        private bool _wasKilling, _shiftEnded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _instance = null;

        /// <summary>Plays a short musical cue (a sting, the day card, the end of the shift).</summary>
        public static void PlayCue(MusicCue cue)
        {
            if (_instance == null) _instance = FindAnyObjectByType<GameAudioDirector>();
            if (_instance != null) _instance.Play(cue);
        }

        /// <summary>Pulls the ambience down to <paramref name="level"/> for a moment: silence before a scare.</summary>
        public static void Duck(float level, float seconds)
        {
            if (_instance == null) return;
            _instance._duckLevel = Time.time < _instance._duckUntil ? Mathf.Min(_instance._duckLevel, level) : level;
            _instance._duckUntil = Mathf.Max(_instance._duckUntil, Time.time + seconds);
        }

        private void Awake()
        {
            _instance = this;
            _crickets = NewSource("Ambience (crickets)", crickets, true);
            _wind = NewSource("Ambience (wind)", wind, true);
            _windFilter = _wind.gameObject.AddComponent<AudioLowPassFilter>();
            _windFilter.cutoffFrequency = 22000f;
            _hum = NewSource("Ambience (tube lights)", lightHum, true);
            _drone = NewSource("Snatcher drone", snatcherDrone, true);
            _moment = NewSource("Musical moment", null, false);
            _cue = NewSource("Music cue", null, false);
            _cueUnpaused = NewSource("Music cue (menus)", null, false);
            _cueUnpaused.ignoreListenerPause = true;
            // One-shot sources play at full source volume; PlayOneShot carries each cue's own level.
            _moment.volume = _cue.volume = _cueUnpaused.volume = 1f;
            foreach (AudioSource bed in new[] { _crickets, _wind, _hum, _drone }) AudioVolumes.Route(bed, AudioCategory.Ambience);
            foreach (AudioSource music in new[] { _moment, _cue, _cueUnpaused, _lullaby }) AudioVolumes.Route(music, AudioCategory.Music);
            _lullaby = NewSource("Marce music box", marceLullaby, true);
            _lullaby.spatialBlend = 1f;
            _lullaby.rolloffMode = AudioRolloffMode.Linear;
            _lullaby.minDistance = 1.5f;
            _lullaby.maxDistance = lullabyMaxDistance;
            _lullaby.dopplerLevel = 0f;
            _settledAt = Time.time + SettleSeconds;
            _nextMomentIn = Random.Range(momentIntervalSeconds.x, momentIntervalSeconds.y) * .5f;
            _introPlaying = typeof(CampusArrivalCutscene).GetProperty("IsIntroPlaying",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }

        private void Start()
        {
            if (shift == null) shift = FindAnyObjectByType<ShiftTimeManager>();
            if (bootstrapper == null) bootstrapper = FindAnyObjectByType<DayBootstrapper>();
            if (hunt == null) hunt = FindAnyObjectByType<SmillyChaseEncounter>();
            if (snatcher == null) snatcher = FindAnyObjectByType<WeepingAngelEncounter>();
            if (marce == null) marce = FindAnyObjectByType<MarceClassroomEncounter>();
            if (smilly == null) smilly = FindAnyObjectByType<SmillyFirstEntryEncounter>();
            if (stress == null) stress = FindAnyObjectByType<StressSystem>();
            if (arrival == null) arrival = FindAnyObjectByType<CampusArrivalCutscene>();
            _player = FindAnyObjectByType<PlayerController>();
            _abnormals = FindObjectsByType<AbnormalEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            _abnormalWasActive = new bool[_abnormals.Length];
            if (shiftEvents != null) shiftEvents.OnShiftEnded += HandleShiftEnded;
            if (stress != null) stress.Fainted += HandleFainted;
        }

        private void OnDestroy()
        {
            if (shiftEvents != null) shiftEvents.OnShiftEnded -= HandleShiftEnded;
            if (stress != null) stress.Fainted -= HandleFainted;
            if (_instance == this) _instance = null;
        }

        private AudioSource NewSource(string sourceName, AudioClip clip, bool loop)
        {
            var go = new GameObject(sourceName);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.clip = clip;
            source.loop = loop;
            source.volume = 0f;
            return source;
        }

        private void Update()
        {
            bool gameplay = (bootstrapper == null || bootstrapper.IsGameplayActive) && !IntroFilmPlaying;
            bool workFloor = hunt != null && hunt.PlayerOnHuntFloor;
            bool settled = Time.time >= _settledAt;
            UpdateOutdoors(workFloor);
            UpdateBeds(gameplay, workFloor);
            UpdateDrone(gameplay, workFloor);
            UpdateLullaby(gameplay, workFloor);
            WatchEncounters(settled, workFloor);
            UpdateMoments(gameplay, workFloor);
        }

        private bool IntroFilmPlaying => arrival != null && _introPlaying != null && (bool)_introPlaying.GetValue(arrival);

        private bool ShiftRunning => shift == null || shift.CurrentPhase != ShiftPhase.ENDED;

        private bool HuntOnFloor => hunt != null && (hunt.IsActive || hunt.HasNightHunterInArea);

        // Inside = a roof overhead and walls on most sides; a kiosk awning or a covered walkway still counts as the
        // courtyard. Probed twice a second.
        private void UpdateOutdoors(bool workFloor)
        {
            if (_player == null || workFloor) { _outdoors = 0f; return; }
            if (Time.time < _nextRoofProbe) return;
            _nextRoofProbe = Time.time + .5f;
            Vector3 head = _player.transform.position + Vector3.up * 1.7f;
            bool roof = Physics.Raycast(head, Vector3.up, RoofProbeMetres, ~0, QueryTriggerInteraction.Ignore);
            int walls = 0;
            if (roof)
                foreach (Vector3 side in Sides)
                    if (Physics.Raycast(head, side, WallProbeMetres, ~0, QueryTriggerInteraction.Ignore)) walls++;
            _outdoors = roof && walls >= 3 ? 0f : 1f;
        }

        private void UpdateBeds(bool gameplay, bool workFloor)
        {
            bool live = gameplay && ShiftRunning;
            float duck = Time.time < _duckUntil ? _duckLevel : 1f;
            float rate = Time.deltaTime / bedFadeSeconds;
            // Smoothed inside/outside, so walking through a doorway opens the sound up gradually.
            _open = Mathf.MoveTowards(_open, _outdoors, rate);

            float hour = shift != null ? shift.CurrentGameHour : duskHours.y;
            float dusk = Mathf.Lerp(.35f, 1f, Mathf.InverseLerp(duskHours.x, duskHours.y, hour));
            float outside = live ? Mathf.Lerp(cricketsIndoors, 1f, _open) : 0f;
            // The night hunt brings its own ambience; the world outside goes quieter under it.
            if (workFloor && HuntOnFloor) outside *= .5f;
            Fade(_crickets, cricketsVolume * dusk * outside * duck, rate);
            Fade(_wind, windVolume * (live ? Mathf.Lerp(windIndoors, 1f, _open) : 0f) * duck, rate);
            _windFilter.cutoffFrequency = Mathf.Lerp(windIndoorCutoff, 22000f, _open * _open);

            // The tubes only buzz indoors and only while they are lit: a power cut kills the buzz with the lights.
            bool lightsOut = workFloor && (SnatcherPowerOutage.Active != null ||
                (hunt != null && hunt.HasBlackoutThisShift && HuntOnFloor));
            float hum = live && !lightsOut ? lightHumVolume * (1f - _open) : 0f;
            if (smilly != null && smilly.PlayerInDarkClassroom) hum *= .3f;
            Fade(_hum, hum * duck, lightsOut ? Time.deltaTime / powerCutFadeSeconds : rate);
        }

        // Rises as the Snatcher closes in, and holds still while it is watched (it only moves unseen).
        private void UpdateDrone(bool gameplay, bool workFloor)
        {
            bool active = gameplay && workFloor && snatcher != null && snatcher.IsActive && snatcher.Body != null &&
                !snatcher.IsKilling;
            if (!active) { Fade(_drone, 0f, Time.deltaTime / 2f); return; }
            if (_player != null && snatcher.IsMoving)
            {
                float distance = Vector3.Distance(_player.transform.position, snatcher.Body.position);
                float near = 1f - Mathf.InverseLerp(droneDistance.x, droneDistance.y, distance);
                Fade(_drone, droneVolume * Mathf.Lerp(.2f, 1f, near), Time.deltaTime * .8f);
            }
            else if (!_drone.isPlaying) Fade(_drone, droneVolume * .2f, Time.deltaTime * .8f);
        }

        private void UpdateLullaby(bool gameplay, bool workFloor)
        {
            Transform anchor = gameplay && workFloor && ShiftRunning && marce != null ? marce.LullabyAnchor : null;
            if (anchor == null || marceLullaby == null)
            {
                // Angry: the music box stops dead, then she screams (her own sound).
                if (marce != null && marce.IsAngry) { _lullaby.Stop(); _lullaby.volume = 0f; }
                else Fade(_lullaby, 0f, Time.deltaTime);
                return;
            }
            _lullaby.transform.position = anchor.position + Vector3.up * .8f;
            int ignored = Mathf.Min(marce.TimesIgnored, 6);
            float wow = ignored > 0 ? Mathf.Sin(Time.time * .7f) * .012f : 0f;
            _lullaby.pitch = Mathf.Max(lullabyLowestPitch, 1f - lullabyPitchDropPerIgnore * ignored) + wow;
            Fade(_lullaby, lullabyVolume, Time.deltaTime);
        }

        private void UpdateMoments(bool gameplay, bool workFloor)
        {
            bool quiet = gameplay && workFloor && moments.Length > 0 && shift != null &&
                shift.CurrentPhase == ShiftPhase.IN_PROGRESS && !shift.IsEncounterRunning &&
                SnatcherPowerOutage.Active == null && !HuntOnFloor && !_lullaby.isPlaying &&
                Time.time - _lastCueAt > 20f && Time.timeScale > 0f;
            if (!quiet) return;
            _nextMomentIn -= Time.deltaTime;
            if (_nextMomentIn > 0f) return;
            _nextMomentIn = Random.Range(momentIntervalSeconds.x, momentIntervalSeconds.y);
            int pick = PickOther(moments.Length, _lastMoment);
            _lastMoment = pick;
            if (moments[pick] != null) _moment.PlayOneShot(moments[pick], momentVolume);
        }

        private void WatchEncounters(bool settled, bool workFloor)
        {
            if (hunt != null)
            {
                var phase = hunt.Phase;
                int stage = hunt.EscalationStage;
                if (settled && phase != _lastPhase)
                {
                    if (phase == SmillyChaseEncounter.ChasePhase.Revealing) Play(MusicCue.Reveal);
                    else if (phase == SmillyChaseEncounter.ChasePhase.Capturing ||
                             phase == SmillyChaseEncounter.ChasePhase.Caught) Play(MusicCue.Caught);
                    else if (phase == SmillyChaseEncounter.ChasePhase.Alerted ||
                             (phase == SmillyChaseEncounter.ChasePhase.Chasing &&
                              _lastPhase != SmillyChaseEncounter.ChasePhase.Alerted &&
                              _lastPhase != SmillyChaseEncounter.ChasePhase.BlackFlash)) Play(MusicCue.Spotted);
                }
                if (settled && workFloor && stage > _lastStage)
                    Play(stage >= 2 ? MusicCue.Berserk : MusicCue.SnatcherJoin);
                _lastPhase = phase;
                _lastStage = stage;
            }

            if (snatcher != null)
            {
                bool killing = snatcher.IsKilling;
                if (settled && killing && !_wasKilling) Play(MusicCue.Caught);
                _wasKilling = killing;
            }

            for (int i = 0; i < _abnormals.Length; i++)
            {
                AbnormalEvent abnormal = _abnormals[i];
                bool active = abnormal != null && abnormal.IsActive;
                if (settled && active && !_abnormalWasActive[i] && !(abnormal.Presentation is StalkingAudioAnimation))
                {
                    Duck(.15f, 2.5f);
                    if (Time.time - _lastAbnormalSting >= abnormalStingerGap && Random.value < abnormalStingerChance)
                    {
                        _lastAbnormalSting = Time.time;
                        Play(MusicCue.Abnormal);
                    }
                }
                _abnormalWasActive[i] = active;
            }
        }

        private void HandleFainted(StressChange change)
        {
            // A capture already played its sting; the faint that follows it must not play a second one.
            if (Time.time - _lastCaughtAt > 8f) Play(MusicCue.Caught);
        }

        private void HandleShiftEnded()
        {
            if (_shiftEnded) return;
            _shiftEnded = true;
            _lullaby.Stop();
            _moment.Stop();
            Play(MusicCue.ShiftEnd);
        }

        private void Play(MusicCue cue)
        {
            AudioClip clip = cue switch
            {
                MusicCue.Abnormal or MusicCue.Scare => PickAbnormal(),
                MusicCue.Spotted => spotted,
                MusicCue.Caught => caught,
                MusicCue.SnatcherJoin => snatcherJoin,
                MusicCue.Berserk => berserk,
                MusicCue.Reveal => reveal,
                MusicCue.DaySplash => daySplash,
                MusicCue.ShiftEnd => shiftEnd,
                _ => null
            };
            if (clip == null || Time.time - _lastCueAt < .4f) return;
            _lastCueAt = Time.time;
            // One musical voice at a time: a cue cuts the quiet moment that may be playing.
            _moment.Stop();
            switch (cue)
            {
                case MusicCue.Caught:
                    if (Time.time - _lastCaughtAt < 8f) return;
                    _lastCaughtAt = Time.time;
                    Duck(0f, 4f);
                    break;
                case MusicCue.Scare:
                case MusicCue.Spotted:
                case MusicCue.Reveal:
                    Duck(.35f, 3f);
                    break;
            }
            bool menuCue = cue == MusicCue.DaySplash || cue == MusicCue.ShiftEnd;
            (menuCue ? _cueUnpaused : _cue).PlayOneShot(clip, cueVolume);
        }

        private AudioClip PickAbnormal()
        {
            if (abnormalStingers.Length == 0) return null;
            _lastAbnormal = PickOther(abnormalStingers.Length, _lastAbnormal);
            return abnormalStingers[_lastAbnormal];
        }

        private static int PickOther(int count, int last)
        {
            if (count <= 1) return 0;
            int pick = Random.Range(0, count - 1);
            return pick >= last && last >= 0 ? pick + 1 : pick;
        }

        // Loops start at a random point and only play while they can be heard.
        private static void Fade(AudioSource source, float target, float rate)
        {
            if (source.clip == null) return;
            source.volume = Mathf.MoveTowards(source.volume, target, rate);
            if (source.volume > 0f && !source.isPlaying)
            {
                source.time = Random.Range(0f, source.clip.length * .9f);
                source.Play();
            }
            else if (source.volume <= 0f && target <= 0f && source.isPlaying) source.Stop();
        }
    }
}
