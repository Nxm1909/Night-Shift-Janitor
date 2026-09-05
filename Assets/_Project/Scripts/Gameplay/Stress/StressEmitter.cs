using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressEmitter : MonoBehaviour
    {
        [SerializeField] private StressEventChannel eventChannel;
        [SerializeField] private StressEventDefinition definition;

        private Coroutine _continuousRoutine;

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

            eventChannel.RaiseRequest(definition, this);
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
            if (_continuousRoutine == null)
            {
                return;
            }

            StopCoroutine(_continuousRoutine);
            _continuousRoutine = null;
        }

        private void OnDisable()
        {
            EndContinuous();
        }

        private IEnumerator EmitContinuously()
        {
            if (definition.ActivationDelay > 0f)
            {
                yield return new WaitForSeconds(definition.ActivationDelay);
            }

            if (definition.InitialTickDelay > 0f)
            {
                yield return new WaitForSeconds(definition.InitialTickDelay);
            }

            var tickWait = new WaitForSeconds(definition.TickInterval);

            while (true)
            {
                eventChannel.RaiseRequest(definition, this);
                yield return tickWait;
            }
        }

        private bool CanEmit()
        {
            if (eventChannel != null && definition != null)
            {
                return true;
            }

            Debug.LogError("StressEmitter requires both an event channel and an event definition.", this);
            return false;
        }
    }
}
