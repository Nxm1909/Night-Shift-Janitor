using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DisallowMultipleComponent]
    public sealed class MarceClassroomEncounter : MonoBehaviour, IInteractable
    {
        private enum Stage { BearOnDesk, CarryingBear, Invitation, Complete, RepeatInvitation, Farewell, Haunt }

        private const float RetryDelay = 4f;
        private const float SpawnRadius = 0.38f;
        private const float PlayBlackoutSeconds = 2f;

        [SerializeField] private GameObject deskBear;
        [SerializeField] private Vector3[] deskBearPositions = System.Array.Empty<Vector3>();
        [SerializeField] private ItemDataSO humbie;
        [SerializeField] private GameObject normalMarce;
        [SerializeField] private GameObject rageMarce;
        [SerializeField] private AudioClip introductionSfx;
        [SerializeField] private AudioClip rageSfx;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private StressSystem stress;

        [Header("Repeat Visits")]
        [Tooltip("Minimum and maximum gameplay seconds between repeat invitations.")]
        [SerializeField] private Vector2 visitDelaySeconds = new(50f, 75f);
        [SerializeField, Min(1f)] private float invitationTimeoutSeconds = 10f;
        [SerializeField, Min(0.1f)] private float farewellSeconds = 2f;
        [Tooltip("Daily cap shared by repeat invitations and scares. The classroom introduction is separate.")]
        [SerializeField, Min(1)] private int maxSpawnsPerDay = 3;
        [Tooltip("Invitations ignored today before the next invitation uses the Rage model.")]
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
        private PlayerInteraction _playerInteraction;
        private Vector3 _marcePosition;
        private float _marceYaw;
        private bool _spawnReady;
        private bool _rageVisit;
        private float _visitTimer;
        private float _offerTimer;

        private static RunSaveData Run => PlayerDataManager.Instance?.Data?.run;
        private int Day => bootstrapper != null ? bootstrapper.CurrentDay : (Run?.currentDay ?? 1);
        public bool IsComplete => _stage >= Stage.Invitation || Run?.marceIntroductionComplete == true;
        public bool IsActive => IsPlayable && _stage != Stage.BearOnDesk && _stage != Stage.Complete;
        public bool IsAngry => _stage == Stage.Haunt ||
            (_rageVisit && (_stage == Stage.RepeatInvitation || _stage == Stage.Farewell));
        private GameObject VisitingMarce => _rageVisit && rageMarce != null ? rageMarce : normalMarce;
        private bool IsPlayable => isActiveAndEnabled && Time.timeScale > 0f &&
            shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS &&
            (bootstrapper == null || bootstrapper.IsGameplayActive) && stress != null &&
            stress.IsReady && stress.CurrentLevel != StressLevel.Fainted;

        public float HoldDuration => 0.35f;
        public string InteractionPrompt
        {
            get
            {
                if (!IsPlayable || _conversation != null) return string.Empty;
                return _stage switch
                {
                    Stage.BearOnDesk when !IsComplete => GameLocalization.Pair("[E] Nhặt Humbie", "[E] Pick up Humbie"),
                    Stage.CarryingBear when InventorySystem.Instance?.ActiveItemData == humbie =>
                        GameLocalization.Pair("[E] Trả Humbie cho Marce", "[E] Give Humbie back to Marce"),
                    Stage.CarryingBear => GameLocalization.Pair("Chọn Humbie trong túi đồ để trả gấu", "Equip Humbie from your inventory to return him"),
                    Stage.Invitation => GameLocalization.Pair("[E] Chơi với Marce", "[E] Play with Marce"),
                    Stage.RepeatInvitation => GameLocalization.Pair("[E] Chơi cùng", "[E] Play together"),
                    _ => string.Empty
                };
            }
        }

        private void Update()
        {
            if ((shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) ||
                (bootstrapper != null && !bootstrapper.IsGameplayActive) ||
                (stress != null && stress.CurrentLevel == StressLevel.Fainted))
            {
                HidePresentation();
                return;
            }
            if (!IsPlayable) return;

            if (_stage == Stage.BearOnDesk && IsComplete)
                ScheduleNextVisit();
            bool showBear = !IsComplete && _stage == Stage.BearOnDesk;
            if (deskBear != null && deskBear.activeSelf != showBear)
            {
                if (showBear && deskBearPositions.Length > 0)
                {
                    var random = new System.Random(unchecked(Day * 7919));
                    deskBear.transform.localPosition = deskBearPositions[random.Next(deskBearPositions.Length)];
                }
                deskBear.SetActive(showBear);
            }
            if (_conversation != null) return;

            switch (_stage)
            {
                case Stage.CarryingBear:
                    if (_marce == null && InventorySystem.Instance != null)
                        _conversation = StartCoroutine(PlayIntroduction(InventorySystem.Instance));
                    break;
                case Stage.Invitation:
                    if (_marce == null && EnsureSpawnPose())
                        SpawnMarce(normalMarce, _stage == Stage.Invitation);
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
                    if (_offerTimer <= 0f) RefuseVisit();
                    break;
                case Stage.Farewell:
                case Stage.Haunt:
                    _offerTimer -= Time.deltaTime;
                    if (_offerTimer <= 0f)
                    {
                        bool wasScare = _stage == Stage.Haunt;
                        RemoveMarce();
                        ScheduleNextVisit(wasScare ? _visitTimer : null);
                    }
                    break;
            }
        }

        public void Interact(GameObject interactor)
        {
            if (!IsPlayable || _conversation != null || interactor == null ||
                !interactor.TryGetComponent(out InventorySystem inventory))
                return;

            switch (_stage)
            {
                case Stage.BearOnDesk:
                    if (IsComplete || deskBear == null || normalMarce == null || humbie == null) return;
                    if (!inventory.TryAddItemToHand(humbie))
                    {
                        PlayerDialogueUI.Show(GameLocalization.Pair("Túi đồ đầy rồi.", "My inventory is full."));
                        return;
                    }
                    _stage = Stage.CarryingBear;
                    deskBear.SetActive(false);
                    _conversation = StartCoroutine(PlayIntroduction(inventory));
                    break;

                case Stage.CarryingBear:
                    if (_marce == null || !inventory.TryConsumeActiveItem(humbie)) return;
                    _stage = Stage.Invitation;
                    if (Run is RunSaveData run) run.marceIntroductionComplete = true;
                    ReleasePlayer();
                    if (_marceBear != null) _marceBear.gameObject.SetActive(true);
                    _conversation = StartCoroutine(PlayInvitation());
                    break;

                case Stage.Invitation:
                case Stage.RepeatInvitation:
                    PlayWithMarce(inventory);
                    break;
            }
        }

        private IEnumerator PlayIntroduction(InventorySystem inventory)
        {
            TargetPlayer(inventory);
            _dialogue = PlayerDialogueUI.ShowForSeconds(1.75f,
                GameLocalization.Pair("Cái gì đây? Gấu bông à?", "What's this? A teddy bear?"));
            yield return new WaitForSeconds(1.75f);
            while (!EnsureSpawnPose()) yield return new WaitForSeconds(1f);
            SpawnMarce(normalMarce, false);
            _controlledPlayer?.LockScriptedControls(this);
            if (introductionSfx != null) AudioSource.PlayClipAtPoint(introductionSfx, _marcePosition, 0.55f);
            _dialogue = PlayerDialogueUI.ShowForSeconds(1.9f,
                GameLocalization.Pair("Marce: Đấy là bạn của cháu, Humbie.", "Marce: That's my friend, Humbie."));
            yield return new WaitForSeconds(1.9f);

            Transform head = FindChild(_marce, "Ymr-Head");
            Vector3 focus = head != null && head.TryGetComponent(out Renderer face)
                ? face.bounds.center : _marcePosition + Vector3.up * 1.5f;
            _controlledPlayer?.GetComponent<PlayerLook>()?.FocusOn(focus, 0.55f);
            yield return new WaitForSeconds(0.55f);
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Cái quái? Nhóc chui từ đâu ra vậy?", "What the hell? Where did you come from, kid?"),
                GameLocalization.Pair("Marce: Cháu là Marce. Chú cho cháu xin lại Humbie nhé.",
                    "Marce: I'm Marce. Can I have Humbie back, please?"));
            yield return new WaitForSeconds(4f);
            _dialogue = null;
            _playerInteraction?.SetTemporaryTarget(this);
            _conversation = null;
        }

        private IEnumerator PlayInvitation()
        {
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Cảm ơn chú! Chú chơi với cháu một lát được không?", "Marce: Thank you! Will you play with me for a little while?"),
                GameLocalization.Pair("Player: Chú còn phải làm việc...", "Player: I've still got work to do..."),
                GameLocalization.Pair("Marce: Một lát thôi. Năn nỉ chú đó!", "Marce: Just a little while. Pretty please?"));
            yield return new WaitForSeconds(6f);
            _dialogue = null;
            _conversation = null;
        }

        private void PlayWithMarce(InventorySystem inventory)
        {
            // Commit before broadcasting time or stress, so a save cannot award the encounter twice.
            if (Run is RunSaveData run)
            {
                run.marceAcceptedVisits++;
            }
            ScheduleNextVisit();
            int relief = Mathf.CeilToInt(stress.CurrentStress * 0.2f);
            stress.SetStress(stress.CurrentStress - relief, this);
            shift.TryAdvanceGameMinutes(15f);
            _conversation = StartCoroutine(PlayRestFeedback(inventory));
        }

        private IEnumerator PlayRestFeedback(InventorySystem inventory)
        {
            TargetPlayer(inventory);
            _controlledPlayer?.LockScriptedControls(this);
            _dialogue = PlayerDialogueUI.ShowBlackout(PlayBlackoutSeconds,
                GameLocalization.Pair(
                    "Bạn đã dành 1 ít thời gian với con bé, bạn cảm thấy tốt hơn và dường như đã sẵn sàng trở lại với cộng việc",
                    "You spent a little time with her. You feel better and ready to get back to work."));
            RemoveMarce();
            yield return new WaitForSeconds(PlayBlackoutSeconds);
            _dialogue = null;
            ReleasePlayer();
            _conversation = null;
        }

        private void TargetPlayer(InventorySystem inventory)
        {
            _controlledPlayer = inventory.GetComponent<PlayerController>();
            _playerInteraction = inventory.GetComponent<PlayerInteraction>();
            _playerInteraction?.SetTemporaryTarget(this);
        }

        private void ReleasePlayer()
        {
            _controlledPlayer?.UnlockScriptedControls(this);
            _controlledPlayer = null;
            _playerInteraction?.ClearTemporaryTarget(this);
            _playerInteraction = null;
        }

        private void RefuseVisit()
        {
            RunSaveData run = Run;
            int day = Day;
            if (run != null)
            {
                run.marceDeclinedVisits++;
                if (run.marceRefusalDay != day)
                {
                    run.marceRefusalDay = day;
                    run.marceRefusalsThatDay = 0;
                }
                run.marceRefusalsThatDay++;
            }

            _stage = Stage.Farewell;
            _offerTimer = farewellSeconds;
            if (_marce != null && _marce.TryGetComponent(out BoxCollider interactionCollider))
                interactionCollider.enabled = false;
            _dialogue = PlayerDialogueUI.ShowForSeconds(farewellSeconds,
                GameLocalization.Pair("Marce: ... Thôi vậy.", "Marce: ... Never mind, then."));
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

            if (InventorySystem.Instance == null || !TryFindSpawn(InventorySystem.Instance.transform))
            {
                _visitTimer = RetryDelay;
                return;
            }

            if (run != null) run.marceSpawnsThatDay++;
            if (ScaresUnlocked(run))
            {
                _stage = Stage.Haunt;
                _offerTimer = scareVisibleSeconds;
                _visitTimer = Mathf.Max(0f, scareSpawnIntervalSeconds - scareVisibleSeconds);
                SpawnMarce(rageMarce, true);
                if (rageSfx != null) AudioSource.PlayClipAtPoint(rageSfx, _marcePosition, 0.7f);
                stress.SetStress(stress.CurrentStress + scareStress, this);
                return;
            }
            _stage = Stage.RepeatInvitation;
            _offerTimer = invitationTimeoutSeconds;
            _rageVisit = run != null && run.marceRefusalDay == day &&
                run.marceRefusalsThatDay >= refusalsBeforeRage;
            SpawnMarce(VisitingMarce, true);
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Chú ơi, chú chơi với cháu tiếp đi!", "Marce: Mister, come play with me again!"),
                GameLocalization.Pair("Marce: Một lát thôi mà, chú ơi.", "Marce: Just for a little while, please."));
        }

        private bool ScaresUnlocked(RunSaveData run) => rageMarce != null && run != null &&
            (long)run.marceDeclinedVisits + run.marceMissedVisits >= refusalsBeforeScares;

        private void ScheduleNextVisit(float? waitSeconds = null)
        {
            _stage = Stage.Complete;
            _spawnReady = false;
            _rageVisit = false;
            _offerTimer = 0f;
            _visitTimer = waitSeconds ?? (ScaresUnlocked(Run) ? scareSpawnIntervalSeconds :
                Random.Range(Mathf.Max(0.1f, visitDelaySeconds.x), Mathf.Max(0.1f, visitDelaySeconds.x, visitDelaySeconds.y)));
        }

        private bool EnsureSpawnPose() => (_spawnReady && IsStandingSpaceClear(_marcePosition)) ||
            (InventorySystem.Instance != null && TryFindSpawn(InventorySystem.Instance.transform));

        private bool TryFindSpawn(Transform player)
        {
            var controller = player.GetComponent<CharacterController>();
            float feet = controller != null ? controller.bounds.min.y : player.position.y;
            var camera = player.GetComponentInChildren<Camera>();
            Vector3 forward = Vector3.ProjectOnPlane(camera != null ? camera.transform.forward : player.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(player.forward, Vector3.up);
            Vector3 origin = new Vector3(player.position.x, feet, player.position.z);
            float angleOffset = Random.Range(-15f, 15f);
            for (int i = 0; i < 12; i++)
            {
                float angle = angleOffset + (i % 5 - 2) * 24f;
                Vector3 direction = Quaternion.AngleAxis(angle, Vector3.up) * -forward.normalized;
                float distance = 1.7f + 0.48f * (i % 3);
                Vector3 candidate = origin + direction * distance;
                if (Physics.SphereCast(origin + direction * 0.62f + Vector3.up * 0.95f,
                    0.16f, direction, out _, distance - 0.62f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                if (!Physics.Raycast(candidate + Vector3.up * 0.55f, Vector3.down, out var floor,
                    1.05f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                    floor.normal.y < 0.8f || Mathf.Abs(floor.point.y - feet) > 0.4f || !IsStandingSpaceClear(floor.point))
                    continue;

                _marcePosition = floor.point;
                _marceYaw = Quaternion.LookRotation(-direction).eulerAngles.y;
                _spawnReady = true;
                return true;
            }
            return false;
        }

        private bool IsStandingSpaceClear(Vector3 ground)
        {
            float scale = Mathf.Max(1f, normalMarce != null ? normalMarce.transform.localScale.y : 1f,
                rageMarce != null ? rageMarce.transform.localScale.y : 1f);
            float radius = SpawnRadius * scale;
            return !Physics.CheckCapsule(ground + Vector3.up * (radius + 0.04f),
                ground + Vector3.up * (1.38f * scale), radius,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        private void SpawnMarce(GameObject prefab, bool showBear)
        {
            if (_marce != null || prefab == null) return;
            _marce = Instantiate(prefab, _marcePosition, Quaternion.Euler(0f, _marceYaw, 0f));
            _marce.transform.SetParent(transform, true);
            _marceBear = FindChild(_marce, "Hmb");
            if (_marceBear != null) _marceBear.gameObject.SetActive(showBear);

            var body = FindChild(_marce, "YMr-Body");
            if (body != null && body.TryGetComponent(out Renderer renderer))
            {
                Bounds bounds = renderer.bounds;
                _marce.transform.position += Vector3.up * (_marcePosition.y - bounds.min.y);
            }
            if (_stage == Stage.Haunt) return;
            _marce.layer = LayerMask.NameToLayer("Interactable");
            var hitbox = _marce.AddComponent<BoxCollider>();
            hitbox.isTrigger = true;
            hitbox.center = _marce.transform.InverseTransformPoint(
                _marcePosition + Vector3.up * (0.72f * _marce.transform.lossyScale.y));
            hitbox.size = new Vector3(0.8f, 1.44f, 0.65f);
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
            ReleasePlayer();
            if (_conversation != null) StopCoroutine(_conversation);
            _conversation = null;
            if (_dialogue != null) _dialogue.Clear();
            _dialogue = null;
            if (deskBear != null) deskBear.SetActive(false);
            RemoveMarce();
        }

        private void RemoveMarce()
        {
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
            classroomRageVisit = _rageVisit
        };

        public static bool CanRestore(MarceGameSaveData data) =>
            data.classroomStage >= (int)Stage.BearOnDesk && data.classroomStage <= (int)Stage.Haunt &&
            float.IsFinite(data.classroomMarcePosition.x) && float.IsFinite(data.classroomMarcePosition.y) &&
            float.IsFinite(data.classroomMarcePosition.z) && float.IsFinite(data.classroomMarceYaw) &&
            float.IsFinite(data.classroomVisitTimer) && data.classroomVisitTimer >= 0f &&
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
            if (_stage == Stage.Haunt) ScheduleNextVisit(_offerTimer + _visitTimer);
            else if (_stage == Stage.Farewell || (_stage == Stage.Complete && _visitTimer <= 0f)) ScheduleNextVisit();
        }
    }
}
