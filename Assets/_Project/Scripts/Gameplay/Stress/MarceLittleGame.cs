using System;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;
using UnityEngine.Video;
using System.Collections;
using NightShiftJanitor.UI;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    public sealed class MarceLittleGame : MonoBehaviour
    {
        [SerializeField] private string encounterId = "marce-classroom-game";
        [SerializeField] private MarceClassroomEncounter classroomEncounter;
        [Tooltip("Index zero is the one-time guide and first angry spawn. Indices 1-6 are subsequent normal positions.")]
        [SerializeField] private GameObject[] characters = new GameObject[7];
        [SerializeField] private LightSwitchInteract classroomSwitch;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private StressSystem stress;
        [SerializeField] private AbnormalEventDirector abnormalDirector;
        [SerializeField] private AudioSource sfxSource;
        [SerializeField] private AudioClip chuckleSfx;
        [SerializeField] private AudioClip angrySfx;
        [SerializeField] private AudioClip gruntingSfx;
        [SerializeField] private VideoClip deathVideo;
        [SerializeField] private Material deathVideoMaterial;
        [SerializeField, Min(0.1f)] private float angrySpawnDelay = 2.2f;
        [SerializeField] private Vector2 spawnDelay = new Vector2(4f, 6f);
        [SerializeField, Min(0.1f)] private float searchSeconds = 4f;
        [SerializeField] private Transform player;
        [SerializeField, Min(0.1f)] private float tutorialDistance = 3f;

        private string _notification;
        private float _notificationRemaining;
        private bool _cloudSuppressed;
        private Coroutine _sadJumpscare;
        private Coroutine _angryDeath;
        public bool CanShowNotification => classroomEncounter == null && CanPlay && (IsMarceDayAvailable() || _state.sad || _state.angry);
        public float NotificationAlpha => _notificationRemaining > 0f ? Mathf.Clamp01(_notificationRemaining / 0.8f) : 0f;
        public string NotificationText
        {
            get
            {
                if (!_state.angry && _state.successes == 0 && _state.misses == 0 &&
                    _state.visibleIndices.Contains(0) && player != null &&
                    Vector3.Distance(player.position, characters[0].transform.position) <= tutorialDistance)
                    return "hãy nói chuyện với cô ấy";
                return _notificationRemaining > 0f ? _notification : string.Empty;
            }
        }

        private MarceGameSaveData _state = new MarceGameSaveData();
        public string EncounterId => encounterId;
        public bool IsAngry => classroomEncounter != null ? classroomEncounter.IsAngry : _state.angry;
        public bool IsComplete => classroomEncounter != null ? classroomEncounter.IsComplete : _state.completed;
        public bool IsActive => classroomEncounter != null ? classroomEncounter.IsActive : _state.started && !_state.completed && !_state.sad;
        public bool IsCloudAbnormalActive => classroomEncounter != null ? classroomEncounter.IsAngry : _state.cloudTriggered && _state.angry;
        public int SuccessCount => _state.successes;
        public int MissCount => _state.misses;
        public int VisibleCount => _state.visibleIndices.Count;
        private bool CanPlay => isActiveAndEnabled && shift != null &&
            shift.CurrentPhase == ShiftPhase.IN_PROGRESS &&
            (bootstrapper == null || bootstrapper.IsGameplayActive) && Time.timeScale > 0f &&
            stress != null && stress.IsReady && stress.CurrentLevel != StressLevel.Fainted;

        private void Awake()
        {
            if (sfxSource == null) sfxSource = GetComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.loop = false;
            ResetEncounter();
        }

        private void OnEnable()
        {
            if (classroomSwitch != null) classroomSwitch.LightsChanged += OnLightsChanged;
        }

        private void OnDisable()
        {
            if (classroomSwitch != null) classroomSwitch.LightsChanged -= OnLightsChanged;
            if (sfxSource != null) sfxSource.Stop();
            ReleaseExternalReservation();
            StopPresentationRoutines();
        }

        private void Start()
        {
            if (classroomEncounter != null) return;
            if (player == null)
            {
                var controller = NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Core.PlayerController>();
                if (controller != null) player = controller.transform;
            }
            var unique = new HashSet<GameObject>(characters);
            if (characters.Length != 7 || unique.Count != 7 || unique.Contains(null) ||
                classroomSwitch == null || shift == null || stress == null || chuckleSfx == null || angrySfx == null || gruntingSfx == null)
            {
                Debug.LogError("[Marce] Assign seven distinct characters, classroom switch, shift, stress and both SFX.", this);
                enabled = false;
            }
        }

        private void OnLightsChanged(bool on)
        {
            if (on && shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS)
                _state.lightsUnlocked = true;
        }

        private void Update()
        {
            if (classroomEncounter != null) return;
            if (shift != null && shift.CurrentPhase == ShiftPhase.ENDED)
            {
                HideAll();
                if (sfxSource != null) sfxSource.Stop();
                ReleaseExternalReservation();
                return;
            }
            if (stress != null && stress.CurrentLevel == StressLevel.Fainted)
            {
                ReleaseExternalReservation();
                return;
            }
            if (!CanPlay || _cloudSuppressed) return;
            if (!IsMarceDayAvailable() && !_state.sad && !_state.angry)
            {
                HideAll();
                ReleaseExternalReservation();
                return;
            }
            if (classroomSwitch != null && classroomSwitch.LightsOn) _state.lightsUnlocked = true;
            Advance(Time.deltaTime);
        }

        // Called only with gameplay time: pause, menus and pre-shift never consume timers.
        private void Advance(float seconds)
        {
            if (_cloudSuppressed || !_state.lightsUnlocked || seconds <= 0f) return;
            _notificationRemaining = Mathf.Max(0f, _notificationRemaining - seconds);
            if (_state.completed || _state.sad) return;
            if (!_state.started)
            {
                _state.started = true;
                ScheduleSpawn();
                return;
            }
            if (!_state.angry && _state.visibleIndices.Count == 1)
            {
                _state.searchRemaining = Mathf.Max(0f, _state.searchRemaining - seconds);
                if (_state.searchRemaining > 0f) return;
                Vector3 missedPosition = characters[_state.visibleIndices[0]].transform.position;
                foreach (int visibleIndex in _state.visibleIndices)
                {
                    SetInteraction(visibleIndex, false);
                    NightShiftJanitor.Utilities.ModelFadeOut.Hide(characters[visibleIndex]);
                }
                _state.visibleIndices.Clear();
                _state.misses++;
                if (_state.misses >= 3)
                {
                    RunSaveData run = PlayerDataManager.Instance?.Data?.run;
                    if (!_state.sad && !_state.angry)
                    {
                        _state.sad = true;
                        if (run != null) run.marceSadEvents = Mathf.Max(0, run.marceSadEvents) + 1;
                    }
                    if (run != null && run.marceSadEvents >= 3)
                    {
                        _state.angry = true;
                        Notify("Marce đã giận", 2.5f);
                        Play(angrySfx, missedPosition);
                        _angryDeath = StartCoroutine(PlayAngryDeathAfterNotice());
                    }
                    else
                    {
                        Notify("Marce đã buồn", 3.5f);
                        _sadJumpscare = StartCoroutine(PlaySadJumpscare());
                    }
                }
                else Notify($"Bạn vừa bỏ lỡ điều gì đó ({_state.misses}/3)");
                if (!_state.sad) ScheduleSpawn();
                return;
            }
            _state.spawnRemaining = Mathf.Max(0f, _state.spawnRemaining - seconds);
            if (_state.spawnRemaining <= 0f) Spawn();
        }

        private void ScheduleSpawn()
        {
            _state.spawnRemaining = _state.angry ? angrySpawnDelay : UnityEngine.Random.Range(spawnDelay.x, spawnDelay.y);
        }

        private bool IsMarceDayAvailable()
        {
            RunSaveData run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            if (run == null) return !Application.isPlaying;

            if (run.marceAppearanceDay <= 0)
                run.marceAppearanceDay = UnityEngine.Random.Range(1, 6);

            return run.currentDay == run.marceAppearanceDay && run.marceSadEvents == 0;
        }

        private void Spawn()
        {
            if (!IsMarceDayAvailable() || _state.sad || _state.completed) return;
            var available = new List<int>();
            int limit = _state.angry ? characters.Length : Math.Min(7, characters.Length);
            for (int i = _state.hasSpawned && !_state.angry ? 1 : 0; i < limit; i++)
                if (characters[i] != null && !_state.visibleIndices.Contains(i)) available.Add(i);
            if (available.Count == 0) return;
            int index = (!_state.hasSpawned || (_state.angry && _state.visibleIndices.Count == 0)) && available.Contains(0)
                ? 0 : available[UnityEngine.Random.Range(0, available.Count)];
            _state.hasSpawned = true;
            _state.visibleIndices.Add(index);
            characters[index].SetActive(true);
            SetInteraction(index, !_state.angry);
            _state.searchRemaining = searchSeconds;
            Play(_state.angry ? gruntingSfx : chuckleSfx, characters[index].transform.position);
            Notify(_state.angry ? "Marce đã giận" : "có gì đó vừa xuất hiện", 2f);
            // Commit presentation/state before SetStress, which can trigger game-over immediately.
            if (_state.angry) ScheduleSpawn();
            if (_state.angry && _state.visibleIndices.Count >= 7)
            {
                _state.completed = true;
                ReleaseExternalReservation();
                var effects = NightShiftJanitor.Core.SceneLookup.Find<StressEffectsController>();
                if (effects == null || !effects.PlayMarcileDeath(deathVideo, deathVideoMaterial))
                    Debug.LogError("[Marcile] Assign the death video, green-screen material and stress effects controller.", this);
            }
            else if (!_state.angry) stress.SetStress(stress.CurrentStress + 5, this);
        }

        public bool CanInteract(int index) => classroomEncounter == null && CanPlay && IsMarceDayAvailable() && !_state.sad && !_state.angry && !_state.completed &&
            _state.visibleIndices.Contains(index);

        public bool TryDismiss(int index)
        {
            if (!CanInteract(index)) return false;
            _state.visibleIndices.Remove(index);
            SetInteraction(index, false);
            NightShiftJanitor.Utilities.ModelFadeOut.Hide(characters[index]);
            _state.successes++;
            _state.searchRemaining = 0f;
            _state.completed = _state.successes >= 5;
            _notificationRemaining = 0f;
            if (sfxSource != null) sfxSource.Stop();
            if (!_state.completed) ScheduleSpawn();
            stress.SetStress(stress.CurrentStress - 5, this);
            return true;
        }

        public bool SetCloudAbnormalActive(bool active, out string rejectionReason)
        {
            rejectionReason = null;
            if (classroomEncounter != null)
                return classroomEncounter.SetCloudAbnormalActive(active, out rejectionReason);
            if (!active)
            {
                ResetEncounter();
                _cloudSuppressed = true;
                return true;
            }

            if (IsCloudAbnormalActive) return true;
            if (!CanPlay)
            {
                rejectionReason = !isActiveAndEnabled ? "Marce component is disabled."
                    : shift == null || shift.CurrentPhase != ShiftPhase.IN_PROGRESS ? "Shift is not in progress."
                    : bootstrapper != null && !bootstrapper.IsGameplayActive ? "Gameplay session is inactive."
                    : Time.timeScale <= 0f ? "Gameplay is paused."
                    : stress == null || !stress.IsReady ? "Stress system is not ready."
                    : "Player is fainted.";
                return false;
            }
            if (!IsMarceDayAvailable())
            {
                rejectionReason = "Marce is not scheduled for this day or has already become sad.";
                return false;
            }
            if (_state.completed)
            {
                rejectionReason = "Marce encounter is already complete.";
                return false;
            }
            if (characters == null || characters.Length != 7 || Array.Exists(characters, character => character == null))
            {
                rejectionReason = "Marce requires all seven character references.";
                return false;
            }
            SmillyChaseEncounter chase = NightShiftJanitor.Core.SceneLookup.Find<SmillyChaseEncounter>();
            if (chase != null && chase.IsActive)
            {
                rejectionReason = "Smilly chase is already active.";
                return false;
            }
            if (abnormalDirector != null && !abnormalDirector.TryReserveExternalEncounter(this, out rejectionReason))
                return false;

            if (_state.angry)
            {
                _cloudSuppressed = false;
                _state.cloudTriggered = true;
                return true;
            }

            HideAll();
            _cloudSuppressed = false;
            _state.visibleIndices.Clear();
            _state.started = true;
            _state.lightsUnlocked = true;
            _state.angry = true;
            _state.cloudTriggered = true;
            _state.spawnRemaining = angrySpawnDelay;
            _state.searchRemaining = 0f;
            _notificationRemaining = 0f;
            if (sfxSource != null) sfxSource.Stop();
            Play(angrySfx, transform.position);
            return true;
        }

        private void ReleaseExternalReservation()
        {
            abnormalDirector?.ReleaseExternalEncounter(this);
        }

        private void SetInteraction(int index, bool interactable)
        {
            foreach (MarceInteractable target in characters[index].GetComponentsInChildren<MarceInteractable>(true))
            {
                target.enabled = interactable;
                if (target.TryGetComponent<Collider>(out var collider)) collider.enabled = interactable;
            }
        }

        private void HideAll()
        {
            foreach (GameObject character in characters)
                if (character != null) character.SetActive(false);
        }

        private void Notify(string message, float duration = 5f)
        {
            _notification = message;
            _notificationRemaining = duration;
        }

        private void Play(AudioClip clip, Vector3 position)
        {
            if (sfxSource == null || clip == null) return;
            // A dedicated child source can follow the spawn without moving the character group.
            if (sfxSource.transform != transform) sfxSource.transform.position = position;
            sfxSource.PlayOneShot(clip);
        }

        public void ResetEncounter()
        {
            ReleaseExternalReservation();
            StopPresentationRoutines();
            _cloudSuppressed = false;
            _state = new MarceGameSaveData { encounterId = encounterId };
            if (classroomEncounter != null) classroomEncounter.ResetEncounter();
            _notification = string.Empty;
            _notificationRemaining = 0f;
            HideAll();
            if (sfxSource != null) sfxSource.Stop();
        }

        public MarceGameSaveData CaptureSaveData() => classroomEncounter != null
            ? classroomEncounter.CaptureSaveData(encounterId)
            : new MarceGameSaveData
        {
            encounterId = encounterId, lightsUnlocked = _state.lightsUnlocked, started = _state.started,
            hasSpawned = _state.hasSpawned,
            angry = _state.angry, sad = _state.sad, cloudTriggered = _state.cloudTriggered, completed = _state.completed, successes = _state.successes,
            misses = _state.misses, spawnRemaining = _state.spawnRemaining,
            searchRemaining = _state.searchRemaining, visibleIndices = new List<int>(_state.visibleIndices)
        };

        public bool CanRestoreSaveData(MarceGameSaveData data)
        {
            if (classroomEncounter != null)
                return data != null && data.encounterId == encounterId && MarceClassroomEncounter.CanRestore(data) &&
                    classroomEncounter.CanRestoreTheftLayout(data);
            if (data == null || data.encounterId != encounterId || data.visibleIndices == null ||
                data.successes < 0 || data.successes > 5 || data.misses < 0 || data.misses > 3 ||
                (data.angry && !data.cloudTriggered && data.misses != 3) ||
                (!data.angry && !data.sad && !data.cloudTriggered && data.misses == 3) ||
                (data.sad && data.misses != 3) || (data.angry && data.successes >= 5) ||
                !FiniteTimer(data.spawnRemaining) || !FiniteTimer(data.searchRemaining) ||
                (!data.angry && data.visibleIndices.Count > 1) ||
                (data.started && !data.lightsUnlocked) ||
                (!data.started && (data.visibleIndices.Count > 0 || data.successes > 0 || data.misses > 0)) ||
                data.completed != (data.successes == 5 || (data.angry && data.visibleIndices.Count == 7))) return false;
            var indices = new HashSet<int>();
            foreach (int index in data.visibleIndices)
                if (index < 0 || index >= characters.Length || (!data.angry && index >= 7) ||
                    characters[index] == null || !indices.Add(index)) return false;
            return true;
        }

        private static bool FiniteTimer(float timer) => !float.IsNaN(timer) && !float.IsInfinity(timer) && timer >= 0f;

        private IEnumerator PlaySadJumpscare()
        {
            yield return new WaitForSeconds(3.5f);
            yield return new WaitForSeconds(UnityEngine.Random.Range(2f, 5f));
            if (CanPlay) NightShiftJanitor.Core.SceneLookup.Find<RushJumpscareOverlay>()?.Play();
            _sadJumpscare = null;
        }

        private IEnumerator PlayAngryDeathAfterNotice()
        {
            yield return new WaitForSeconds(2.5f);
            if (CanPlay)
            {
                StressEffectsController effects = NightShiftJanitor.Core.SceneLookup.Find<StressEffectsController>();
                if (effects == null || !effects.PlayMarcileDeath(deathVideo, deathVideoMaterial))
                    Debug.LogError("[Marcile] Assign the death video, green-screen material and stress effects controller.", this);
            }
            _angryDeath = null;
        }

        private void StopPresentationRoutines()
        {
            if (_sadJumpscare != null) StopCoroutine(_sadJumpscare);
            if (_angryDeath != null) StopCoroutine(_angryDeath);
            _sadJumpscare = null;
            _angryDeath = null;
        }

        public bool RestoreSaveData(MarceGameSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            ResetEncounter();
            if (classroomEncounter != null)
            {
                classroomEncounter.Restore(data);
                return true;
            }
            _state = new MarceGameSaveData
            {
                encounterId = encounterId, lightsUnlocked = data.lightsUnlocked, started = data.started,
                hasSpawned = data.hasSpawned || data.successes > 0 || data.misses > 0 || data.visibleIndices.Count > 0,
                angry = data.angry, sad = data.sad, cloudTriggered = data.cloudTriggered, completed = data.completed, successes = data.successes, misses = data.misses,
                spawnRemaining = data.spawnRemaining, searchRemaining = data.searchRemaining,
                visibleIndices = new List<int>(data.visibleIndices)
            };
            foreach (int index in _state.visibleIndices)
            {
                characters[index].SetActive(true);
                SetInteraction(index, !_state.angry);
            }
            // Stress is restored independently by GameplaySaveBridge; never add it or replay SFX here.
            return true;
        }
    }
}
