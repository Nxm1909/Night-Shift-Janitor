using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using NightShiftJanitor.Gameplay.TimeShift; // doi lai cho khop namespace chua enum SkyPreset trong project

/// <summary>
/// Nhan SkyPreset (enum) tu SkyController.onSkyPresetChanged va render bau troi
/// bang cach crossfade mem giua SkyPresetData hien tai va preset moi.
/// Gan method SetSkyPreset() vao Inspector cua SkyController (Events - Output).
/// </summary>
public sealed class SkyRenderer : MonoBehaviour
{
    [Serializable]
    public struct SkyPresetEntry
    {
        public SkyPreset preset;
        public SkyPresetData data;
    }

    [Header("References")]
    [SerializeField] private Material skyboxMaterial; // material dung shader "TimeShift/SkyGradient"
    [SerializeField] private Light sunLight;

    [Tooltip("Disable for an enclosed interior that uses the scene's fixed sun and ambient lighting settings.")]
    [SerializeField] private bool driveEnvironmentLighting = true;
    [SerializeField, Min(0.2f)] private float environmentUpdateInterval = 1f;
    [SerializeField, Range(0f, 1f)] private float outdoorReflectionIntensity = 1f;

    [Header("Preset Mapping (gan du 3 preset: AFTERNOON, SUNSET, NIGHT)")]
    [SerializeField] private SkyPresetEntry[] presetMap;

    [Header("Transition")]
    [Tooltip("Thoi gian (giay) de crossfade mem giua 2 preset")]
    [SerializeField] private float crossfadeDuration = 3f;
    [Tooltip("Greater than 1 darkens earlier within the hour, while still reaching Night exactly at its threshold.")]
    [SerializeField, Range(1f, 5f)] private float duskDarkeningPower = 2.4f;

    private SkyPresetData _current;
    private Coroutine _fadeRoutine;
    private float _nextEnvironmentUpdate;
    private bool _shiftTransition;
    private float _shiftTransitionStart;
    private Color _startTop, _startHorizon, _startSun, _startAmbient, _startFog;
    private float _startIntensity, _startRotation, _startFogDensity;
    private float _startNightBlend;
    private Material _runtimeSkybox;
    private Material _previousSkybox;
    private bool _hasEnvironmentState;
    private Color _outdoorSunColor, _outdoorAmbient;
    private float _outdoorSunIntensity, _outdoorSunRotation;
    private Color _outdoorFog;
    private float _outdoorFogDensity;
    private bool _environmentNeedsUpdate;
    private bool _needsProbeFallback = true;

    public bool DrivesEnvironmentLighting => driveEnvironmentLighting;

    /// <summary>The sky keeps animating indoors; only its environment contribution is suspended.</summary>
    public void SetEnvironmentLightingEnabled(bool enabled)
    {
        if (driveEnvironmentLighting == enabled) return;
        driveEnvironmentLighting = enabled;
        if (!enabled) return;
        _needsProbeFallback = true;
        ApplyOutdoorEnvironment();
        _environmentNeedsUpdate = true;
        _nextEnvironmentUpdate = 0f;
    }

    private void ApplyOutdoorEnvironment()
    {
        if (!_hasEnvironmentState) return;
        if (sunLight != null)
        {
            sunLight.color = _outdoorSunColor;
            sunLight.intensity = _outdoorSunIntensity;
            Vector3 rotation = sunLight.transform.eulerAngles;
            sunLight.transform.eulerAngles = new Vector3(_outdoorSunRotation, rotation.y, rotation.z);
        }
        RenderSettings.ambientMode = AmbientMode.Skybox;
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.ambientLight = _outdoorAmbient;
        // Supply a neutral fallback while the asynchronous skybox probe update completes.
        if (_needsProbeFallback)
        {
            var ambientProbe = new SphericalHarmonicsL2();
            ambientProbe.AddAmbientLight(_outdoorAmbient.linear);
            RenderSettings.ambientProbe = ambientProbe;
            _needsProbeFallback = false;
        }
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.reflectionIntensity = outdoorReflectionIntensity;
        RenderSettings.fogColor = _outdoorFog;
        RenderSettings.fogDensity = _outdoorFogDensity;
    }

    private void Awake()
    {
        if (skyboxMaterial == null) return;

        _previousSkybox = RenderSettings.skybox;
        _runtimeSkybox = new Material(skyboxMaterial);
        skyboxMaterial = _runtimeSkybox;
        RenderSettings.skybox = _runtimeSkybox;
    }

    private void OnDestroy()
    {
        if (_runtimeSkybox == null) return;

        if (RenderSettings.skybox == _runtimeSkybox)
            RenderSettings.skybox = _previousSkybox;
        Destroy(_runtimeSkybox);
    }

    public void BeginShiftTransition()
    {
        _shiftTransition = crossfadeDuration > 0f;
        _shiftTransitionStart = Time.time;
        if (skyboxMaterial != null)
        {
            _startTop = skyboxMaterial.GetColor("_TopColor");
            _startHorizon = skyboxMaterial.GetColor("_HorizonColor");
            _startNightBlend = skyboxMaterial.GetFloat("_NightBlend");
        }
        if (sunLight != null)
        {
            _startSun = _hasEnvironmentState ? _outdoorSunColor : sunLight.color;
            _startIntensity = _hasEnvironmentState ? _outdoorSunIntensity : sunLight.intensity;
            _startRotation = _hasEnvironmentState ? _outdoorSunRotation : sunLight.transform.eulerAngles.x;
        }
        _startAmbient = _hasEnvironmentState ? _outdoorAmbient : RenderSettings.ambientLight;
        _startFog = RenderSettings.fogColor;
        _startFogDensity = RenderSettings.fogDensity;
    }

    public void CancelShiftTransition() => _shiftTransition = false;

