using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// A scrap of paper left by a previous janitor. Front: keep looking at it. Back: "1:00", the hour the
    /// Snatcher appears. It lies on a classroom desk with a soft pulsing glow; the player picks it up, turns it
    /// in front of the camera under a small reading light and puts it back.
    /// </summary>
    public sealed class HuntWarningNote : MonoBehaviour, IInteractable
    {
        private const float PaperWidth = 0.21f;
        private const float PaperHeight = 0.28f;
        private const float InspectDistance = 0.36f;
        private const float MoveSeconds = 0.28f;
        private const float RotateDegreesPerUnit = 0.22f;
        // Matte, slightly grey paper: under a flashlight brighter albedo blows out to plain white.
        private static readonly Color PaperColor = new(0.62f, 0.6f, 0.53f, 1f);
        // Same warm yellow as the outline of world pickups such as the soda cans (WorldItemPickup).
        private static readonly Color OutlineColor = new(1f, 0.78f, 0.4f, 1f);
        private const float OutlineAlpha = 0.55f;

        private SmillyChaseEncounter _hunt;
        private PlayerController _player;
        private Transform _paper;
        private Material _paperMaterial;
        private Material _readingMaterial;
        private MeshRenderer _paperRenderer;
        private Material _outlineMaterial;
        private MeshRenderer _outline;
        private Vector3 _restPosition;
        private Quaternion _restRotation;
        private bool _inspecting;
        private bool _waitForRelease;
        private float _yaw;
        private float _pitch;
        private Coroutine _move;
        private GameObject _hintCanvas;

        public bool IsInspecting => _inspecting;
        public float HoldDuration => 0f;

        public string InteractionPrompt => _inspecting || (_hunt != null && _hunt.Phase == SmillyChaseEncounter.ChasePhase.Capturing)
            ? string.Empty
            : GameLocalization.Pair("[E] Nhặt tờ giấy", "[E] Pick up the note");

        /// <summary>
        /// Puts the note on a classroom desk top, preferring the desk in <paramref name="preferredRoom"/> nearest
        /// <paramref name="focus"/> (the doorway the player comes through), on the half of the desk facing it.
        /// </summary>
        public static HuntWarningNote SpawnOnDesk(SmillyChaseEncounter hunt, PlayerController player, Transform searchRoot,
            IReadOnlyList<Bounds> classrooms, Bounds? preferredRoom, Vector3 focus)
        {
            if (hunt == null || player == null || searchRoot == null) return null;
            Bounds? bestDesk = null;
            float bestScore = float.PositiveInfinity;
            foreach (Bounds desk in FindDesks(searchRoot))
            {
                bool inClassroom = false;
                foreach (Bounds room in classrooms)
                    if (Contains2D(room, desk.center)) { inClassroom = true; break; }
                float score = Vector3.ProjectOnPlane(desk.center - focus, Vector3.up).magnitude;
                if (preferredRoom is Bounds preferred && !Contains2D(preferred, desk.center)) score += 1000f;
                if (!inClassroom) score += 5000f;
                if (score >= bestScore) continue;
                bestScore = score;
                bestDesk = desk;
            }
            if (bestDesk is not Bounds chosen) return null;

            // The half of the desk top nearest the doorway, so it is in plain view on the way in.
            Vector3 edge = chosen.ClosestPoint(new Vector3(focus.x, chosen.center.y, focus.z));
            Vector3 spot = Vector3.Lerp(chosen.center, edge, 0.45f);
            // Only a real hit on the top counts; the bounding box top can sit well above the surface.
            if (!SurfaceBelow(hunt, player, spot, chosen.max.y + 0.3f, out RaycastHit hit) || hit.normal.y < 0.9f ||
                hit.point.y < chosen.max.y - 0.12f)       // the top only, not the shelf underneath
                return null;
            Vector3 position = hit.point;
            Vector3 normal = hit.normal;
            // Turned to face the doorway, so the writing reads upright from there.
            Vector3 towardDoor = Vector3.ProjectOnPlane(focus - position, Vector3.up);
            float yaw = towardDoor.sqrMagnitude > 0.01f ? Quaternion.LookRotation(-towardDoor).eulerAngles.y : 0f;
            return Create(hunt, player, position, normal, yaw + Random.Range(-20f, 20f));
        }

        /// <summary>
        /// Walks from <paramref name="doorway"/> toward the middle of <paramref name="room"/> and puts the note on the
        /// first desk met: in the middle of that desk top, where the line from the door crosses it. Every point is a
        /// real hit on the surface (never a bounding box), so the note cannot float.
        /// </summary>
        public static HuntWarningNote SpawnOnFirstDesk(SmillyChaseEncounter hunt, PlayerController player, Bounds room,
            Vector3 doorway, Vector3 inward)
        {
            if (hunt == null || player == null) return null;
            Vector3 start = doorway + Vector3.ProjectOnPlane(inward, Vector3.up).normalized * 0.4f;
            // Cast from mid-door height, under the ceiling.
            if (!SurfaceBelow(hunt, player, start, start.y, out RaycastHit ground)) return null;
            float floor = ground.point.y;
            Vector3 toCentre = Vector3.ProjectOnPlane(room.center - start, Vector3.up);
            float length = toCentre.magnitude;
            if (length < 0.5f) return null;
            Vector3 direction = toCentre / length;

            // The desks are one mesh with a book shelf under the top (~0.44 m) and the top itself (~0.86 m). Collect
            // every hit on the first desk met, then keep only the highest level: the top, never the shelf under it.
            Collider desk = null;
            var hits = new List<(float along, float height)>();
            for (float along = 0.3f; along < length + 3f; along += 0.04f)
            {
                Vector3 probe = start + direction * along;
                if (!Contains2D(room, probe)) break;
                bool furniture = SurfaceBelow(hunt, player, probe, floor + 1.6f, out RaycastHit hit) &&
                    hit.normal.y > 0.9f && hit.point.y - floor > 0.3f && hit.point.y - floor < 1.3f;
                if (desk == null)
                {
                    if (!furniture) continue;
                    desk = hit.collider;
                }
                else if (!furniture || hit.collider != desk)
                {
                    break;
                }
                hits.Add((along, hit.point.y));
            }
            if (desk == null) return null;
            float top = float.NegativeInfinity;
            foreach (var hit in hits) top = Mathf.Max(top, hit.height);
            if (top - floor < 0.6f) return null;                 // a bench or a shelf, not a desk top
            float first = float.PositiveInfinity, last = float.NegativeInfinity;
            foreach (var hit in hits)
            {
                if (top - hit.height > 0.03f) continue;
                first = Mathf.Min(first, hit.along);
                last = Mathf.Max(last, hit.along);
            }

            // Middle of the desk top across its depth on that line, nudged back onto the top by a fresh hit.
            Vector3 middle = start + direction * ((first + last) * 0.5f);
            if (!SurfaceBelow(hunt, player, middle, top + 0.5f, out RaycastHit surface) || surface.collider != desk ||
                top - surface.point.y > 0.03f) return null;
            // Text upright for someone coming in through that door.
            float yaw = Quaternion.LookRotation(direction).eulerAngles.y + Random.Range(-12f, 12f);
            return Create(hunt, player, surface.point, surface.normal, yaw);
        }

        /// <summary>Drops the note onto the surface right under <paramref name="point"/> (an anchor placed by a designer).</summary>
        public static HuntWarningNote SpawnAt(SmillyChaseEncounter hunt, PlayerController player, Vector3 point, float yaw)
        {
            if (hunt == null || player == null ||
                !SurfaceBelow(hunt, player, point, point.y + 0.3f, out RaycastHit surface)) return null;
            return Create(hunt, player, surface.point, surface.normal, yaw);
        }

        /// <summary>First solid surface straight below <paramref name="point"/>, cast from <paramref name="fromHeight"/>.</summary>
        private static bool SurfaceBelow(SmillyChaseEncounter hunt, PlayerController player, Vector3 point, float fromHeight,
            out RaycastHit surface)
        {
            surface = default;
            Vector3 origin = new Vector3(point.x, fromHeight, point.z);
            float best = float.PositiveInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, 6f, Physics.DefaultRaycastLayers,
                         QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= best || hit.transform.IsChildOf(player.transform) ||
                    hit.transform.IsChildOf(hunt.transform)) continue;
                best = hit.distance;
                surface = hit;
            }
            return best < float.PositiveInfinity;
        }

        private static bool Contains2D(Bounds bounds, Vector3 point)
        {
            point.y = bounds.center.y;
            return bounds.Contains(point);
        }

        /// <summary>Every transform named like a desk or table, measured over all of its meshes.</summary>
        private static List<Bounds> FindDesks(Transform searchRoot)
        {
            var desks = new List<Bounds>();
            var matched = new List<Transform>();
            foreach (Transform candidate in searchRoot.GetComponentsInChildren<Transform>())
            {
                string name = candidate.name.ToLowerInvariant();
                if (!(name.Contains("desk") || name.Contains("table") || name.Contains("ban"))) continue;
                bool nested = false;
                foreach (Transform outer in matched)
                    if (candidate.IsChildOf(outer)) { nested = true; break; }
                if (nested) continue;

                bool found = false;
                Bounds bounds = default;
                foreach (Renderer renderer in candidate.GetComponentsInChildren<Renderer>())
                {
                    if (!found) { bounds = renderer.bounds; found = true; }
                    else bounds.Encapsulate(renderer.bounds);
                }
                if (!found || bounds.size.y < 0.3f || bounds.size.y > 2f ||
                    Mathf.Min(bounds.size.x, bounds.size.z) < 0.3f) continue;
                matched.Add(candidate);
                desks.Add(bounds);
            }
            return desks;
        }

        private static HuntWarningNote Create(SmillyChaseEncounter hunt, PlayerController player, Vector3 position,
            Vector3 surfaceNormal, float yaw)
        {
            var root = new GameObject("Hunt Warning Note");
            root.transform.SetParent(hunt.transform, true);
            // Lie flat with the front (local -Z) facing up.
            Quaternion lieFlat = Quaternion.FromToRotation(Vector3.up, surfaceNormal) * Quaternion.Euler(90f, yaw, 0f);
            root.transform.SetPositionAndRotation(position + surfaceNormal * 0.004f, lieFlat);
            var note = root.AddComponent<HuntWarningNote>();
            note._hunt = hunt;
            note._player = player;
            note.Build();
            return note;
        }

        private void Build()
        {
            _paper = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            _paper.name = "Paper";
            Destroy(_paper.GetComponent<Collider>());
            _paper.SetParent(transform, false);
            _paper.localScale = new Vector3(PaperWidth, PaperHeight, 0.0012f);
            // Flat and square to the writing: a tilted sheet would cover part of the text lying just above it.
            _paper.localRotation = Quaternion.identity;
            var renderer = _paper.GetComponent<MeshRenderer>();
            _paperRenderer = renderer;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader != null)
            {
                _paperMaterial = new Material(shader) { name = "Hunt Note Paper" };
                if (_paperMaterial.HasProperty("_BaseColor")) _paperMaterial.SetColor("_BaseColor", PaperColor);
                _paperMaterial.color = PaperColor;
                if (_paperMaterial.HasProperty("_Smoothness")) _paperMaterial.SetFloat("_Smoothness", 0.02f);
                renderer.sharedMaterial = _paperMaterial;
            }
            // While held up to read: evenly lit, unaffected by the flashlight a few centimetres away.
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit != null)
            {
                _readingMaterial = new Material(unlit) { name = "Hunt Note Paper (reading)" };
                Color reading = new Color(0.8f, 0.77f, 0.68f, 1f);
                if (_readingMaterial.HasProperty("_BaseColor")) _readingMaterial.SetColor("_BaseColor", reading);
                _readingMaterial.color = reading;
            }

            // Front faces the paper's local -Z, the back +Z. Large, dark ink on light paper, 2.5 mm above each face
            // and kept inside the sheet even when slanted.
            GameLocalization.Changed -= RefreshLanguage;
            GameLocalization.Changed += RefreshLanguage;
            CreateWriting("Front", FrontText,
                new Vector3(0f, 0f, -0.0025f), Quaternion.Euler(0f, 0f, Random.Range(-3f, 3f)),
                new Color(0.62f, 0.02f, 0.02f, 1f), new Vector2(PaperWidth * 0.82f, PaperHeight * 0.84f), 0.9f);
            CreateWriting("Back", "1:00", new Vector3(0f, 0.01f, 0.0025f),
                Quaternion.Euler(0f, 180f, Random.Range(-5f, 5f)), new Color(0.06f, 0.05f, 0.05f, 1f),
                new Vector2(PaperWidth * 0.82f, PaperHeight * 0.45f), 2.4f);

            // A blinking yellow outline, drawn like the outline of the soda cans, so it catches the eye in the dark.
            Shader outlineShader = Shader.Find("NightShiftJanitor/GuidanceOutline");
            if (outlineShader != null && _paper.TryGetComponent(out MeshFilter paperMesh))
            {
                _outlineMaterial = new Material(outlineShader) { name = "Hunt Note Outline" };
                _outlineMaterial.SetFloat("_Width", 0.006f);
                _outline = GuidanceTarget.CreateOutlineRenderer(paperMesh, _outlineMaterial, "Note Outline");
                SetOutlineAlpha(OutlineAlpha);
            }

            var interaction = new GameObject("Note Interaction");
            int layer = LayerMask.NameToLayer("Interactable");
            if (layer >= 0) interaction.layer = layer;
            interaction.transform.SetParent(transform, false);
            var trigger = interaction.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(PaperWidth + 0.16f, PaperHeight + 0.16f, 0.16f);
        }

        private void CreateWriting(string name, string text, Vector3 localPosition, Quaternion localRotation, Color color,
            Vector2 size, float maxFontSize)
        {
            var writing = new GameObject(name).AddComponent<TextMeshPro>();
            if (name == "Front") _frontWriting = writing;
            writing.transform.SetParent(transform, false);
            writing.transform.SetLocalPositionAndRotation(localPosition, localRotation);
            TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            if (font != null) writing.font = font;
            writing.text = text;
            writing.color = color;
            writing.alignment = TextAlignmentOptions.Center;
            writing.rectTransform.sizeDelta = size;
            writing.enableAutoSizing = true;
            writing.fontSizeMin = 0.05f;
            writing.fontSizeMax = maxFontSize;
            writing.fontSize = maxFontSize;
            writing.fontStyle = FontStyles.Bold;
            writing.lineSpacing = -10f;
            writing.textWrappingMode = TextWrappingModes.Normal;
        }

        private void SetOutlineAlpha(float alpha)
        {
            if (_outlineMaterial == null) return;
            Color color = OutlineColor;
            color.a = alpha;
            _outlineMaterial.SetColor("_Color", color);
        }

        public void Interact(GameObject interactor)
        {
            if (_inspecting || _player == null || interactor != _player.gameObject) return;
            var look = _player.GetComponent<PlayerLook>();
            if (look == null || look.PlayerCamera == null) return;

            _inspecting = true;
            NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.NotePickup);
            _waitForRelease = true;
            _restPosition = transform.position;
            _restRotation = transform.rotation;
            _yaw = 0f;
            _pitch = 0f;
            _player.GetComponent<PlayerInteraction>()?.CancelCurrentInteraction();
            _player.LockScriptedControls(this, blockInteraction: true);
            transform.SetParent(look.PlayerCamera, true);
            if (_move != null) StopCoroutine(_move);
            _move = StartCoroutine(MoveTo(InspectPose, true));
            SetReadingLight(look.PlayerCamera, true);
            ShowHint(true);
        }

        /// <summary>
        /// While held up to read, the sheet shows its own even paper colour instead of being lit: the flashlight a few
        /// centimetres away would otherwise burn it to plain white. Back on the desk it is lit like everything else.
        /// </summary>
        private void SetReadingLight(Transform camera, bool on)
        {
            if (_paperRenderer != null)
            {
                Material material = on && _readingMaterial != null ? _readingMaterial : _paperMaterial;
                if (material != null) _paperRenderer.sharedMaterial = material;
            }
            if (_outline != null) _outline.enabled = !on;
        }

        private Vector3 InspectPosition => new Vector3(0f, -0.015f, InspectDistance);
        private Quaternion InspectRotation => Quaternion.Euler(_pitch, _yaw, 0f);
        private (Vector3, Quaternion) InspectPose() => (InspectPosition, InspectRotation);

        private IEnumerator MoveTo(System.Func<(Vector3, Quaternion)> target, bool local)
        {
            Vector3 startPosition = local ? transform.localPosition : transform.position;
            Quaternion startRotation = local ? transform.localRotation : transform.rotation;
            for (float time = 0f; time < MoveSeconds; time += Time.unscaledDeltaTime)
            {
                float t = Mathf.SmoothStep(0f, 1f, time / MoveSeconds);
                (Vector3 position, Quaternion rotation) = target();
                if (local) transform.SetLocalPositionAndRotation(Vector3.Lerp(startPosition, position, t),
                    Quaternion.Slerp(startRotation, rotation, t));
                else transform.SetPositionAndRotation(Vector3.Lerp(startPosition, position, t),
                    Quaternion.Slerp(startRotation, rotation, t));
                yield return null;
            }
            (Vector3 endPosition, Quaternion endRotation) = target();
            if (local) transform.SetLocalPositionAndRotation(endPosition, endRotation);
            else transform.SetPositionAndRotation(endPosition, endRotation);
            _move = null;
        }

        private void Update()
        {
            if (!_inspecting)
            {
                // Resting on the desk: the outline blinks (bright, then almost gone), no light is cast.
                float blink = 0.5f + 0.5f * Mathf.Sin(Time.time * 5f);
                SetOutlineAlpha(OutlineAlpha * Mathf.Lerp(0.08f, 1f, blink * blink));
                return;
            }

            bool captured = _hunt != null && _hunt.Phase == SmillyChaseEncounter.ChasePhase.Capturing;
            var effects = _player != null ? _player.GetComponent<StressEffectsController>() : null;
            if (captured || _player == null || (effects != null && effects.IsFaintSequenceStarted))
            {
                PutDown(immediate: true);
                return;
            }

            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            // Touch: PUT DOWN and FLIP context buttons; dragging the screen turns the note.
            TouchControls.Request(TouchPutDownId, GameLocalization.Pair("ĐẶT XUỐNG", "PUT DOWN"));
            TouchControls.Request(TouchFlipId, GameLocalization.Pair("LẬT MẶT", "FLIP"));
            if (_waitForRelease)
            {
                if (keyboard == null || !keyboard.eKey.isPressed) _waitForRelease = false;
                TouchControls.Pressed(TouchPutDownId);
            }
            else if ((keyboard != null && keyboard.eKey.wasPressedThisFrame) ||
                     (mouse != null && mouse.rightButton.wasPressedThisFrame) || TouchControls.Pressed(TouchPutDownId))
            {
                PutDown(immediate: false);
                return;
            }

            if (Time.timeScale <= 0f) return;
            if ((keyboard != null && keyboard.rKey.wasPressedThisFrame) || TouchControls.Pressed(TouchFlipId)) { _yaw += 180f; NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.NoteFlip); }
            Vector2 look = PlayerInputs.Instance != null ? PlayerInputs.Instance.LookInput : Vector2.zero;
            _yaw -= look.x * RotateDegreesPerUnit;
            _pitch = Mathf.Clamp(_pitch + look.y * RotateDegreesPerUnit, -80f, 80f);
            if (_move == null)
            {
                transform.localPosition = InspectPosition;
                transform.localRotation = Quaternion.Slerp(transform.localRotation, InspectRotation,
                    1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
            }
        }

        private void PutDown(bool immediate)
        {
            if (!_inspecting) return;
            _inspecting = false;
            NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.NoteFlip, .8f);
            ShowHint(false);
            SetReadingLight(null, false);
            if (_move != null) StopCoroutine(_move);
            _move = null;
            transform.SetParent(_hunt != null ? _hunt.transform : null, true);
            if (immediate) transform.SetPositionAndRotation(_restPosition, _restRotation);
            else _move = StartCoroutine(MoveTo(() => (_restPosition, _restRotation), false));
            if (_player != null) _player.UnlockScriptedControls(this);
        }

        /// <summary>Controls listed on the right edge of the screen, clear of the hotbar.</summary>
        private void ShowHint(bool visible)
        {
            if (!visible)
            {
                if (_hintCanvas != null) Destroy(_hintCanvas);
                _hintCanvas = null;
                return;
            }
            if (_hintCanvas != null) return;
            _hintCanvas = new GameObject("Hunt Note Hint", typeof(Canvas));
            var canvas = _hintCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40;
            var scaler = _hintCanvas.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var label = new GameObject("Hint", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(_hintCanvas.transform, false);
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(1f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.anchoredPosition = new Vector2(-56f, 0f);
            rect.sizeDelta = new Vector2(560f, 220f);
            TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            if (font != null) label.font = font;
            label.fontSize = 44f;
            label.alignment = TextAlignmentOptions.Right;
            label.color = new Color(1f, 1f, 1f, 0.92f);
            label.outlineWidth = 0.2f;
            label.outlineColor = new Color32(0, 0, 0, 220);
            _hintLabel = label;
            label.text = HintText;
        }

        // Both texts are built once: refresh them when the player switches language.
        private TMP_Text _frontWriting, _hintLabel;
        private static string FrontText => GameLocalization.Pair(
            "PHẢI LIÊN TỤC\nNHÌN NÓ !!!\n\nĐỪNG\nRỜI MẮT !!!",
            "KEEP LOOKING\nAT IT !!!\n\nDON'T\nLOOK AWAY !!!");
        private const string TouchPutDownId = "note.putDown", TouchFlipId = "note.flip";
        private static string HintText => MobilePlatform.IsMobile
            ? GameLocalization.Pair("Vuốt màn hình để xoay tờ giấy", "Drag the screen to turn the note")
            : GameLocalization.Pair("[Chuột] Xoay tờ giấy\n[R] Lật mặt\n[E] Đặt xuống",
                "[Mouse] Turn the note\n[R] Flip\n[E] Put down");
        private void RefreshLanguage()
        {
            if (_frontWriting != null) _frontWriting.text = FrontText;
            if (_hintLabel != null) _hintLabel.text = HintText;
        }

        private void OnDisable()
        {
            if (_inspecting) PutDown(immediate: true);
        }

        private void OnDestroy()
        {
            GameLocalization.Changed -= RefreshLanguage;
            if (_hintCanvas != null) Destroy(_hintCanvas);
            if (_readingMaterial != null) Destroy(_readingMaterial);
            if (_paperMaterial != null) Destroy(_paperMaterial);
            if (_outlineMaterial != null) Destroy(_outlineMaterial);
        }
    }
}
