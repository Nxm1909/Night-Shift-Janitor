using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local scheduler for abnormal events. Evaluates at a bounded interval and
    /// permits at most one Director-managed abnormal to be active at a time.
    /// </summary>
    public sealed class AbnormalEventDirector : MonoBehaviour
    {
        [Header("Context")]
        [SerializeField] private PlayerController player;
        [SerializeField] private MissionSystem missionSystem;
        [SerializeField] private ShiftTimeManager shiftTimeManager;
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private List<AbnormalEvent> events = new();

        [Header("Scheduling")]
        [SerializeField, Min(0.05f)] private float evaluationInterval = 0.5f;
        [SerializeField, Min(0f)] private float randomAttemptDelayMin = 8f;
        [SerializeField, Min(0f)] private float randomAttemptDelayMax = 15f;
        [SerializeField, Min(0f)] private float globalGapAfterEvent = 5f;

        private AbnormalEvent _activeEvent;
        private float _nextEvaluationAt;
        private float _nextRandomAttemptAt;
        private float _globalCooldownUntil;
        private bool _shiftWasRunning;
        private bool _contextErrorReported;

        private void OnEnable()
        {
            _nextEvaluationAt = 0f;
            _shiftWasRunning = false;
            ValidateConfiguration();
        }

        private void OnDisable()
        {
            _activeEvent?.Stop();
            _activeEvent = null;
            _shiftWasRunning = false;
        }

        private void Update()
        {
            if (!HasRequiredContext())
            {
                _activeEvent?.Stop();
                _activeEvent = null;
                _shiftWasRunning = false;
                return;
            }

            if (shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS)
            {
                _activeEvent?.Stop();
                _activeEvent = null;
                _shiftWasRunning = false;
                return;
            }

            float now = Time.time;
            if (_activeEvent != null)
            {
                if (_activeEvent.IsActive && !_activeEvent.HasExpired)
                {
                    return;
                }

                _activeEvent.Stop();
                _activeEvent = null;
                _globalCooldownUntil = now + Mathf.Max(0f, globalGapAfterEvent);
                ScheduleRandomAttempt(now);
                return;
            }

            if (now < _nextEvaluationAt)
            {
                return;
            }

            _nextEvaluationAt = now + Mathf.Max(0.05f, evaluationInterval);

            if (!_shiftWasRunning)
            {
                _shiftWasRunning = true;
                ScheduleRandomAttempt(now);
            }

            if (now < _globalCooldownUntil)
            {
                return;
            }

            AbnormalEvent immediate = FindEligibleImmediateEvent();
            if (immediate != null)
            {
                TryStartEvent(immediate, now);
                return;
            }

            if (now < _nextRandomAttemptAt)
            {
                return;
            }

            ScheduleRandomAttempt(now);
            AbnormalEvent randomEvent = ChooseWeighted(FindEligibleRandomEvents());
            if (randomEvent != null)
            {
                TryStartEvent(randomEvent, now);
            }
        }

        private AbnormalEvent FindEligibleImmediateEvent()
        {
            foreach (AbnormalEvent candidate in events)
            {
                if (IsEligible(candidate) && candidate.TriggerMode == AbnormalTriggerMode.Immediate)
                {
                    return candidate;
                }
            }

            return null;
        }

        private List<AbnormalEvent> FindEligibleRandomEvents()
        {
            var candidates = new List<AbnormalEvent>();
            foreach (AbnormalEvent candidate in events)
            {
                if (IsEligible(candidate)
                    && candidate.TriggerMode == AbnormalTriggerMode.RandomPool
                    && candidate.SelectionWeight > 0f)
                {
                    candidates.Add(candidate);
                }
            }

            return candidates;
        }

        private bool IsEligible(AbnormalEvent candidate)
        {
            return candidate != null
                && candidate.CanActivate()
                && candidate.AreConditionsMet(
                    player.transform.position,
                    missionSystem,
                    shiftTimeManager.CurrentGameHour,
                    stressSystem.CurrentStress);
        }

        private static AbnormalEvent ChooseWeighted(IReadOnlyList<AbnormalEvent> candidates)
        {
            float totalWeight = 0f;
            foreach (AbnormalEvent candidate in candidates)
            {
                totalWeight += candidate.SelectionWeight;
            }

            if (totalWeight <= 0f)
            {
                return null;
            }

            float roll = Random.Range(0f, totalWeight);
            float cumulativeWeight = 0f;
            foreach (AbnormalEvent candidate in candidates)
            {
                cumulativeWeight += candidate.SelectionWeight;
                if (roll < cumulativeWeight)
                {
                    return candidate;
                }
            }

            // Random.Range(float, float) can return the inclusive upper bound.
            return candidates[candidates.Count - 1];
        }

        private void TryStartEvent(AbnormalEvent candidate, float now)
        {
            if (!candidate.TryActivate(player))
            {
                return;
            }

            _activeEvent = candidate;
            ScheduleRandomAttempt(now);
        }

        private void ScheduleRandomAttempt(float now)
        {
            float minimum = Mathf.Max(0f, randomAttemptDelayMin);
            float maximum = Mathf.Max(minimum, randomAttemptDelayMax);
            _nextRandomAttemptAt = now + Random.Range(minimum, maximum);
        }

        private bool HasRequiredContext()
        {
            bool valid = player != null
                && missionSystem != null
                && shiftTimeManager != null
                && stressSystem != null;

            if (!valid && !_contextErrorReported)
            {
                _contextErrorReported = true;
                Debug.LogError(
                    $"[{nameof(AbnormalEventDirector)}] Assign Player, MissionSystem, ShiftTimeManager, and StressSystem.",
                    this);
            }

            return valid;
        }

        private void ValidateConfiguration()
        {
            HasRequiredContext();
            foreach (AbnormalEvent abnormalEvent in events)
            {
                if (abnormalEvent == null)
                {
                    Debug.LogError($"[{nameof(AbnormalEventDirector)}] Event list contains an empty entry.", this);
                    continue;
                }

                abnormalEvent.ValidateForDirector();
            }
        }

        private void OnValidate()
        {
            evaluationInterval = Mathf.Max(0.05f, evaluationInterval);
            randomAttemptDelayMin = Mathf.Max(0f, randomAttemptDelayMin);
            randomAttemptDelayMax = Mathf.Max(randomAttemptDelayMin, randomAttemptDelayMax);
            globalGapAfterEvent = Mathf.Max(0f, globalGapAfterEvent);
        }
    }
}