    private void OnDisable() => CancelShiftTransition();
    private void LateUpdate() => UpdateEnvironmentIfNeeded();

    private void UpdateEnvironmentIfNeeded()
    {
        if (!driveEnvironmentLighting || !_environmentNeedsUpdate || Time.unscaledTime < _nextEnvironmentUpdate) return;
        DynamicGI.UpdateEnvironment();
        _nextEnvironmentUpdate = Time.unscaledTime + environmentUpdateInterval;
        _environmentNeedsUpdate = false;
    }

    public static float EvaluateDuskBlend(float progress, float power)
    {
        return 1f - Mathf.Pow(1f - Mathf.Clamp01(progress), Mathf.Max(1f, power));
    }

    /// <summary>Clock-driven lighting; also deterministic when seeking/restoring the shift clock.</summary>
    public void ApplyTimeBlend(SkyPreset fromPreset, SkyPreset toPreset, float progress)
    {
        var from = FindData(fromPreset);
        var to = FindData(toPreset);
        if (from == null || to == null) return;
        if (_fadeRoutine != null)
        {
            StopCoroutine(_fadeRoutine);
            _fadeRoutine = null;
        }
        float blend = fromPreset == SkyPreset.SUNSET && toPreset == SkyPreset.NIGHT
            ? EvaluateDuskBlend(progress, duskDarkeningPower) : Mathf.Clamp01(progress);
        ApplyLerp(from, to, blend);
        _current = to;
    }

    /// <summary>
    /// Method nay se duoc goi moi khi SkyController doi preset.
    /// Gan trong Inspector: SkyController -> On Sky Preset Changed -> + -> keo GameObject nay vao -> chon SkyRenderer.SetSkyPreset (Dynamic SkyPreset).
    /// </summary>
    public void SetSkyPreset(SkyPreset preset)
    {
        SkyPresetData target = FindData(preset);
        if (target == null)
        {
            Debug.LogWarning("[SkyRenderer] Chua gan SkyPresetData cho preset: " + preset, this);
            return;
        }

        if (_fadeRoutine != null) StopCoroutine(_fadeRoutine);
        _fadeRoutine = StartCoroutine(CrossfadeTo(target));
    }

    private SkyPresetData FindData(SkyPreset preset)
    {
        for (int i = 0; i < presetMap.Length; i++)
        {
            if (presetMap[i].preset == preset) return presetMap[i].data;
        }
        return null;
    }

    private IEnumerator CrossfadeTo(SkyPresetData target)
    {
        // Lan dau: ap dung ngay, khong fade
        if (_current == null)
        {
            ApplyLerp(target, target, 1f);
            _current = target;
            yield break;
        }

        SkyPresetData from = _current;
        _current = target; // update ngay de neu bi interrupt, preset tiep theo fade tu dung diem

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime / Mathf.Max(0.01f, crossfadeDuration);
            ApplyLerp(from, target, Mathf.Clamp01(t));
            yield return null;
        }
    }

    private void ApplyLerp(SkyPresetData from, SkyPresetData to, float t)
    {
        Color top = Color.Lerp(from.skyColorTop, to.skyColorTop, t);
        Color horizon = Color.Lerp(from.skyColorHorizon, to.skyColorHorizon, t);
        float nightBlend = Mathf.Lerp(from.nightPanoramaBlend, to.nightPanoramaBlend, t);
        Color sunColor = Color.Lerp(from.sunColor, to.sunColor, t);
        float sunIntensity = Mathf.Lerp(from.sunIntensity, to.sunIntensity, t);
        float sunRotX = Mathf.Lerp(from.sunRotationX, to.sunRotationX, t);
        Color ambient = Color.Lerp(from.ambientColor, to.ambientColor, t);
        Color fog = Color.Lerp(from.fogColor, to.fogColor, t);
        float fogDensity = Mathf.Lerp(from.fogDensity, to.fogDensity, t);

        if (_shiftTransition)
        {
            float weight = Mathf.Clamp01((Time.time - _shiftTransitionStart) / Mathf.Max(0.01f, crossfadeDuration));
            top = Color.Lerp(_startTop, top, weight);
            horizon = Color.Lerp(_startHorizon, horizon, weight);
            nightBlend = Mathf.Lerp(_startNightBlend, nightBlend, weight);
            sunColor = Color.Lerp(_startSun, sunColor, weight);
            sunIntensity = Mathf.Lerp(_startIntensity, sunIntensity, weight);
            sunRotX = Mathf.LerpAngle(_startRotation, sunRotX, weight);
            ambient = Color.Lerp(_startAmbient, ambient, weight);
            fog = Color.Lerp(_startFog, fog, weight);
            fogDensity = Mathf.Lerp(_startFogDensity, fogDensity, weight);
            if (weight >= 1f) _shiftTransition = false;
        }

        if (skyboxMaterial != null)
        {
            skyboxMaterial.SetColor("_TopColor", top);
            skyboxMaterial.SetColor("_HorizonColor", horizon);
            skyboxMaterial.SetFloat("_NightBlend", nightBlend);
        }

        _environmentNeedsUpdate |= !_hasEnvironmentState || Mathf.Abs(sunIntensity - _outdoorSunIntensity) > 0.0001f || ambient != _outdoorAmbient;
        _outdoorSunColor = sunColor;
        _outdoorSunIntensity = sunIntensity;
        _outdoorSunRotation = sunRotX;
        _outdoorAmbient = ambient;
        _outdoorFog = fog;
        _outdoorFogDensity = fogDensity;
        _hasEnvironmentState = true;
        if (driveEnvironmentLighting) ApplyOutdoorEnvironment();
        
        // Time progress is published every frame; do not request GI readback on every tick.
        UpdateEnvironmentIfNeeded();
    }
}
