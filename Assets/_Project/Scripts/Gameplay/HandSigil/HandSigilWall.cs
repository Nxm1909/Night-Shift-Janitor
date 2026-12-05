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
    /// One hand-drawn sigil per shift, stuck on one of the AR QR spots that no QR code uses this shift. Looking at it, [E]
    /// opens <see cref="HandSigilPanel"/> any time (like the AR QR code); drawing the same symbol with the hand pays its reward once per day.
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

        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");

        private SigilEntry _current;
        private ArQrSpot _spot;
        private MaterialPropertyBlock _block;
        private Transform _viewer;

        public SigilEntry Current => _current;
        public ArQrSpot CurrentSpot => _spot;
        /// <summary>Side of the square decal on the wall, in metres.</summary>
        public float Size => size;
        public bool IsShown => _current != null && decal != null && decal.enabled;

        public string InteractionPrompt => IsShown ? GameLocalization.Pair("[E] Vẽ ký hiệu", "[E] Draw the sigil") : string.Empty;
        public float HoldDuration => 0f;
        public void Interact(GameObject interactor) => TryOpen();

        private void OnEnable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged += OnPhaseChanged;
        }

        private void OnDisable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged -= OnPhaseChanged;
        }

        private IEnumerator Start()
        {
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
            // The spot's +Z points into the surface; the Quad faces -Z, i.e. out of it. Spots are placed by hand and some
            // sit a little inside the wall (the QR board still shows there, a flat decal does not), so snap onto the
            // surface actually found in front and lift it 1 cm against z-fighting.
            transform.localScale = Vector3.one * size;
            transform.SetPositionAndRotation(SurfacePoint(_spot.transform) - _spot.transform.forward * SurfaceLift,
                _spot.transform.rotation);
            ApplyTexture();
            SetShown(true);
#if UNITY_EDITOR
            Debug.Log($"[Hand sigil] {_current.shape} ({_current.reward}) at spot '{_spot.name}' {_spot.transform.position}", this);
#endif
        }

        const float SurfaceLift = 0.01f;
        const float SurfaceSearch = 0.5f;
        private static readonly RaycastHit[] SurfaceHits = new RaycastHit[16];

        /// <summary>
        /// The visible surface under the spot: rays from 0.5 m in front of the spot, through its centre and near its four
        /// corners, along +Z. The outermost hit wins so no part of the decal ends up behind the wall. Falls back to the
        /// spot itself when nothing is hit (a wall without a collider).
        /// </summary>
        private Vector3 SurfacePoint(Transform spot)
        {
            Vector3 into = spot.forward, centre = spot.position;
            float half = size * 0.4f;
            Vector3 right = spot.right * half, up = spot.up * half;
            float outermost = float.PositiveInfinity;
            TrySurface(centre, into, ref outermost);
            TrySurface(centre + right + up, into, ref outermost);
            TrySurface(centre + right - up, into, ref outermost);
            TrySurface(centre - right + up, into, ref outermost);
            TrySurface(centre - right - up, into, ref outermost);
            return float.IsPositiveInfinity(outermost) ? centre : centre + into * outermost;
        }

        /// <param name="outermost">Signed offset along <paramref name="into"/> from the spot plane (negative = in front).</param>
        private void TrySurface(Vector3 probe, Vector3 into, ref float outermost)
        {
            int count = Physics.RaycastNonAlloc(probe - into * SurfaceSearch, into, SurfaceHits, SurfaceSearch * 2f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = SurfaceHits[i];
                Collider other = hit.collider;
                if (other == null || other.transform.IsChildOf(transform)) continue;
                if (other is CharacterController || other.GetComponentInParent<ArQrBoard>() != null) continue;
                if (other.attachedRigidbody != null && !other.attachedRigidbody.isKinematic) continue;   // loose props
                if (Vector3.Dot(hit.normal, -into) < 0.35f) continue;   // edges and side faces
                nearest = Mathf.Min(nearest, hit.distance);
            }
            if (!float.IsPositiveInfinity(nearest)) outermost = Mathf.Min(outermost, nearest - SurfaceSearch);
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

        /// <summary>Opens the drawing panel, like the AR QR code: any time the sigil is on the wall. The reward is checked on success.</summary>
        public bool TryOpen()
        {
            if (!IsShown || panel == null || panel.IsOpen)
                return Refuse(panel == null ? "no HandSigilPanel assigned" : !IsShown ? "sigil hidden" : "panel already open");
            // The panel pauses the game, so it waits for the same moments the pause menu does (day transition, fainting).
            if (bootstrapper != null && !bootstrapper.CanPauseGameplay) return Refuse("gameplay cannot pause right now");
            return panel.Open(this) || Refuse("panel refused to open");
        }

        private bool Refuse(string reason)
        {
            Debug.Log($"[Hand sigil] Not opening: {reason}.", this);
            return false;
        }

        // ── rewards ───────────────────────────────────────────────────────────

        /// <summary>Whether the sigil's own reward does something right now.</summary>
        public bool RewardUseful()
        {
            if (_current == null) return false;
            switch (_current.reward)
            {
                case SigilReward.CompleteCleanupObjective: return CleanupTarget(mission) != null;
                case SigilReward.StressRelief: return stress != null && stress.IsReady && reliefEvent != null;
                case SigilReward.SpecialCola: return specialColaPrefab != null;
                default: return EconomySystem.Instance != null;
            }
        }

        /// <summary>The reward paid on success: the sigil's own, or money when that one has nothing to act on yet
        /// (e.g. the circle before the shift note is accepted), so a correct drawing always pays.</summary>
        public SigilReward EffectiveReward() =>
            _current == null || RewardUseful() ? _current?.reward ?? SigilReward.Money : SigilReward.Money;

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
            switch (EffectiveReward())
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

        /// <summary>Short reward line shown by the panel after a success (call before <see cref="Solve"/>).</summary>
        public string RewardText()
        {
            if (_current == null) return string.Empty;
            switch (EffectiveReward())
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
