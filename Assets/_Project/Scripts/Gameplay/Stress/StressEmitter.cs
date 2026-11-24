using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressEmitter : MonoBehaviour
    {
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private StressEventDefinition definition;
        [SerializeField] private bool debugTrace;

        private Coroutine _continuousRoutine;

        public StressSystem StressSystem => stressSystem;
        public StressEventDefinition Definition => definition;
        public StressEmitterPhase Phase { get; private set; }
        public StressApplyResult LastApplyResult { get; private set; }

        public void Trigger()
        {
            if (!CanEmit())
            {
                return;
            }

            if (definition.Mode == StressEventMode.Continuous)
            {
                BeginContinuous();
                return;
            }

            ApplyEvent();
        }

        public void SetContinuousActive(bool isActive)
        {
            if (isActive)
            {
                BeginContinuous();
            }
            else
            {
                EndContinuous();
            }
        }

        public void BeginContinuous()
        {
            if (_continuousRoutine != null || !CanEmit())
            {
                return;
            }

            if (definition.Mode != StressEventMode.Continuous)
            {
                Debug.LogWarning($"'{definition.name}' is not configured as a continuous stress event.", this);
                return;
            }

            _continuousRoutine = StartCoroutine(EmitContinuously());
        }

        public void EndContinuous()
        {
            if (_continuousRoutine != null)
            {
                StopCoroutine(_continuousRoutine);
                _continuousRoutine = null;
            }

            Phase = StressEmitterPhase.Idle;
        }

        private void OnDisable()
        {
            EndContinuous();
        }

        private IEnumerator EmitContinuously()
        {
            Phase = StressEmitterPhase.ActivationDelay;
            if (definition.ActivationDelay > 0f)
            {
                yield return new WaitForSeconds(definition.ActivationDelay);
            }

            Phase = StressEmitterPhase.InitialTickDelay;
            if (definition.InitialTickDelay > 0f)
            {
                yield return new WaitForSeconds(definition.InitialTickDelay);
            }

            var tickWait = new WaitForSeconds(definition.TickInterval);
            Phase = StressEmitterPhase.Ticking;

            while (true)
            {
                ApplyEvent();
                yield return tickWait;
            }
        }

        private void ApplyEvent()
        {
            LastApplyResult = stressSystem.ApplyEvent(definition, this);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugTrace)
            {
                Debug.Log($"[StressEmitter] phase={Phase} frame={Time.frameCount} {LastApplyResult}", this);
            }
#endif
        }

        private bool CanEmit()
        {
            if (stressSystem != null && definition != null)
            {
                return true;
            }

            Debug.LogError("StressEmitter requires both a StressSystem and an event definition.", this);
            return false;
        }
    }
}
