using System;
using System.Collections;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using Random = System.Random;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    public enum SigilReward { CompleteCleanupObjective, StressRelief, SpecialCola, Money }

    /// <summary>
    /// One hand-drawn sigil per shift, stuck on one of the AR QR spots that no QR code uses this shift. Near it, [P] (or E)
    /// opens <see cref="HandSigilPanel"/>; drawing the same symbol with the hand pays its reward once per day.
    /// The symbol is fixed per run and day (seeded), so reloading a save cannot reroll it.
    /// </summary>
    public sealed class HandSigilWall : MonoBehaviour, IInteractable
    {
        [Serializable]
        public sealed class SigilEntry
        {
            public SigilShape shape;
            [Tooltip("Ink with transparent background, for the wall.")]
            public Texture2D decalTexture;
            [Tooltip("The full card shown enlarged on the left of the panel.")]
            public Texture2D cardTexture;
            public SigilReward reward;
        }

        [SerializeField] private ShiftEventChannel shiftEvents;
        [SerializeField] private ShiftTimeManager shift;
        [SerializeField] private Renderer decal;
        [SerializeField, Range(0.15f, 0.6f)] private float size = 0.3f;
        [SerializeField, Min(0.5f)] private float openDistance = 2.5f;
        [Tooltip("How directly the camera must face the sigil for [P] (dot of view and direction).")]
        [SerializeField, Range(0f, 1f)] private float facingDot = 0.6f;
        [SerializeField] private SigilEntry[] entries = Array.Empty<SigilEntry>();
        [Header("Rewards")]
        [SerializeField, Min(0)] private int moneyReward = 1000000;
        [SerializeField] private StressEventDefinition reliefEvent;
        [SerializeField] private GameObject specialColaPrefab;
        [Header("Scene")]
        [SerializeField] private HandSigilPanel panel;
        [SerializeField] private MissionSystem mission;
        [SerializeField] private StressSystem stress;
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private WeepingAngelEncounter snatcher;
        [SerializeField] private SmillyChaseEncounter smilly;
        [SerializeField] private MarceClassroomEncounter marce;
        [SerializeField] private ShopUIController shop;

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");

        private SigilEntry _current;
        private ArQrSpot _spot;
        private MaterialPropertyBlock _block;
        private Transform _viewer;

        public SigilEntry Current => _current;
        public ArQrSpot CurrentSpot => _spot;
        public bool IsShown => _current != null && decal != null && decal.enabled;

        public string InteractionPrompt => IsShown ? GameLocalization.Pair("[P] Vẽ ký hiệu", "[P] Draw the sigil") : string.Empty;
        public float HoldDuration => 0f;
        public void Interact(GameObject interactor) => TryOpen();   // E works too

        private void OnEnable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged += OnPhaseChanged;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.OnHandSigilPressed += OnHandSigilPressed;
        }

        private void OnDisable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged -= OnPhaseChanged;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.OnHandSigilPressed -= OnHandSigilPressed;
        }

        private IEnumerator Start()
        {
            // PlayerInputs may wake after this component.
            if (PlayerInputs.Instance != null)
            {
                PlayerInputs.Instance.OnHandSigilPressed -= OnHandSigilPressed;
                PlayerInputs.Instance.OnHandSigilPressed += OnHandSigilPressed;
            }
            yield return null;   // let the AR QR boards relocate first (they do it in Start)
            Relocate();
        }

        private void OnPhaseChanged(ShiftPhase phase)
        {
            if (phase == ShiftPhase.IN_PROGRESS && isActiveAndEnabled) StartCoroutine(RelocateNextFrame());
        }

        private IEnumerator RelocateNextFrame()
        {
            yield return null;
            Relocate();
        }

        // ── placement ─────────────────────────────────────────────────────────

        /// <summary>Picks today's symbol (seeded by run and day) and a spot that no AR QR code holds.</summary>
        public void Relocate()
        {
            RunSaveData run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            int day = run != null ? Mathf.Max(1, run.currentDay) : 1;
            if (entries == null || entries.Length == 0 || (run != null && run.handSigilSolvedDay == day))
            {
                Hide();
                return;
            }
            var rng = new Random(unchecked((run?.canScheduleSeed ?? 0) * 31 + day * 7919));
            _current = entries[rng.Next(entries.Length)];

            var taken = FindObjectsByType<ArQrBoard>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Select(board => board.CurrentSpot).Where(spot => spot != null).ToList();
            var spots = FindObjectsByType<ArQrSpot>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(spot => !taken.Contains(spot)).OrderBy(spot => spot.name).ToList();
            if (spots.Count == 0)
            {
                Debug.LogWarning("[Hand sigil] No free ArQrSpot for the sigil.", this);
                Hide();
                return;
            }
            _spot = spots[UnityEngine.Random.Range(0, spots.Count)];
            // The spot's +Z points into the surface; the Quad faces -Z, i.e. out of it. Lift it 5 mm against z-fighting.
            transform.SetPositionAndRotation(_spot.transform.position - _spot.transform.forward * 0.005f, _spot.transform.rotation);
            transform.localScale = Vector3.one * size;
            ApplyTexture();
            SetShown(true);
#if UNITY_EDITOR
            Debug.Log($"[Hand sigil] {_current.shape} ({_current.reward}) at spot '{_spot.name}' {_spot.transform.position}", this);
#endif
        }

        private void ApplyTexture()
        {
            if (decal == null || _current == null) return;
            _block ??= new MaterialPropertyBlock();
            decal.GetPropertyBlock(_block);
            if (_current.decalTexture != null)
            {
                _block.SetTexture(BaseMap, _current.decalTexture);
                _block.SetTexture(MainTex, _current.decalTexture);
                _block.SetTexture(EmissionMap, _current.decalTexture);   // the ink glows faintly in the dark
            }
            decal.SetPropertyBlock(_block);
        }

        private void Hide() => SetShown(false);

        private void SetShown(bool shown)
        {
            if (decal != null) decal.enabled = shown;
            foreach (var hit in GetComponentsInChildren<Collider>(true)) hit.enabled = shown;
        }

        // ── opening ───────────────────────────────────────────────────────────

        private void OnHandSigilPressed()
        {
            if (!IsShown || !PlayerFacesSigil()) return;
            TryOpen();
        }

        private bool PlayerFacesSigil()
        {
            Transform view = PlayerLook.Instance != null ? PlayerLook.Instance.PlayerCamera : Camera.main?.transform;
            if (view == null) return false;
            Vector3 toSigil = transform.position - view.position;
            return toSigil.sqrMagnitude <= openDistance * openDistance &&
                   Vector3.Dot(view.forward, toSigil.normalized) >= facingDot;
        }

        /// <summary>Opens the drawing panel if nothing else is going on and the reward is useful now.</summary>
        public bool TryOpen()
        {
            if (!IsShown || panel == null || panel.IsOpen) return false;
            if (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS) return false;
            if (bootstrapper != null && !bootstrapper.CanPauseGameplay) return false;
            if ((snatcher != null && snatcher.IsActive) || (smilly != null && smilly.IsThreatActive) ||
                (marce != null && marce.IsActive) || (shop != null && shop.IsOpen))
                return false;
            if (!RewardUseful())
            {
                PlayerDialogueUI.ShowForSeconds(2.5f, GameLocalization.Pair("Giờ chưa cần đến nó.", "I don't need this right now."));
                return false;
            }
            return panel.Open(this);
        }

        // ── rewards ───────────────────────────────────────────────────────────

        public bool RewardUseful()
        {
            if (_current == null) return false;
            switch (_current.reward)
            {
                case SigilReward.CompleteCleanupObjective: return CleanupTarget(mission) != null;
                case SigilReward.StressRelief: return stress != null && stress.IsReady && stress.CurrentStress > 0 && reliefEvent != null;
                case SigilReward.SpecialCola: return specialColaPrefab != null;
                default: return EconomySystem.Instance != null;
            }
        }

        /// <summary>The visible, unfinished, non-optional cleanup objective with the most work left (lights excluded).</summary>
        public static MissionObjectiveState CleanupTarget(MissionSystem mission)
        {
            if (mission == null || !mission.IsAccepted || mission.AreAllObjectivesCompleted) return null;
            MissionObjectiveState best = null;
            float bestLeft = 0f;
            foreach (var state in mission.ObjectiveStates)
            {
                ObjectiveId id = state.Defintion.ObjectiveId;
                if (id == ObjectiveId.TurnOffLights || id == ObjectiveId.TurnOffCommonAreaLights) continue;
                if (state.IsOptional || !state.IsActive || state.IsCompleted || !mission.IsObjectiveVisible(state)) continue;
                float left = state.Defintion.TargetAmount - state.CurrentProgress;
                if (left > bestLeft) { best = state; bestLeft = left; }
            }
            return best;
        }

        /// <summary>Called by the panel when the drawing matches: pays the reward and hides the sigil for the day.</summary>
        public void Solve()
        {
            if (_current == null) return;
            switch (_current.reward)
            {
                case SigilReward.CompleteCleanupObjective:
                    var target = CleanupTarget(mission);
                    if (target != null) mission.CompleteObjective(target.Defintion.ObjectiveId);
                    break;
                case SigilReward.StressRelief:
                    if (stress != null && reliefEvent != null) stress.ApplyEvent(reliefEvent, this);
                    break;
                case SigilReward.SpecialCola:
                    SpawnSpecialCola();
                    break;
                default:
                    EconomySystem.Instance?.AddMoney(moneyReward, "Hand sigil");
                    break;
            }
            RunSaveData run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            if (run != null) run.handSigilSolvedDay = Mathf.Max(1, run.currentDay);
            Hide();
        }

        /// <summary>Short reward line shown by the panel after a success.</summary>
        public string RewardText()
        {
            if (_current == null) return string.Empty;
            switch (_current.reward)
            {
                case SigilReward.CompleteCleanupObjective: return GameLocalization.Pair("Một việc đã tự xong.", "A task is done for you.");
                case SigilReward.StressRelief: return GameLocalization.Pair("Đầu óc nhẹ hẳn đi.", "Your head feels lighter.");
                case SigilReward.SpecialCola: return GameLocalization.Pair("Có gì đó rơi xuống sàn…", "Something dropped to the floor…");
                default: return "+" + HudStyle.Money(moneyReward);
            }
        }

        private void SpawnSpecialCola()
        {
            if (specialColaPrefab == null) return;
            Vector3 front = transform.position - transform.forward * 0.6f;   // out of the wall
            Vector3 position = Physics.Raycast(front + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore)
                ? hit.point
                : front;
            GameObject can = Instantiate(specialColaPrefab, position + Vector3.up * 0.05f, Quaternion.identity);
            WorldItemPickup pickup = can.GetComponentInChildren<WorldItemPickup>(true);
            if (pickup != null) pickup.AssignRuntimeSaveId(Guid.NewGuid().ToString("N"));
            Collider body = can.GetComponentInChildren<Collider>();
            if (body != null) can.transform.position += Vector3.up * Mathf.Max(0f, position.y - body.bounds.min.y);
        }
    }
}
