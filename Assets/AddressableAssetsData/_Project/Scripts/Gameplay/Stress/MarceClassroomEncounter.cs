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

        [SerializeField] private GameObject deskBear;
        [SerializeField] private Vector3[] deskBearPositions = System.Array.Empty<Vector3>();
        [SerializeField] private ItemDataSO humbie;
        [SerializeField] private GameObject normalMarce;
        [SerializeField] private GameObject rageMarce;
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
        private GameObject _departingMarce;
        private Transform _marceBear;
        private Coroutine _conversation;
        private PlayerDialogueUI _dialogue;
        private Vector3 _marcePosition;
        private float _marceYaw;
        private bool _spawnReady;
        private bool _rageVisit;
        private float _visitTimer;
        private float _offerTimer;

        private static RunSaveData Run => PlayerDataManager.Instance?.Data?.run;
        private int Day => bootstrapper != null ? bootstrapper.CurrentDay : (Run?.currentDay ?? 1);
        public bool IsComplete => _stage >= Stage.Complete || Run?.marceIntroductionComplete == true;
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
            if ((shift != null && shift.CurrentPhase == ShiftPhase.ENDED) ||
                (stress != null && stress.CurrentLevel == StressLevel.Fainted))
            {
                HidePresentation();
                return;
            }
            if (!IsPlayable) return;
            RemoveDepartingMarceWhenHidden();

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
                    _conversation = StartCoroutine(PlayIntroduction());
                    break;

                case Stage.CarryingBear:
                    if (!inventory.TryConsumeActiveItem(humbie)) return;
                    _stage = Stage.Invitation;
                    if (_marceBear != null) _marceBear.gameObject.SetActive(true);
                    _conversation = StartCoroutine(PlayInvitation());
                    break;

                case Stage.Invitation:
                case Stage.RepeatInvitation:
                    PlayWithMarce();
                    break;
            }
        }

        private IEnumerator PlayIntroduction()
        {
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Chú ơi...", "Marce: Mister..."));
            yield return new WaitForSeconds(1.05f);
            while (!EnsureSpawnPose()) yield return new WaitForSeconds(1f);
            SpawnMarce(normalMarce, false);
            Transform head = _marce != null ? FindChild(_marce, "YMr Head") : null;
            _dialogue = PlayerDialogueUI.ShowWithCameraTargets(head, (Transform)null,
                GameLocalization.Pair("Marce: Con gấu đó là của cháu. Nó tên là Humbie.", "Marce: That's my bear. His name is Humbie."),
                GameLocalization.Pair("Marce: Chú trả Humbie cho cháu được không?", "Marce: Can I have Humbie back, please?"));
            yield return new WaitForSeconds(4f);
            _conversation = null;
        }

        private IEnumerator PlayInvitation()
        {
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Marce: Cảm ơn chú! Chú chơi với cháu một lát được không?", "Marce: Thank you! Will you play with me for a little while?"),
                GameLocalization.Pair("Player: Chú còn phải làm việc...", "Player: I've still got work to do..."),
                GameLocalization.Pair("Marce: Một lát thôi. Năn nỉ chú đó!", "Marce: Just a little while. Pretty please?"));
            yield return new WaitForSeconds(6f);
            _conversation = null;
        }

        private void PlayWithMarce()
        {
            // Commit before broadcasting time or stress, so a save cannot award the encounter twice.
            if (Run is RunSaveData run)
            {
                run.marceIntroductionComplete = true;
                run.marceAcceptedVisits++;
            }
            FinishVisit();
            int relief = Mathf.CeilToInt(stress.CurrentStress * 0.2f);
            shift.TryAdvanceGameMinutes(15f);
            stress.SetStress(stress.CurrentStress - relief, this);
            _dialogue = PlayerDialogueUI.Show(
                GameLocalization.Pair("Player: Được rồi. Chơi một lát thôi nhé.", "Player: All right. Just for a little while."),
                GameLocalization.Pair("Đã chơi với Marce · Giảm 20% stress · +15 phút",
                    "Played with Marce · 20% stress relief · +15 minutes"));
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
            if (_visitTimer > 0f || _departingMarce != null) return;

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

        private void FinishVisit()
        {
            ScheduleNextVisit();
            if (_marce == null) return;

            if (_marce.TryGetComponent(out BoxCollider interactionCollider))
                interactionCollider.enabled = false;
            _departingMarce = _marce;
            _marce = null;
            _marceBear = null;
        }

        private void RemoveDepartingMarceWhenHidden()
        {
            if (_departingMarce == null) return;
            var camera = InventorySystem.Instance?.GetComponentInChildren<Camera>();
            if (camera == null) return;
            Vector3 viewport = camera.WorldToViewportPoint(_departingMarce.transform.position + Vector3.up * 0.7f);
            if (viewport.z > 0f && viewport.x > -0.15f && viewport.x < 1.15f &&
                viewport.y > -0.15f && viewport.y < 1.15f)
                return;

            Destroy(_departingMarce);
            _departingMarce = null;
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
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == childName) return child;
            return null;
        }

        private void OnDisable() => HidePresentation();

        private void HidePresentation()
        {
            if (_conversation != null) StopCoroutine(_conversation);
            _conversation = null;
            if (_dialogue != null) _dialogue.Clear();
            _dialogue = null;
            if (deskBear != null) deskBear.SetActive(false);
            RemoveMarce();
            if (_departingMarce != null)
            {
                _departingMarce.SetActive(false);
                Destroy(_departingMarce);
                _departingMarce = null;
            }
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
