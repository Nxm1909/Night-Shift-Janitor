using System;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;
using UnityEngine.Serialization;

namespace NightShiftJanitor.Gameplay.Items
{
    public enum ItemUseKind
    {
        None,
        FlashlightToggle,
        ColaSpeed,
        PythonSleepy,
        TeddyStressRelief
    }

    [Serializable]
    public sealed class ItemUseSettings
    {
        [Header("Use")]
        [SerializeField] private ItemUseKind kind;
        [SerializeField] private string prompt = "[E] Sử dụng {itemName}";
        [SerializeField, Min(0f)] private float holdDuration = 0.4f;
        [SerializeField, TextArea] private string unavailableMessage =
            "Mình cảm thấy chưa nên sử dụng {itemName} lúc này.";
        [SerializeField] private bool consumesOnSuccess = true;

        [Header("SFX")]
        [SerializeField] private AudioClip useSfx;
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;
        [SerializeField, Min(0f)] private float sfxFadeOutSeconds = 0.25f;
        [SerializeField] private bool loopSfxWhileUsing = true;

        [Header("Cola")]
        [Tooltip("Walking/running speed while the cola lasts.")]
        [SerializeField, Min(0.01f)] private float colaSpeedMultiplier = 1.25f;
        [Tooltip("Item-use speed while the cola lasts (use durations are divided by it).")]
        [SerializeField, Min(0.01f)] private float colaInteractionMultiplier = 1.25f;
        [SerializeField, Min(0f)] private float colaDurationSeconds = 30f;

        [Header("Python A-Z")]
        [SerializeField, Min(0)] private int safeStressTarget = 24;
        [SerializeField, Min(0f)] private float sleepyDurationSeconds = 10f;
        [FormerlySerializedAs("sleepyPulseIntervalSeconds")]
        [SerializeField, Min(0.05f)] private float sleepyBlurCycleSeconds = 1f;

        [Header("Teddy Bear")]
        [SerializeField] private StressEventDefinition stressDefinition;

        public ItemUseKind Kind => kind;
        public string Prompt => prompt;
        public float HoldDuration => holdDuration;
        public bool ConsumesOnSuccess => consumesOnSuccess;
        public AudioClip UseSfx => useSfx;
        public float SfxVolume => sfxVolume;
        public float SfxFadeOutSeconds => sfxFadeOutSeconds;
        public bool LoopSfxWhileUsing => loopSfxWhileUsing;
        public float ColaSpeedMultiplier => colaSpeedMultiplier;
        public float ColaInteractionMultiplier => colaInteractionMultiplier;
        public float ColaDurationSeconds => colaDurationSeconds;
        public int SafeStressTarget => safeStressTarget;
        public float SleepyDurationSeconds => sleepyDurationSeconds;
        public float SleepyBlurCycleSeconds => sleepyBlurCycleSeconds;
        public StressEventDefinition StressDefinition => stressDefinition;

        public string GetPrompt(string itemName)
        {
            return NightShiftJanitor.Localization.GameLocalization.Text(
                string.IsNullOrWhiteSpace(prompt) ? "[E] Sử dụng {itemName}" : prompt)
                .Replace("{itemName}", itemName);
        }

        public string GetUnavailableMessage(string itemName)
        {
            return NightShiftJanitor.Localization.GameLocalization.Text(
                string.IsNullOrWhiteSpace(unavailableMessage)
                    ? "Mình cảm thấy chưa nên sử dụng {itemName} lúc này." : unavailableMessage)
                .Replace("{itemName}", itemName);
        }

        internal void ClampValues()
        {
            holdDuration = Mathf.Max(0f, holdDuration);
            sfxVolume = Mathf.Clamp01(sfxVolume);
            sfxFadeOutSeconds = Mathf.Max(0f, sfxFadeOutSeconds);
            colaSpeedMultiplier = Mathf.Max(0.01f, colaSpeedMultiplier);
            colaInteractionMultiplier = Mathf.Max(0.01f, colaInteractionMultiplier);
            colaDurationSeconds = Mathf.Max(0f, colaDurationSeconds);
            safeStressTarget = Mathf.Max(0, safeStressTarget);
            sleepyDurationSeconds = Mathf.Max(0f, sleepyDurationSeconds);
            sleepyBlurCycleSeconds = Mathf.Max(0.05f, sleepyBlurCycleSeconds);
        }
    }
}
