using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Bridges a scene-local StressTriggerZone UnityEvent to one visual animation.
    /// </summary>
    public sealed class StressEventAnimationDriver : MonoBehaviour
    {
        [SerializeField] private StressEmitter emitter;
        [SerializeField] private MonoBehaviour animationBehaviour;
        [SerializeField] private bool debugTrace;

        private ITriggerEventAnimation _animation;
        private Coroutine _resetRoutine;

        public StressEmitter Emitter => emitter;
        public MonoBehaviour AnimationBehaviour => animationBehaviour;
        public float CooldownRemaining
        {
            get
            {
                if (emitter == null || emitter.StressSystem == null || emitter.Definition == null)
                {
                    return 0f;
                }

                return emitter.StressSystem.GetCooldownRemaining(emitter.Definition.CooldownGroup);
            }
        }

        private void Reset()
        {
            if (emitter == null)
            {
                emitter = GetComponent<StressEmitter>();
            }
        }

        private void Awake()
        {
            if (emitter == null)
            {
                emitter = GetComponent<StressEmitter>();
            }

            ResolveAnimation();
        }

        private void OnDisable()
        {
            StopResetRoutine();
            _animation?.ResetToInitialState();
        }

        /// <summary>
        /// UnityEvent entry point. StressTriggerZone invokes this before its emitter.
        /// </summary>
        public void PlayIfCooldownReady()
        {
            if (!CanPlay())
            {
                return;
            }

            PlayAndScheduleReset();
        }

        /// <summary>
        /// Development-only full event entry point used by the custom Inspector.
        /// </summary>
        public void TriggerForDebug()
        {
            if (!CanPlay())
            {
                return;
            }

            PlayAndScheduleReset();
            emitter.Trigger();
        }

        /// <summary>
        /// Development-only visual preview that does not change stress or cooldown state.
        /// </summary>
        public void PlayVisualOnly()
        {
            if (!ResolveAnimation())
            {
                return;
            }

            _animation.Play();
        }

        /// <summary>
        /// Restores this visual and clears only this event's cooldown group.
        /// </summary>
        public void ResetEventForDebug()
        {
            StopResetRoutine();
            _animation?.ResetToInitialState();

            if (emitter?.StressSystem != null && emitter.Definition?.CooldownGroup != null)
            {
                emitter.StressSystem.ResetCooldown(emitter.Definition.CooldownGroup);
            }
        }

        public void ResetVisual()
        {
            StopResetRoutine();
            _animation?.ResetToInitialState();
        }

        private bool CanPlay()
        {
            if (!ResolveAnimation() || emitter == null || emitter.StressSystem == null || emitter.Definition == null)
            {
                return false;
            }

            if (!emitter.StressSystem.isActiveAndEnabled || !emitter.StressSystem.IsReady)
            {
                return false;
            }

            if (!emitter.Definition.IsValid(out string error))
            {
                Debug.LogWarning(error, emitter.Definition);
                return false;
            }

            if (CooldownRemaining > 0f)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (debugTrace)
                {
                    Debug.Log($"[StressEventAnimationDriver] '{name}' skipped; cooldown={CooldownRemaining:0.###}s", this);
                }
#endif
                return false;
            }

            return true;
        }

        private void PlayAndScheduleReset()
        {
            _animation.Play();
            StopResetRoutine();

            float cooldown = emitter.Definition.CooldownGroup != null
                ? emitter.Definition.CooldownGroup.CooldownSeconds
                : 0f;

            if (cooldown <= 0f)
            {
                _animation.ResetToInitialState();
                return;
            }

            _resetRoutine = StartCoroutine(ResetAfterCooldown(cooldown));
        }

        private IEnumerator ResetAfterCooldown(float cooldown)
        {
            yield return new WaitForSeconds(cooldown);
            _resetRoutine = null;
            _animation?.ResetToInitialState();
        }

        private bool ResolveAnimation()
        {
            if (_animation != null)
            {
                return true;
            }

            if (animationBehaviour != null)
            {
                _animation = animationBehaviour as ITriggerEventAnimation;
            }

            if (_animation == null)
            {
                foreach (MonoBehaviour candidate in GetComponents<MonoBehaviour>())
                {
                    if (candidate is ITriggerEventAnimation animation)
                    {
                        animationBehaviour = candidate;
                        _animation = animation;
                        break;
                    }
                }
            }

            if (_animation == null)
            {
                Debug.LogError("StressEventAnimationDriver requires a MonoBehaviour implementing ITriggerEventAnimation.", this);
                return false;
            }

            return true;
        }

        private void StopResetRoutine()
        {
            if (_resetRoutine == null)
            {
                return;
            }

            StopCoroutine(_resetRoutine);
            _resetRoutine = null;
        }
    }
}
