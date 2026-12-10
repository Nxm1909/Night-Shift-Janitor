using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DisallowMultipleComponent]
    public sealed partial class MarceClassroomEncounter : MonoBehaviour, IInteractable
    {
        private enum Stage { BearOnDesk, CarryingBear, Invitation, Complete, RepeatInvitation, Farewell, Haunt, Theft }

        private const float RetryDelay = 4f;
        private const int SpawnAttempts = 64;
        private const float SpawnRadiusPerScale = 0.4f;
        private const float SpawnHeightPerScale = 1.44f;
        private const float PlayBlackoutSeconds = 2f;
        private const float PlayBlackoutFadeSeconds = 0.45f;
        private const float IntroductionTurnSeconds = 0.55f;
        private static readonly float[] IntroductionSpawnAngles = { 0f, -20f, 20f, -40f, 40f, -65f, 65f, -80f, 80f };
        private static readonly float[] IntroductionSpawnDistances = { 1.8f, 2.45f, 3.1f, 3.75f };

        [SerializeField] private GameObject deskBear;
        [SerializeField] private ItemDataSO humbie;
        [SerializeField] private GameObject normalMarce;
        [SerializeField] private GameObject rageMarce;
        [FormerlySerializedAs("introductionSfx")]
        [SerializeField] private AudioClip chuckleSfx;
        [SerializeField] private AudioClip spawnGreetingSfx;
        [SerializeField] private AudioClip ignoredSfx;
        [SerializeField] private AudioSource spawnAudio;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private SmillyChaseEncounter blackoutEncounter;
        [SerializeField] private SmillyFirstEntryEncounter classroomSmilly;
        [SerializeField] private StressSystem stress;

        [Header("Classroom Spawn")]
        [SerializeField] private BoxCollider classroomZone;
        [SerializeField, Min(1f)] private float minimumSpawnDistance = 5f;
        [SerializeField, Min(0.1f)] private float modelScale = 2f;

        [Header("Repeat Visits")]
        [Tooltip("Minimum and maximum gameplay seconds between repeat invitations.")]
        [SerializeField] private Vector2 visitDelaySeconds = new(50f, 75f);
        [SerializeField, Min(1f)] private float invitationTimeoutSeconds = 10f;
        [SerializeField, Min(0.1f)] private float farewellSeconds = 2f;
        [Tooltip("Daily cap shared by repeat invitations and scares. The classroom introduction is separate.")]
        [SerializeField, Min(1)] private int maxSpawnsPerDay = 3;
        [Tooltip("Humbie waits on the desk (Marce's introduction) from this day of the run on.")]
        [SerializeField, Min(1)] private int introductionDay = 2;
        [Tooltip("Invitations ignored before Marce enters Rage.")]
        [SerializeField, Min(1)] private int refusalsBeforeRage = 2;

        [Header("Rage Scares")]
        [Tooltip("Total ignored invitations in the run before Marce starts scaring the player.")]
        [SerializeField, Min(1)] private int refusalsBeforeScares = 6;
        [Tooltip("Gameplay seconds between the starts of two scares, when a safe spot is available.")]
        [SerializeField, Min(0.1f)] private float scareSpawnIntervalSeconds = 10f;
        [SerializeField, Min(0.1f)] private float scareVisibleSeconds = 1.5f;
        [SerializeField, Min(0)] private int scareStress = 8;

        private Stage _stage;
        private GameObject _marce;
        private Transform _marceBear;
        private Coroutine _conversation;
        private PlayerDialogueUI _dialogue;
        private PlayerController _controlledPlayer;
        private NavMeshPath _spawnPath;
        private Vector3 _marcePosition;
        private float _marceYaw;
        private bool _spawnReady;
        private bool _rageVisit;
        private float _visitTimer;
        private float _offerTimer;
        private float _nextSpawnAttemptTime;
        private AbnormalEventDirector _cloudDirector;

        private static RunSaveData Run => PlayerDataManager.Instance?.Data?.run;
        private int Day => bootstrapper != null ? bootstrapper.CurrentDay : (Run?.currentDay ?? 1);
        public bool IsComplete => _stage >= Stage.Invitation || Run?.marceIntroductionComplete == true;
        public bool IsActive => (_stage == Stage.Theft || IsPlayable) && _stage != Stage.BearOnDesk && _stage != Stage.Complete;
        internal bool BlocksSmilly => isActiveAndEnabled && (_conversation != null || _stage == Stage.Invitation ||
            (!BlackoutStarted && (_stage == Stage.Theft ||
                (_stage == Stage.CarryingBear && InventorySystem.Instance != null &&
                    IsPlayerInClassroom(InventorySystem.Instance.transform)))));
        public bool IsAngry => _stage == Stage.Haunt || _stage == Stage.Theft ||
            (_rageVisit && (_stage == Stage.RepeatInvitation || _stage == Stage.Farewell));
        /// <summary>Where the music box plays from: Marce while she is calm, else Humbie waiting on the desk.</summary>
        public Transform LullabyAnchor => IsAngry ? null
            : _marce != null && _marce.activeInHierarchy ? _marce.transform
            : _stage == Stage.BearOnDesk && deskBear != null && deskBear.activeInHierarchy ? deskBear.transform : null;
        public bool HasBeenIgnored => Run != null && Run.marceDeclinedVisits + Run.marceMissedVisits > 0;
        public int TimesIgnored => Run != null ? Run.marceDeclinedVisits + Run.marceMissedVisits : 0;
        private GameObject VisitingMarce => _rageVisit && rageMarce != null ? rageMarce : normalMarce;
        private bool BlackoutStarted => blackoutEncounter != null && blackoutEncounter.HasBlackoutThisShift;
        private bool IsPlayable => (shift == null || shift.CanStartEncounter(this)) && SnatcherPowerOutage.Active == null && isActiveAndEnabled && Time.timeScale > 0f &&
            shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS && !BlackoutStarted &&
            (bootstrapper == null || bootstrapper.IsGameplayActive) && stress != null &&
            stress.IsReady && stress.CurrentLevel != StressLevel.Fainted;

        /// <summary>Cloud ON requests a rage scare; OFF dismisses an active rage visit.</summary>
        public bool SetCloudAbnormalActive(bool active, out string rejectionReason)
        {
            rejectionReason = null;
            if (!active)
            {
                if (_stage == Stage.Theft)
                {
                    rejectionReason = "Recover the missing equipment to finish Marce's visit.";
                    return false;
                }
                if (IsAngry)
                {
                    HidePresentation();
                    ScheduleNextVisit();
                }
                return true;
            }
            if (IsAngry) return true;
            if (!IsPlayable)
            {
                rejectionReason = "Marce requires an active, unpaused shift and a ready player.";
                return false;
            }
            if (!IsComplete || _stage != Stage.Complete || _conversation != null)
            {
                rejectionReason = "Finish the Marce introduction or current conversation first.";
                return false;
            }
            if (rageMarce == null || normalMarce == null || InventorySystem.Instance == null)
            {
                rejectionReason = "Marce models or player inventory are unavailable.";
                return false;
            }
            var chase = NightShiftJanitor.Core.SceneLookup.Find<SmillyChaseEncounter>();
            if (chase != null && chase.IsActive)
            {
                rejectionReason = "Smilly chase is already active.";
                return false;
            }
            var director = NightShiftJanitor.Core.SceneLookup.Find<AbnormalEventDirector>();
            if (director != null && !director.TryReserveExternalEncounter(this, out rejectionReason))
                return false;
            if (!TryFindSpawn(InventorySystem.Instance.transform))
            {
                director?.ReleaseExternalEncounter(this);
                rejectionReason = "No safe Marce spawn is available near the player.";
                return false;
            }
            _cloudDirector = director;
            _stage = Stage.Haunt;
            _offerTimer = scareVisibleSeconds;
            _visitTimer = Mathf.Max(0f, scareSpawnIntervalSeconds - scareVisibleSeconds);
            SpawnMarce(rageMarce, true);
            stress.SetStress(stress.CurrentStress + scareStress, this);
            return true;
        }

        public float HoldDuration => 0.35f;
        public string InteractionPrompt
        {
            get
            {
                if (_stage == Stage.Theft) return TheftPrompt;
                if (!IsPlayable || _conversation != null) return string.Empty;
                return _stage switch
                {
                    Stage.BearOnDesk when !IsComplete => GameLocalization.Pair("[E] Nhặt Humbie", "[E] Pick up Humbie"),
                    Stage.CarryingBear when InventorySystem.Instance?.ActiveItemData == humbie =>
                        GameLocalization.Pair("[E] Trả Humbie cho Marce", "[E] Give Humbie back to Marce"),
                    Stage.CarryingBear => GameLocalization.Pair("Chọn Humbie trong túi đồ để trả gấu", "Equip Humbie from your inventory to return him"),
                    Stage.RepeatInvitation => GameLocalization.Pair("Giữ [E] để nói chuyện với Marce", "Hold [E] to talk to Marce"),
                    _ => string.Empty
                };
            }
        }

        private void Update()
        {
            RestoreConversationLookPose();
            if ((shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && !bootstrapper.IsGameplayActive) ||
                (stress != null && stress.CurrentLevel == StressLevel.Fainted))
            {
                HidePresentation();
                return;
            }
            if (_stage == Stage.Theft)
            {
                if (Time.timeScale > 0f) UpdateTheft();
                return;
            }
            if (_stage == Stage.Invitation)
            {
                if (_conversation == null && Time.timeScale > 0f && InventorySystem.Instance != null &&
                    (_marce != null || EnsureInvitationSpawnPose()))
                {
                    if (_marce == null) SpawnMarce(normalMarce, true);
                    _conversation = StartCoroutine(PlayInvitation(InventorySystem.Instance));
                }
                return;
            }
            if (BlackoutStarted)
            {
                if (_controlledPlayer == null &&
                    (_marce != null || _conversation != null || (deskBear != null && deskBear.activeSelf)))
                    HidePresentation();
                return;
            }
            if (!IsPlayable) return;

            if (_stage == Stage.BearOnDesk && IsComplete)
                ScheduleNextVisit();
            bool showBear = !IsComplete && _stage == Stage.BearOnDesk && Day >= introductionDay;
            if (deskBear != null && deskBear.activeSelf != showBear)
                deskBear.SetActive(showBear);
            if (_conversation != null) return;

            switch (_stage)
            {
                case Stage.CarryingBear:
                    if (_marce == null && InventorySystem.Instance != null)
                        _conversation = StartCoroutine(PlayIntroduction(InventorySystem.Instance.transform));
                    break;
                case Stage.Complete:
                    AdvanceVisitTimer();
                    break;
                case Stage.RepeatInvitation:
                    if (_marce == null)
                    {
                        if (!EnsureSpawnPose()) break;
                        SpawnMarce(VisitingMarce, true);
                    }
                    _offerTimer -= Time.deltaTime;
                    if (_offerTimer <= 0f) MissVisit();
                    break;
                case Stage.Farewell:
                case Stage.Haunt:
                    _offerTimer -= Time.deltaTime;
                    if (_offerTimer <= 0f)
                    {
                        bool wasScare = _stage == Stage.Haunt;
                        if (!wasScare) SayIgnored();
                        RemoveMarce();
                        ScheduleNextVisit(wasScare ? _visitTimer : null);
                    }
                    break;
            }
        }

        public void Interact(GameObject interactor)
        {
            if (_stage == Stage.Theft)
            {
                InteractWithTheft(interactor);
                return;
            }
            if (!IsPlayable || _conversation != null || interactor == null ||
                !interactor.TryGetComponent(out InventorySystem inventory))
                return;

            switch (_stage)
            {
                case Stage.BearOnDesk:
                    if (IsComplete || deskBear == null || normalMarce == null || humbie == null) return;
                    if (!inventory.TryAddItemToHand(humbie))
                    {
                        PlayerDialogueUI.ShowThought(GameLocalization.Pair("Túi đồ đầy rồi.", "My inventory is full."));
                        return;
                    }
                    NightShiftJanitor.Audio.GameSfx.PlayPickup(humbie.PickupSfx, deskBear.transform.position);
                    _stage = Stage.CarryingBear;
                    deskBear.SetActive(false);
                    classroomSmilly?.YieldToMarce();
                    _conversation = StartCoroutine(PlayIntroduction(interactor.transform));
                    break;

                case Stage.CarryingBear:
                    if (_marce == null || !inventory.TryConsumeActiveItem(humbie)) return;
                    _stage = Stage.Invitation;
                    if (Run is RunSaveData run) run.marceIntroductionComplete = true;
                    if (_marceBear != null) _marceBear.gameObject.SetActive(true);
                    _conversation = StartCoroutine(PlayInvitation(inventory));
                    break;

                case Stage.RepeatInvitation:
                    if (IsPlayerInClassroom(interactor.transform) ||
                        (blackoutEncounter?.PlayerOnHuntFloor == true && _marce != null &&
                            Near(interactor.transform, _marce.transform.position, 4f)))
                        _conversation=StartCoroutine(PlayInvitation(inventory));
                    break;
            }
        }

        private IEnumerator PlayIntroduction(Transform player)
        {
            BeginMarceConversation(player.GetComponent<PlayerController>());
            _dialogue = PlayerDialogueUI.ShowThought(
                GameLocalization.Pair("Cái gì đây? Gấu bông à?", "What's this? A teddy bear?"));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Đấy là bạn của cháu, Humbie.", "Marce: That's my friend, Humbie."));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;

            while (player != null && !TryFindIntroductionSpawn(player))
                yield return new WaitForSeconds(0.25f);
            if (player == null)
            {
                ReleasePlayer();
                _conversation = null;
                yield break;
            }
            SpawnMarce(normalMarce, false);

            Transform head = FindChild(_marce, "Ymr-Head");
            Vector3 focus = head != null && head.TryGetComponent(out Renderer face)
                ? face.bounds.center
                : _marcePosition + Vector3.up * (modelScale * 1.1f);
            PlayerLook look = player.GetComponent<PlayerLook>();
            if (look != null)
            {
                look.FocusOn(focus, IntroductionTurnSeconds);
                yield return _marceCinematic.Wait(IntroductionTurnSeconds);
            }

            _dialogue = PlayerDialogueUI.ShowConversation(
                (GameLocalization.Pair("Cái quái? Nhóc chui từ đâu ra vậy?", "What the hell? Where did you come from, kid?"), IsPlayer: true),
                (GameLocalization.Pair("Marce: Cháu là Marce. Chú cho cháu xin lại Humbie nhé.",
                    "Marce: I'm Marce. Can I have Humbie back, please?"), IsPlayer: false));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            _dialogue = null;
            // Giving Humbie back is the next step of this same encounter. Do not
            // start the inter-encounter recovery window between these two steps.
            ReleasePlayer(finishEncounter:false);
            _conversation = null;
        }

        private IEnumerator PlayInvitation(InventorySystem inventory)
        {
            yield return InvitationDialogue(inventory,false);
        }

        private void PlayWithMarce(InventorySystem inventory, bool completeVisit = true)
        {
            // Commit before broadcasting time or stress, so a save cannot award the encounter twice.
            if (Run is RunSaveData run)
            {
                run.marceAcceptedVisits++;
            }
            PlayMarceSound(chuckleSfx);
            int relief = Mathf.CeilToInt(stress.CurrentStress * 0.2f);
            stress.SetStress(stress.CurrentStress - relief, this);
            shift.TryAdvanceGameMinutes(15f);
            _conversation = StartCoroutine(PlayRestFeedback(inventory,completeVisit));
        }

        private IEnumerator PlayRestFeedback(InventorySystem inventory,bool completeVisit)
        {
            _controlledPlayer = inventory.GetComponent<PlayerController>();
            _controlledPlayer?.LockScriptedControls(this,true);
            _dialogue = PlayerDialogueUI.ShowBlackout(PlayBlackoutSeconds, PlayBlackoutFadeSeconds, RemoveMarce,
                GameLocalization.Pair(
                    "(Chơi với con bé một lúc, thấy nhẹ người hơn. Quay lại làm việc thôi.)",
                    "(Playing with her for a bit took the edge off. Back to work.)"));
            while (_dialogue != null && _dialogue.IsPlaying) yield return null;
            if(completeVisit)ScheduleNextVisit();
            _dialogue = null;
            ReleasePlayer();
            _conversation = null;
        }

        private void ReleasePlayer(bool finishEncounter=true)
        {
            if(_departureDoor)_departureDoor.MarceAccess=_departureDoorAccess;_departureDoor=null;IsDeparting=false;
            shift?.SetCinematicPaused(this,false);
            _marceCinematic?.Dispose(); _marceCinematic=null;
            if(finishEncounter)shift?.EndEncounter(this);
            _conversationHud?.Dispose();_conversationHud=null;
            _controlledPlayer?.UnlockScriptedControls(this);
            _controlledPlayer = null;
        }

        private void RefuseVisit()
        {
            RecordRejection(false);
            SetFarewell();
        }
        private void MissVisit()
        {
            RecordRejection(true);
            SetFarewell();
        }
        private void SetFarewell()
        {
            _stage = Stage.Farewell;
            _offerTimer = farewellSeconds;
            if (_marce != null && _marce.TryGetComponent(out BoxCollider interactionCollider))interactionCollider.enabled=false;
        }
        private void RecordRejection(bool ignored)
        {
            RunSaveData run = Run;
            int day = Day;
            if (run != null)
            {
                bool wasRage = RageUnlocked(run);
                if(ignored)run.marceMissedVisits++;else run.marceDeclinedVisits++;
                if (run.marceRefusalDay != day)
                {
                    run.marceRefusalDay = day;
                    run.marceRefusalsThatDay = 0;
                }
                run.marceRefusalsThatDay++;
                run.marceRageUnlocked = wasRage || RageUnlocked(run);
            }

            PlayerDialogueUI.ShowWarning(GameLocalization.Pair("Thiện cảm của Marce đang giảm dần","Marce is growing less fond of you."));
        }

        private void SayIgnored()
        {
            PlayMarceSound(ignoredSfx);
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Chắc là không rồi.", "Marce: I guess not."));
        }

        private void AdvanceVisitTimer()
        {
            RunSaveData run = Run;
            int day = Day;
            if (run != null)
            {
                if (run.marceSpawnDay != day)
                {
                    run.marceSpawnDay = day;
                    // Older saves counted refusals but did not record the daily number of appearances.
                    run.marceSpawnsThatDay = run.marceRefusalDay == day ? run.marceRefusalsThatDay : 0;
                }
                if (run.marceSpawnsThatDay >= maxSpawnsPerDay) return;
            }
            _visitTimer = Mathf.Max(0f, _visitTimer - Time.deltaTime);
            if (_visitTimer > 0f) return;

            if (RageUnlocked(run) && !run.marceTheftTriggered && HasTheftLayout)
            {
                if (TryStartTheft())
                {
                    run.marceTheftTriggered = true;
                    run.marceSpawnsThatDay++;
                }
                else _visitTimer = RetryDelay;
                return;
            }

            if (InventorySystem.Instance == null || !TryFindSpawn(InventorySystem.Instance.transform))
            {
                _visitTimer = RetryDelay;
                return;
            }

            if (run != null) run.marceSpawnsThatDay++;
            if (!HasTheftLayout && ScaresUnlocked(run))
            {
                _stage = Stage.Haunt;
                _offerTimer = scareVisibleSeconds;
                _visitTimer = Mathf.Max(0f, scareSpawnIntervalSeconds - scareVisibleSeconds);
                SpawnMarce(rageMarce, true);
                stress.SetStress(stress.CurrentStress + scareStress, this);
                return;
            }
            _stage = Stage.RepeatInvitation;
            _offerTimer = invitationTimeoutSeconds;
            _rageVisit = RageUnlocked(run);
            SpawnMarce(VisitingMarce, true);
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Chú ơi, chú chơi với cháu tiếp đi!", "Marce: Mister, come play with me again!"),
                GameLocalization.Pair("Marce: Một lát thôi mà, chú ơi.", "Marce: Just for a little while, please."));
        }

        private bool ScaresUnlocked(RunSaveData run) => rageMarce != null && run != null &&
            (long)run.marceDeclinedVisits + run.marceMissedVisits >= refusalsBeforeScares;

        // Older saves still record the last day's refusals even if the day has already advanced.
        private bool RageUnlocked(RunSaveData run) => run != null &&
            (run.marceRageUnlocked || run.marceRefusalsThatDay >= refusalsBeforeRage ||
             (HasTheftLayout && (long)run.marceDeclinedVisits+run.marceMissedVisits >= refusalsBeforeRage));

        private void ScheduleNextVisit(float? waitSeconds = null)
        {
            _stage = Stage.Complete;
            _spawnReady = false;
            _rageVisit = false;
            _offerTimer = 0f;
            _nextSpawnAttemptTime = 0f;
            _visitTimer = waitSeconds ?? (!HasTheftLayout && ScaresUnlocked(Run) ? scareSpawnIntervalSeconds :
                Random.Range(Mathf.Max(0.1f, visitDelaySeconds.x), Mathf.Max(0.1f, visitDelaySeconds.x, visitDelaySeconds.y)));
        }

        private bool EnsureSpawnPose()
        {
            if (Time.time < _nextSpawnAttemptTime || InventorySystem.Instance == null) return false;
            if (TryFindSpawn(InventorySystem.Instance.transform, reuseSavedPose: true)) return true;
            _nextSpawnAttemptTime = Time.time + 1f;
            return false;
        }

        private bool EnsureInvitationSpawnPose()
        {
            // The first meeting can save a spot closer to the player than later visits allow.
            if (_spawnReady && classroomZone != null &&
                TryGetClassroomFloor(_marcePosition, classroomZone.bounds.min.y, out Vector3 floor))
            {
                _marcePosition = floor;
                return true;
            }

            return EnsureSpawnPose();
        }

        private bool TryFindIntroductionSpawn(Transform player)
        {
            if (classroomZone == null || !classroomZone.enabled || !classroomZone.gameObject.activeInHierarchy)
                return false;

            var controller = player.GetComponent<CharacterController>();
            Vector3 feet = player.position;
            if (controller != null) feet.y = controller.bounds.min.y;
            Vector3 back = -Vector3.ProjectOnPlane(player.forward, Vector3.up).normalized;
            float roomBottom = classroomZone.bounds.min.y;
            Vector3 chest = Vector3.up * (SpawnHeightPerScale * modelScale * 0.5f);

            foreach (float angle in IntroductionSpawnAngles)
            {
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * back;
                foreach (float distance in IntroductionSpawnDistances)
                {
                    if (!TryGetClassroomFloor(feet + direction * distance, roomBottom, out Vector3 floor))
                        continue;

                    if (Physics.Linecast(feet + chest, floor + chest,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        continue;

                    _marcePosition = floor;
                    _marceYaw = Quaternion.LookRotation(-direction).eulerAngles.y;
                    _spawnReady = true;
                    return true;
                }
            }
            return false;
        }

        private bool IsPlayerInClassroom(Transform player)
        {
            var controller = player.GetComponent<CharacterController>();
            return IsInsideClassroom(controller != null ? controller.bounds.center : player.position);
        }

        private bool IsInsideClassroom(Vector3 position)
        {
            if (classroomZone == null || !classroomZone.enabled || !classroomZone.gameObject.activeInHierarchy)
                return false;
            Vector3 local = classroomZone.transform.InverseTransformPoint(position);
            return new Bounds(classroomZone.center, classroomZone.size).Contains(local);
        }

        private bool TryFindSpawn(Transform player, bool reuseSavedPose = false)
        {
            bool aroundPlayer = blackoutEncounter?.IsFinalLightSweep == true && blackoutEncounter.PlayerOnHuntFloor;
            if (!aroundPlayer && !IsPlayerInClassroom(player)) return false;
            Bounds room = classroomZone.bounds;
            var controller = player.GetComponent<CharacterController>();
            Vector3 playerFeet = player.position;
            if (controller != null) playerFeet.y = controller.bounds.min.y;
            bool playerOnNavMesh = NavMesh.SamplePosition(playerFeet, out var playerNav, 1.25f, NavMesh.AllAreas);
            if (!playerOnNavMesh && !aroundPlayer) return false;
            _spawnPath ??= new NavMeshPath();

            float floorHeight = aroundPlayer ? playerFeet.y : room.min.y;
            if (reuseSavedPose && _spawnReady && TryGetSpawnFloor(_marcePosition, floorHeight,
                    playerFeet, playerNav.position, null, out var savedFloor, aroundPlayer))
            {
                _marcePosition = savedFloor;
                return true;
            }

            _spawnReady = false;
            Camera camera = player.GetComponentInChildren<Camera>();
            for (int i = 0; i < SpawnAttempts; i++)
            {
                Vector3 candidate;
                if (aroundPlayer)
                {
                    Vector2 offset = Random.insideUnitCircle.normalized *
                        Random.Range(minimumSpawnDistance, minimumSpawnDistance + 6f);
                    candidate = playerFeet + new Vector3(offset.x, 0f, offset.y);
                    if (NavMesh.SamplePosition(candidate, out var nearby, 2f, NavMesh.AllAreas) &&
                        Mathf.Abs(nearby.position.y - playerFeet.y) <= 0.6f)
                        candidate = nearby.position;
                }
                else
                    candidate = new Vector3(Random.Range(room.min.x, room.max.x), room.min.y,
                        Random.Range(room.min.z, room.max.z));
                if (!TryGetSpawnFloor(candidate, floorHeight, playerFeet, playerNav.position, camera, out var floor,
                        aroundPlayer)) continue;

                _marcePosition = floor;
                Vector3 towardsPlayer = Vector3.ProjectOnPlane(player.position - floor, Vector3.up);
                _marceYaw = Quaternion.LookRotation(towardsPlayer).eulerAngles.y;
                _spawnReady = true;
                return true;
            }
            return false;
        }

        private bool TryGetSpawnFloor(Vector3 candidate, float roomBottom, Vector3 playerFeet,
            Vector3 playerNav, Camera camera, out Vector3 ground, bool aroundPlayer = false)
        {
            ground = default;
            if (!TryGetSpawnSurface(candidate, roomBottom, out Vector3 floor, aroundPlayer))
                return false;

            Vector3 offset = Vector3.ProjectOnPlane(floor - playerFeet, Vector3.up);
            if (offset.sqrMagnitude < minimumSpawnDistance * minimumSpawnDistance)
                return false;

            if (camera != null)
            {
                Vector3 view = camera.WorldToViewportPoint(floor + Vector3.up * (SpawnHeightPerScale * modelScale * 0.5f));
                if (view.z > 0f && view.x >= -0.1f && view.x <= 1.1f && view.y >= -0.15f && view.y <= 1.15f)
                    return false;
            }

            // Keep off-screen spawns in sight once the player turns around. An open classroom
            // doorway can pass this check, while a wall or a closed door blocks it.
            if (aroundPlayer)
            {
                if (Mathf.Abs(floor.y - playerFeet.y) > 0.6f ||
                    offset.sqrMagnitude > Mathf.Pow(minimumSpawnDistance + 7f, 2f) ||
                    Physics.Linecast(playerFeet + Vector3.up * 1.45f, floor + Vector3.up * (SpawnHeightPerScale * modelScale * 0.6f),
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
                ground = floor;
                return true;
            }

            if (!NavMesh.SamplePosition(floor, out var floorNav, 0.35f, NavMesh.AllAreas) ||
                Mathf.Abs(floorNav.position.y - floor.y) > 0.25f ||
                !NavMesh.CalculatePath(playerNav, floorNav.position, NavMesh.AllAreas, _spawnPath) ||
                _spawnPath.status != NavMeshPathStatus.PathComplete)
                return false;

            foreach (Vector3 corner in _spawnPath.corners)
                if (!IsValidSpawnArea(corner + Vector3.up * 0.15f, aroundPlayer)) return false;

            ground = floor;
            return true;
        }

        private bool IsValidSpawnArea(Vector3 point, bool aroundPlayer) =>
            aroundPlayer ? blackoutEncounter.IsOnHuntFloor(point) : IsInsideClassroom(point);

        private bool TryGetClassroomFloor(Vector3 candidate, float roomBottom, out Vector3 ground) =>
            TryGetSpawnSurface(candidate, roomBottom, out ground);

        private bool TryGetSpawnSurface(Vector3 candidate, float roomBottom, out Vector3 ground, bool aroundPlayer = false)
        {
            ground = default;
            // Probe only the bottom of the room so furniture surfaces cannot serve as spawn floor.
            var probe = new Vector3(candidate.x, roomBottom + 0.55f, candidate.z);
            if (!Physics.Raycast(probe, Vector3.down, out var floor, aroundPlayer ? 1f : 0.65f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.8f ||
                !IsValidSpawnArea(floor.point + Vector3.up * 0.15f, aroundPlayer) || !IsStandingSpaceClear(floor.point))
                return false;

            ground = floor.point;
            return true;
        }

        private bool IsStandingSpaceClear(Vector3 ground)
        {
            float radius = SpawnRadiusPerScale * modelScale;
            return !Physics.CheckCapsule(ground + Vector3.up * (radius + 0.04f),
                ground + Vector3.up * (SpawnHeightPerScale * modelScale - radius), radius,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        private void SpawnMarce(GameObject prefab, bool showBear, bool playGreeting = true)
        {
            if (_marce != null || prefab == null) return;
            _marce = Instantiate(prefab, _marcePosition, Quaternion.Euler(0f, _marceYaw, 0f));
            _marce.transform.localScale = Vector3.one * modelScale;
            _marce.transform.SetParent(transform, true);
            _marceBear = FindChild(_marce, "Hmb");
            if (_marceBear != null) _marceBear.gameObject.SetActive(showBear);

            var body = FindChild(_marce, "YMr-Body");
            if (body != null && body.TryGetComponent(out Renderer renderer))
            {
                Bounds bounds = renderer.bounds;
                _marce.transform.position += Vector3.up * (_marcePosition.y - bounds.min.y);
            }
            NightShiftJanitor.Core.SceneLookup.Find<RoomLightingRegions>()?.RegisterMovingObject(_marce);
            if (playGreeting) PlayMarceSound(spawnGreetingSfx);
            if (_stage == Stage.Haunt) return;
            _marce.layer = LayerMask.NameToLayer("Interactable");
            var hitbox = _marce.AddComponent<BoxCollider>();
            hitbox.isTrigger = true;
            hitbox.center = _marce.transform.InverseTransformPoint(
                _marcePosition + Vector3.up * (0.72f * _marce.transform.lossyScale.y));
            hitbox.size = new Vector3(0.8f, 1.44f, 0.65f);
        }

        private void PlayMarceSound(AudioClip clip)
        {
            if (spawnAudio == null || clip == null) return;

            spawnAudio.transform.position = _marcePosition + Vector3.up * (0.72f * modelScale);
            spawnAudio.spatialBlend = 1f;
            spawnAudio.rolloffMode = AudioRolloffMode.Linear;
            spawnAudio.minDistance = 2f;
            spawnAudio.maxDistance = 45f;
            spawnAudio.dopplerLevel = 0f;
            spawnAudio.spread = 0f;
            spawnAudio.clip = clip;
            spawnAudio.volume = 0.65f;
            spawnAudio.Play();
        }

        private static Transform FindChild(GameObject root, string childName)
        {
            if (root == null) return null;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (string.Equals(child.name, childName, System.StringComparison.OrdinalIgnoreCase)) return child;
            return null;
        }

        private void OnDisable() => HidePresentation();

        private void HidePresentation()
        {
            RestoreConversationLookPose();
            _conversationLookWeight = 0;
            IsDeparting=false;
            HideTheftPresentation();
            ReleasePlayer();
            if (spawnAudio != null && spawnAudio.isPlaying) spawnAudio.Stop();
            if (_conversation != null) StopCoroutine(_conversation);
            _conversation = null;
            if (_dialogue != null) _dialogue.Clear();
            _dialogue = null;
            if (deskBear != null) deskBear.SetActive(false);
            RemoveMarce();
        }

        private void RemoveMarce()
        {
            if(spawnAudio&&searchCallSfx&&spawnAudio.clip==searchCallSfx)spawnAudio.Stop();
            _cloudDirector?.ReleaseExternalEncounter(this);
            _cloudDirector = null;
            if (_marce != null)
            {
                _marce.SetActive(false);
                Destroy(_marce);
            }
            _marce = null;
            _marceBear = null;
        }

        public void ResetEncounter()
        {
            HidePresentation();
            _stage = Stage.BearOnDesk;
            _marcePosition = Vector3.zero;
            _marceYaw = 0f;
            _spawnReady = false;
            _rageVisit = false;
            _visitTimer = 0f;
            _offerTimer = 0f;
            _nextSpawnAttemptTime = 0f;
            ClearTheftState();
        }

        public MarceGameSaveData CaptureSaveData(string encounterId) => new MarceGameSaveData
        {
            encounterId = encounterId,
            classroomStage = (int)_stage,
            classroomMarcePosition = _marcePosition,
            classroomMarceYaw = _marceYaw,
            classroomSpawnReady = _spawnReady,
            classroomVisitTimer = _visitTimer,
            classroomOfferTimer = Mathf.Max(0f, _offerTimer),
            classroomRageVisit = _rageVisit,
            theftRoomIndex = _theftRoomIndex,
            stolenItemId = _stolenItemId,
            stolenRuntimeId = _stolenRuntimeId,
            theftCluePosition = _theftCluePosition,
            theftClueFound = _theftClueFound,
            theftQuestionAsked = _theftQuestionAsked,
            theftPlayed = _theftPlayed,
            theftInvitationRemaining=Mathf.Max(0,_theftIgnoreRemaining)
        };

        public static bool CanRestore(MarceGameSaveData data) =>
            data.classroomStage >= (int)Stage.BearOnDesk && data.classroomStage <= (int)Stage.Theft &&
            (data.classroomStage != (int)Stage.Theft || IsValidTheftSave(data)) &&
            float.IsFinite(data.classroomMarcePosition.x) && float.IsFinite(data.classroomMarcePosition.y) &&
            float.IsFinite(data.classroomMarcePosition.z) && float.IsFinite(data.classroomMarceYaw) &&
            float.IsFinite(data.classroomVisitTimer) && data.classroomVisitTimer >= 0f &&
            float.IsFinite(data.theftInvitationRemaining) && data.theftInvitationRemaining >= 0f &&
            float.IsFinite(data.classroomOfferTimer) && data.classroomOfferTimer >= 0f;

        public void Restore(MarceGameSaveData data)
        {
            _stage = (Stage)data.classroomStage;
            if (_stage >= Stage.Invitation && Run is RunSaveData run)
                run.marceIntroductionComplete = true;
            _marcePosition = data.classroomMarcePosition;
            _marceYaw = data.classroomMarceYaw;
            _spawnReady = data.classroomSpawnReady || _marcePosition != Vector3.zero;
            _visitTimer = data.classroomVisitTimer;
            _offerTimer = data.classroomOfferTimer;
            _rageVisit = data.classroomRageVisit;
            if (_stage == Stage.Theft) RestoreTheftState(data);
            if (_stage == Stage.Haunt) ScheduleNextVisit(_offerTimer + _visitTimer);
            else if (_stage == Stage.Farewell || (_stage == Stage.Complete && _visitTimer <= 0f)) ScheduleNextVisit();
        }
    }
}
