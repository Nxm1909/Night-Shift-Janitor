using System.Collections.Generic;
using NightShiftJanitor.Core.Interfaces;
using UnityEngine;
using NightShiftJanitor.Save;
using NightShiftJanitor.Core;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// Công tắc tương tác dùng để bật/tắt riêng các nhóm đèn được gán trong Inspector.
    /// Gắn component này lên cùng GameObject với Collider mà PlayerInteraction raycast tới.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class LightSwitchInteract : MonoBehaviour, IInteractable
    {
        [Header("Controlled Lights")]
        [Tooltip("Kéo các parent của từng dãy đèn vào đây. Mọi Light trong các object con sẽ được điều khiển.")]
        [SerializeField] private GameObject[] controlledLightGroups = new GameObject[0];

        [Tooltip("Các Light rời không nằm trong nhóm bên trên, nếu có.")]
        [SerializeField] private Light[] additionalLights = new Light[0];

        [Tooltip("Các object glow/emission chỉ nên hiện khi đèn bật. Không kéo parent của cả dãy đèn vào đây.")]
        [SerializeField] private GameObject[] visualsEnabledWhileOn = new GameObject[0];
        [SerializeField] private Renderer[] emissivePanels = new Renderer[0];
        [SerializeField] private Light[] emissivePanelLights = new Light[0];

        [SerializeField] private Material buttonGlowMaterial;

        [Header("Initial State")]
        [SerializeField] private bool startWithLightsOn = true;

        [Header("Interaction")]
        [SerializeField] private ObjectiveId objectiveId = ObjectiveId.None;
        [SerializeField] private string turnOffPrompt = "Bấm E để tắt đèn";
        [SerializeField] private string turnOnPrompt = "Bấm E để bật đèn";

        [Header("Switch Sound")]
        [SerializeField] private AudioClip switchSfx;
        [SerializeField, Range(0f, 1f)] private float switchVolume = 0.8f;
        private AudioSource _switchAudio;

        private readonly List<Light> _controlledLights = new List<Light>();
        private bool _lightsOn;
        private bool _warnedMissingLights;
        private bool _powerCut;
        private bool _temporaryPowerCut;
        private bool _smillyBlackout;
        private bool _canCheckPower;
        private readonly List<EmissionBinding> _emissionBindings = new List<EmissionBinding>();
        private MaterialPropertyBlock _emissionBlock;
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private sealed class EmissionBinding
        {
            public Renderer renderer;
            public Light light;
            public int slot;
            public Color color, applied;
            public float intensity;
            public bool initialized;
            public MaterialPropertyBlock originalProperties;
        }

        public string InteractionPrompt => _powerCut && _canCheckPower
            ? NightShiftJanitor.Localization.GameLocalization.Pair("[E] Kiểm tra công tắc", "[E] Check switch")
            : NightShiftJanitor.Localization.GameLocalization.Text(_lightsOn && !_smillyBlackout ? turnOffPrompt : turnOnPrompt);
        public float HoldDuration => 0f;
        public bool LightsOn => _lightsOn && !IsPowerInterrupted && !_smillyBlackout;
        public bool SwitchOn => _lightsOn;
        internal bool CanCheckPower => _powerCut && _canCheckPower;
        internal bool IsPowerInterrupted => _powerCut || _temporaryPowerCut;

        // Switches whose power the main breaker has cut (snatcher outage, night-hunt blackout).
        private static readonly HashSet<LightSwitchInteract> BreakerCut = new HashSet<LightSwitchInteract>();
        /// <summary>True while the main breaker is down somewhere: the building's lights are off.</summary>
        public static bool AnyBreakerCut => BreakerCut.Count > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetBreakerState() => BreakerCut.Clear();

        private void TrackBreaker()
        {
            if (_powerCut && isActiveAndEnabled) BreakerCut.Add(this);
            else BreakerCut.Remove(this);
        }

        private void OnEnable() => TrackBreaker();
        private void OnDisable() => BreakerCut.Remove(this);
        internal bool IsSmillyBlackout => _smillyBlackout;
        public int ControlledGroupCount => controlledLightGroups.Length;
        public event System.Action<bool> LightsChanged;
        // A local story encounter can consume the press before it toggles the lights.
        public event System.Func<GameObject, bool> InteractionRequested;
        public event System.Action<GameObject> PowerChecked;
        public string PersistentId => PersistentWorldObject.EnsureIdentity(gameObject).StableId;

        public void ResetToAuthoredState()
        {
            _powerCut = false;
            _temporaryPowerCut = false;
            _canCheckPower = false;
            TrackBreaker();
            SetLights(startWithLightsOn);
        }

        public void SetPowerCut(bool powerCut)
        {
            if (_powerCut == powerCut) return;
            bool previous = LightsOn;
            _powerCut = powerCut;
            TrackBreaker();
            ApplyLightState(previous);
        }

        public void SetPowerCheckAvailable(bool available) => _canCheckPower = available;

        internal bool ControlsLight(Light light) => _controlledLights.Contains(light);
        internal bool HasControlledLights => _controlledLights.Count > 0;

        internal bool LightsAreInside(Bounds room) =>
            _controlledLights.Count > 0 && _controlledLights.TrueForAll(light =>
                light != null && room.Contains(light.transform.position));

        internal bool TryGetFogBounds(out Bounds bounds)
        {
            bounds = default;
            bool hasLight = false;
            foreach (Light light in _controlledLights)
            {
                if (light == null || light.type == LightType.Directional) continue;
                if (hasLight) bounds.Encapsulate(light.transform.position);
                else
                {
                    bounds = new Bounds(light.transform.position, Vector3.zero);
                    hasLight = true;
                }
            }
            if (!hasLight) return false;
            // The lamps hang along the middle of a corridor or room: reach out from each one to the walls around it,
            // so the zone covers the floor, the walls and the doors on both sides, not only a strip under the lamps.
            Vector3[] directions = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            foreach (Light light in _controlledLights)
            {
                if (light == null || light.type == LightType.Directional) continue;
                Vector3 origin = light.transform.position + Vector3.down * 2f;
                foreach (Vector3 direction in directions)
                    if (Physics.Raycast(origin, direction, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                        bounds.Encapsulate(hit.point + direction * 0.3f);
            }
            Vector3 extents = bounds.extents;
            bounds.extents = new Vector3(Mathf.Max(1.8f, extents.x + 0.35f),
                extents.y + 3.5f, Mathf.Max(1.8f, extents.z + 0.35f));
            return true;
        }

        // The fixture flickers locally without changing the saved switch setting or publishing flicker pulses.
        internal void SetSmillyBlackout(bool dark)
        {
            if (_smillyBlackout == dark) return;
            _smillyBlackout = dark;
            ApplyOutputs(LightsOn);
            LightingModeController.NotifyIndoorLightsChanged();
        }

        internal void SetTemporaryPowerCut(bool powerCut)
        {
            if (_temporaryPowerCut == powerCut) return;
            bool previous = LightsOn;
            _temporaryPowerCut = powerCut;
            ApplyLightState(previous);
        }

        private void Awake()
        {
            if (buttonGlowMaterial != null)
            {
                foreach (var button in GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (button.transform == transform || button.name != "Switch") continue;
                    var materials = button.sharedMaterials;
                    System.Array.Fill(materials, buttonGlowMaterial);
                    button.sharedMaterials = materials;
                }
            }
            ResolveControlledLights();
            ResolvePanelEmission();
            SetLights(startWithLightsOn);
        }

        public void Interact(GameObject interactor)
        {
            if (interactor != null && interactor.TryGetComponent(out PlayerInteraction interaction) &&
                !interaction.CanReachSwitch(this)) return;
            if (_powerCut)
            {
                if (_canCheckPower) PowerChecked?.Invoke(interactor);
                return;
            }
            if (_controlledLights.Count == 0)
            {
                WarnMissingLights();
                return;
            }

            if (InteractionRequested != null)
                foreach (System.Func<GameObject, bool> handler in InteractionRequested.GetInvocationList())
                    if (handler(interactor)) return;
            bool wasOn = _lightsOn;
            bool turningOff = wasOn && !_smillyBlackout;
            SetLights(!turningOff);
            if (Application.isPlaying && switchSfx != null)
            {
                if (_switchAudio == null)
                {
                    _switchAudio = gameObject.AddComponent<AudioSource>();
                    _switchAudio.playOnAwake = false;
                    _switchAudio.spatialBlend = 1f;
                    _switchAudio.minDistance = 1f;
                    _switchAudio.maxDistance = 12f;
                    _switchAudio.rolloffMode = AudioRolloffMode.Linear;
                    _switchAudio.dopplerLevel = 0f;
                }
                _switchAudio.PlayOneShot(switchSfx, switchVolume);
            }
            if (objectiveId != ObjectiveId.None && wasOn != _lightsOn)
            {
                MissionEvents.ReportProgress(objectiveId, turningOff ? 1f : -1f);
            }
        }

        /// <summary>
        /// Cho phép hệ thống khác đặt trạng thái đèn mà không cần giả lập thao tác của người chơi.
        /// </summary>
        public void SetLights(bool lightsOn)
        {
            bool previous = LightsOn;
            _smillyBlackout = false;
            _lightsOn = lightsOn;
            ApplyLightState(previous);
        }

        private void ApplyLightState(bool previous)
        {
            bool lightsOn = LightsOn;
            ApplyOutputs(lightsOn);
            if (previous != lightsOn)
            {
                LightsChanged?.Invoke(lightsOn);
                LightingModeController.NotifyIndoorLightsChanged();
            }
        }

        private void LateUpdate()
        {
            // Flicker animations also write directly to the fixture Light components.
            if (IsPowerInterrupted || _smillyBlackout) ApplyOutputs(false);
            else UpdatePanelEmission();
        }

        private void ResolvePanelEmission()
        {
            _emissionBindings.Clear();
            _emissionBlock = new MaterialPropertyBlock();
            for (int index = 0; index < emissivePanels.Length; index++)
            {
                var panel = emissivePanels[index];
                var source = index < emissivePanelLights.Length ? emissivePanelLights[index] : null;
                if (panel == null || source == null) continue;
                var materials = panel.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                    if (materials[slot] != null && materials[slot].HasProperty(EmissionColor))
                    {
                        var originalProperties = new MaterialPropertyBlock();
                        panel.GetPropertyBlock(originalProperties, slot);
                        _emissionBindings.Add(new EmissionBinding
                        {
                            renderer = panel, light = source, slot = slot,
                            color = materials[slot].GetColor(EmissionColor), intensity = Mathf.Max(0.001f, source.intensity),
                            originalProperties = originalProperties
                        });
                    }
            }
        }

        private void UpdatePanelEmission()
        {
            foreach (var binding in _emissionBindings)
            {
                if (binding.renderer == null || binding.light == null) continue;
                float brightness = binding.light.isActiveAndEnabled ? Mathf.Clamp01(binding.light.intensity / binding.intensity) : 0f;
                Color color = brightness > 0f ? binding.color * brightness : Color.black;
                if (binding.initialized && binding.applied == color) continue;
                if (brightness >= 1f)
                {
                    // Restore the authored material path when on; avoid breaking SRP batching with redundant overrides.
                    if (binding.initialized)
                        binding.renderer.SetPropertyBlock(binding.originalProperties.isEmpty ? null : binding.originalProperties, binding.slot);
                    binding.applied = color;
                    binding.initialized = true;
                    continue;
                }
                binding.renderer.GetPropertyBlock(_emissionBlock, binding.slot);
                _emissionBlock.SetColor(EmissionColor, color);
                binding.renderer.SetPropertyBlock(_emissionBlock, binding.slot);
                binding.applied = color;
                binding.initialized = true;
            }
        }

        private void ApplyOutputs(bool lightsOn)
        {
            for (int i = 0; i < _controlledLights.Count; i++)
            {
                Light controlledLight = _controlledLights[i];
                if (controlledLight != null && controlledLight.enabled != lightsOn)
                {
                    controlledLight.enabled = lightsOn;
                }
            }

            for (int i = 0; i < visualsEnabledWhileOn.Length; i++)
            {
                GameObject visual = visualsEnabledWhileOn[i];
                if (visual != null && visual.activeSelf != lightsOn)
                {
                    visual.SetActive(lightsOn);
                }
            }
            UpdatePanelEmission();
        }

        private void ResolveControlledLights()
        {
            _controlledLights.Clear();
            HashSet<Light> uniqueLights = new HashSet<Light>();

            for (int i = 0; i < controlledLightGroups.Length; i++)
            {
                GameObject lightGroup = controlledLightGroups[i];
                if (lightGroup == null)
                {
                    continue;
                }

                Light[] groupLights = lightGroup.GetComponentsInChildren<Light>(true);
                for (int lightIndex = 0; lightIndex < groupLights.Length; lightIndex++)
                {
                    AddUniqueLight(groupLights[lightIndex], uniqueLights);
                }
            }

            for (int i = 0; i < additionalLights.Length; i++)
            {
                AddUniqueLight(additionalLights[i], uniqueLights);
            }

            if (_controlledLights.Count == 0)
            {
                WarnMissingLights();
            }
        }

        private void AddUniqueLight(Light lightToAdd, HashSet<Light> uniqueLights)
        {
            if (lightToAdd != null && uniqueLights.Add(lightToAdd))
            {
                _controlledLights.Add(lightToAdd);
            }
        }

        private void WarnMissingLights()
        {
            if (_warnedMissingLights)
            {
                return;
            }

            Debug.LogWarning(
                $"{nameof(LightSwitchInteract)} on '{name}' has no controlled lights assigned.",
                this);
            _warnedMissingLights = true;
        }
    }
}
