using System;
using System.Collections;
using System.Threading.Tasks;
using UnityEngine;

namespace NightShiftJanitor.Localization
{
    /// <summary>Transient player-loop loader; destroyed as soon as both locale tables are ready.</summary>
    public sealed class GameLocalizationLoader : MonoBehaviour
    {
        public void Run(IEnumerator operation, TaskCompletionSource<bool> completion) =>
            StartCoroutine(Load(operation, completion));

        private IEnumerator Load(IEnumerator operation, TaskCompletionSource<bool> completion)
        {
            while (true)
            {
                bool next;
                try { next = operation.MoveNext(); }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                    Debug.LogException(error);
                    Destroy(gameObject);
                    yield break;
                }
                if (!next) break;
                yield return operation.Current;
            }
            completion.TrySetResult(true);
            Destroy(gameObject);
        }
    }
}
