using System;
using System.Collections;
using System.Collections.Generic;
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

        public string InteractionPrompt => IsShown && isActiveAndEnabled ? GameLocalization.Pair("[E] Vẽ ký hiệu", "[E] Draw the sigil") : string.Empty;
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

        /// <summary>
        /// The sigil is placed once per shift, when it starts (OnPhaseChanged): before that the save and today's seed may
        /// not be loaded yet, and the AR QR codes still move, so a placement made at Start would change a moment later.
        /// </summary>
        private IEnumerator Start()
        {
            yield return null;   // let the AR QR boards relocate first (they do it in Start)
            if (shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS) Relocate();
            else Hide();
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

        const float SurfaceLift = 0.01f;
        const float SurfaceSearch = 0.5f;
        // Where a player may stand to look at it, nearest first; the first place that works is enough.
        static readonly float[] ViewDistances = { 1.1f, 1.6f, 2.2f, 0.8f };
        const float LoweredHeight = 1.45f;    // a spot too high is moved down to this height above the floor
        static readonly float[] SlideOffsets = { 0.5f, -0.5f, 1f, -1f, 1.5f, -1.5f };   // along the surface, for the fix tool
        const float EyeHeight = 1.6f;
        const float MinHeightAboveFloor = 0.3f;
        const float MaxHeightAboveFloor = 2.8f;
        const float MinimumVisibleScore = 0.02f;
        private static readonly RaycastHit[] SurfaceHits = new RaycastHit[16];
        private static readonly Collider[] RoomHits = new Collider[16];
        private SigilVisibilityProbe _probe;
        private int _placedSeed;   // seed of the day the sigil was placed for (0 = not placed)

        /// <summary>
        /// Picks today's symbol and spot, both seeded by the run and the day (reloading a save cannot reroll them, and
        /// calling this again the same day keeps the sigil where it is while no AR QR code took its spot). The spots
        /// are tried in that seeded order, skipping the ones an AR QR code holds, each as placed and then turned around;
        /// the first pose that passes <see cref="CheckPose"/> wins. A spot that fails is reported in the log so it can
        /// be fixed (Tools > Night Shift Janitor > Hand Sigil).
        /// </summary>
        public void Relocate()
        {
            RunSaveData run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            int day = run != null ? Mathf.Max(1, run.currentDay) : 1;
            if (entries == null || entries.Length == 0 || (run != null && run.handSigilSolvedDay == day))
            {
                Hide();
                return;
            }
            int seed = unchecked((run?.canScheduleSeed ?? 0) * 31 + day * 7919);
            var rng = new Random(seed);
            SigilEntry entry = entries[rng.Next(entries.Length)];

            var taken = FindObjectsByType<ArQrBoard>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Select(board => board.CurrentSpot).Where(spot => spot != null).ToList();
            if (seed == _placedSeed && entry == _current && _spot != null && IsShown && !taken.Contains(_spot)) return;
            _current = entry;
            // Every spot in the order of today's seed, then the ones a QR code holds are left out (so a QR code that
            // moves does not reshuffle the others).
            var spots = FindObjectsByType<ArQrSpot>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .OrderBy(spot => spot.name).ToList();
            for (int i = spots.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (spots[i], spots[j]) = (spots[j], spots[i]);
            }
            spots.RemoveAll(spot => taken.Contains(spot));
            if (spots.Count == 0)
            {
                Debug.LogWarning("[Hand sigil] No free ArQrSpot for the sigil.", this);
                Hide();
                return;
            }

            transform.localScale = Vector3.one * size;
            ApplyTexture();
            SetShown(true);
            foreach (ArQrSpot spot in spots)
                foreach (bool turned in new[] { false, true })
                {
                    if (!TryPose(spot.transform, turned, out Vector3 position, out Quaternion rotation)) continue;
                    transform.SetPositionAndRotation(position, rotation);
                    if (!CheckPose(out string problem))
                    {
                        Debug.Log($"[Hand sigil] Spot '{spot.name}'{(turned ? " (turned around)" : "")} skipped: {problem}.", spot);
                        continue;
                    }
                    _spot = spot;
                    _placedSeed = seed;
                    Debug.Log($"[Hand sigil] Day {day}: {_current.shape} ({_current.reward}) at spot '{spot.name}' "
                              + $"[{spot.group}]{(turned ? " (turned around)" : "")} {position}", this);
                    return;
                }

            Debug.LogWarning("[Hand sigil] No free ArQrSpot shows the sigil (see the skipped spots above): hidden today.", this);
            _spot = null;
            _placedSeed = 0;
            Hide();
        }

        /// <summary>
        /// The pose of the decal on the surface found at the spot. The spot's +Z points into the surface (the Quad faces
        /// -Z, i.e. out of it); <paramref name="turned"/> tries the other side, which only counts when a surface is found
        /// there. Spots are placed by hand and some sit a little inside the wall, so the decal snaps onto the surface
        /// actually found and is lifted 1 cm against z-fighting.
        /// </summary>
        private bool TryPose(Transform spot, bool turned, out Vector3 position, out Quaternion rotation) =>
            TryPose(spot.position, spot.rotation, turned, false, out position, out rotation);

        /// <param name="needSurface">Only a pose fully on a surface found by physics counts (moved spots: a slide must not
        /// hang the decal over the edge of a wall).</param>
        private bool TryPose(Vector3 spotPosition, Quaternion spotRotation, bool turned, bool needSurface,
            out Vector3 position, out Quaternion rotation)
        {
            Vector3 forward = spotRotation * Vector3.forward, up = spotRotation * Vector3.up, right = spotRotation * Vector3.right;
            Vector3 into = turned ? -forward : forward;
            rotation = Quaternion.LookRotation(into, up);
            int hits = SurfaceOffset(spotPosition, into, right, up, out float offset);
            bool found = hits > 0;
            position = spotPosition + into * (found ? offset : 0f) - into * SurfaceLift;
            return needSurface ? hits == 5 : found || !turned;
        }

        /// <summary>
        /// Rays from 0.5 m in front of the spot, through its centre and near its four corners, along
        /// <paramref name="into"/>. The outermost hit wins so no part of the decal ends up behind the surface.
        /// </summary>
        /// <returns>How many of the five rays found the surface.</returns>
        private int SurfaceOffset(Vector3 centre, Vector3 into, Vector3 right, Vector3 up, out float outermost)
        {
            float half = size * 0.4f;
            outermost = float.PositiveInfinity;
            int hits = 0;
            if (TrySurface(centre, into, ref outermost)) hits++;
            if (TrySurface(centre + (right + up) * half, into, ref outermost)) hits++;
            if (TrySurface(centre + (right - up) * half, into, ref outermost)) hits++;
            if (TrySurface(centre - (right - up) * half, into, ref outermost)) hits++;
            if (TrySurface(centre - (right + up) * half, into, ref outermost)) hits++;
            return hits;
        }

        /// <param name="outermost">Signed offset along <paramref name="into"/> from the spot plane (negative = in front).</param>
        private bool TrySurface(Vector3 probe, Vector3 into, ref float outermost)
        {
            int count = Physics.RaycastNonAlloc(probe - into * SurfaceSearch, into, SurfaceHits, SurfaceSearch * 2f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = SurfaceHits[i];
                if (Ignored(hit.collider)) continue;
                if (Vector3.Dot(hit.normal, -into) < 0.35f) continue;   // edges and side faces
                nearest = Mathf.Min(nearest, hit.distance);
            }
            if (float.IsPositiveInfinity(nearest)) return false;
            outermost = Mathf.Min(outermost, nearest - SurfaceSearch);
            return true;
        }

        /// <summary>Colliders that are not part of the building: the sigil itself, the player, QR codes, loose props.</summary>
        private bool Ignored(Collider other) =>
            other == null || other.transform.IsChildOf(transform) || other is CharacterController ||
            other.GetComponentInParent<ArQrBoard>() != null ||
            other.attachedRigidbody != null && !other.attachedRigidbody.isKinematic;

        /// <summary>
        /// Whether the decal at its current pose can be seen by a player standing in front of it, at any of
        /// <see cref="ViewDistances"/>. The problem reported is the one at the nearest distance.
        /// </summary>
        private bool CheckPose(out string problem)
        {
            problem = null;
            foreach (float distance in ViewDistances)
            {
                if (CheckFrom(distance, out string why)) return true;
                problem ??= why;
            }
            return false;
        }

        /// <summary>
        /// Seen from <paramref name="distance"/> in front: there is a floor there (not a bench or a sill just under the
        /// decal), the decal is not out of reach above it, there is room to stand (nothing solid, such as the blocker of
        /// a closed building), nothing with a collider is between the eyes and the decal, and a picture taken from the
        /// eyes shows it (<see cref="SigilVisibilityProbe"/>).
        /// </summary>
        private bool CheckFrom(float distance, out string problem)
        {
            Vector3 surface = transform.position, outward = -transform.forward;
            Vector3 front = surface + outward * distance;
            if (!FloorBelow(front + Vector3.up * 0.5f, out Vector3 floor))
            {
                problem = "no floor in front of it";
                return false;
            }
            float height = surface.y - floor.y;
            if (height > MaxHeightAboveFloor || height < MinHeightAboveFloor)
            {
                problem = $"{height:0.0} m above the floor in front of it";
                return false;
            }
            int inside = Physics.OverlapCapsuleNonAlloc(floor + Vector3.up * 0.45f, floor + Vector3.up * EyeHeight, 0.2f,
                RoomHits, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < inside; i++)
                if (!Ignored(RoomHits[i]))
                {
                    problem = $"no room to stand in front of it ('{RoomHits[i].name}')";
                    return false;
                }
            Vector3 eye = floor + Vector3.up * EyeHeight;
            if (Physics.Linecast(eye, surface + outward * 0.03f, out RaycastHit block, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore) && !Ignored(block.collider))
            {
                problem = $"'{block.collider.name}' is in front of it";
                return false;
            }
            Camera view = PlayerCamera();
            int mask = view != null ? view.cullingMask : ~0;
            int body = LayerMask.NameToLayer("FirstPersonBody");
            if (body >= 0) mask &= ~(1 << body);
            _probe ??= new SigilVisibilityProbe();
            if (!_probe.Visible(decal, surface, eye, size, mask, MinimumVisibleScore))
            {
                problem = $"not visible from the front (behind or inside a surface; score {_probe.LastScore:0.000})";
                return false;
            }
            problem = null;
            return true;
        }

        /// <summary>The nearest floor under <paramref name="from"/> (the sigil, the player and loose props do not count).</summary>
        private bool FloorBelow(Vector3 from, out Vector3 floor)
        {
            floor = default;
            int count = Physics.RaycastNonAlloc(from, Vector3.down, SurfaceHits, 4.5f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = SurfaceHits[i];
                if (Ignored(hit.collider) || hit.normal.y < 0.6f || hit.distance >= nearest) continue;
                nearest = hit.distance;
                floor = hit.point;
            }
            return !float.IsPositiveInfinity(nearest);
        }

        /// <summary>
        /// The spot moved down to <see cref="LoweredHeight"/> above the floor in front of it, when it sits higher than a
        /// player can comfortably see and reach (either side may be the open one).
        /// </summary>
        private bool LoweredSpot(Transform spot, out Vector3 position)
        {
            position = spot.position;
            foreach (Vector3 outward in new[] { -spot.forward, spot.forward })
            {
                if (!FloorBelow(spot.position + outward * ViewDistances[1] + Vector3.up * 0.5f, out Vector3 floor)) continue;
                if (spot.position.y - floor.y <= MaxHeightAboveFloor) continue;
                position = new Vector3(spot.position.x, floor.y + LoweredHeight, spot.position.z);
                return true;
            }
            return false;
        }

        private static Camera PlayerCamera()
        {
            Transform view = PlayerLook.Instance != null ? PlayerLook.Instance.PlayerCamera : null;
            Camera camera = view != null ? view.GetComponent<Camera>() : null;
            return camera != null ? camera : Camera.main;
        }

        private void OnDestroy() => _probe?.Dispose();

        /// <summary>
        /// Check for every ArQrSpot (Tools > Night Shift Janitor > Hand Sigil > Check Sigil Spots): one line per spot
        /// saying whether the sigil can be seen there as placed or turned around, and otherwise which change makes it
        /// work: moved down to eye level (a spot too high above the floor) and/or slid up to 1.5 m along its surface (away
        /// from a bench, a column...). The sigil goes back where it was. <paramref name="fixes"/> gets the spots that
        /// only work after such a change, with the pose they should have (on the surface, +Z into it), for
        /// Tools > ... > Fix Sigil Spots.
        /// </summary>
        public string CheckAllSpots(List<KeyValuePair<ArQrSpot, Pose>> fixes = null)
        {
            var report = new System.Text.StringBuilder();
            Vector3 position = transform.position, scale = transform.localScale;
            Quaternion rotation = transform.rotation;
            SigilEntry current = _current;
            bool shown = decal != null && decal.enabled;
            if (_current == null && entries != null && entries.Length > 0) _current = entries[0];
            transform.localScale = Vector3.one * size;
            ApplyTexture();
            if (decal != null) decal.enabled = true;
            int good = 0, total = 0;
            try
            {
                foreach (ArQrSpot spot in FindObjectsByType<ArQrSpot>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                             .OrderBy(spot => spot.name))
                {
                    total++;
                    string line = null;
                    bool visible = false;
                    Transform spotTransform = spot.transform;
                    // Where to try: the spot itself, moved down when too high, then each of those slid along the surface.
                    var places = new List<(Vector3 position, string change)> { (spotTransform.position, null) };
                    if (LoweredSpot(spotTransform, out Vector3 low)) places.Add((low, $"moved down to {low.y:0.00}"));
                    int unslid = places.Count;
                    for (int i = 0; i < unslid; i++)
                        foreach (float slide in SlideOffsets)
                            places.Add((places[i].position + spotTransform.right * slide,
                                (places[i].change == null ? "" : places[i].change + ", ") + $"slid {slide:+0.0;-0.0} m"));
                    for (int i = 0; i < places.Count && !visible; i++)
                        foreach (bool turned in new[] { false, true })
                        {
                            if (!TryPose(places[i].position, spotTransform.rotation, turned, i > 0, out Vector3 at, out Quaternion facing))
                                continue;
                            transform.SetPositionAndRotation(at, facing);
                            Physics.SyncTransforms();
                            visible = CheckPose(out string problem);
                            string change = (turned ? "turned around" : "as placed") +
                                            (places[i].change == null ? "" : ", " + places[i].change);
                            // The spot as it is gets both answers; of the changes only the one that works is listed.
                            if (i == 0 || visible) line = (line == null ? "" : line + "; ") + $"{change}: {(visible ? "OK" : problem)}";
                            if (!visible) continue;
                            good++;
                            if (turned || i > 0)
                                fixes?.Add(new KeyValuePair<ArQrSpot, Pose>(spot, new Pose(at + facing * Vector3.forward * SurfaceLift, facing)));
                            break;
                        }
                    if (!visible && line != null) line += "; nothing within 1.5 m works: move it by hand";
                    report.AppendLine($"  {spot.name} [{spot.group}] {line ?? "no surface found"}");
                }
            }
            finally
            {
                transform.SetPositionAndRotation(position, rotation);
                transform.localScale = scale;
                _current = current;
                ApplyTexture();
                if (decal != null) decal.enabled = shown;
                Physics.SyncTransforms();
                if (!Application.isPlaying)
                {
                    _probe?.Dispose();
                    _probe = null;
                }
            }
            return $"[Hand sigil] {good} of {total} spots can show the sigil:\n{report}";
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
                // HandSigil.mat keeps emission off: the faint grey ink is found by looking (or with the flashlight),
                // never by a glow. The map is still set so a material that does glow shows the right symbol.
                _block.SetTexture(EmissionMap, _current.decalTexture);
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
            if (MobilePlatform.IsMobile) return false;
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
