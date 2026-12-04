using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Save
{
    /// <summary>Provides a scene-stable runtime identity and the current shift's removal ledger.</summary>
    [DisallowMultipleComponent]
    public sealed class PersistentWorldObject : MonoBehaviour
    {
        private static readonly HashSet<string> RemovedIds = new HashSet<string>(StringComparer.Ordinal);
        [SerializeField, HideInInspector] private string _stableId;
        private string _runtimeId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRemovedLedger() => RemovedIds.Clear();

        public string StableId => !string.IsNullOrEmpty(_runtimeId) ? "r:" + _runtimeId : _stableId;
        public bool IsRuntimeObject => !string.IsNullOrEmpty(_runtimeId);

        public static PersistentWorldObject EnsureIdentity(GameObject target)
        {
            if (target == null) return null;
            PersistentWorldObject identity = target.GetComponent<PersistentWorldObject>();
            if (identity == null) identity = target.AddComponent<PersistentWorldObject>();
            if (string.IsNullOrEmpty(identity._stableId) && string.IsNullOrEmpty(identity._runtimeId))
                identity._stableId = BuildSceneId(target.transform);
            return identity;
        }

        public static bool MarkRemoved(GameObject target)
        {
            PersistentWorldObject identity = EnsureIdentity(target);
            return identity != null && RemovedIds.Add(identity.StableId);
        }

        public static bool IsRemoved(string stableId) => !string.IsNullOrEmpty(stableId) && RemovedIds.Contains(stableId);

        public static string[] CaptureRemovedIds()
        {
            string[] result = new string[RemovedIds.Count];
            RemovedIds.CopyTo(result);
            Array.Sort(result, StringComparer.Ordinal);
            return result;
        }

        public static bool RestoreRemovedIds(IReadOnlyList<string> ids)
        {
            if (ids == null) return false;
            HashSet<string> validated = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(ids[i]) || !validated.Add(ids[i])) return false;
            }
            RemovedIds.Clear();
            foreach (string id in validated) RemovedIds.Add(id);
            return true;
        }

        public static void ClearRemovedIds() => RemovedIds.Clear();

        public void SetRuntimeId(string runtimeId)
        {
            if (string.IsNullOrWhiteSpace(runtimeId)) throw new ArgumentException("A runtime identity is required.", nameof(runtimeId));
            _runtimeId = runtimeId;
        }

        private static string BuildSceneId(Transform target)
        {
            Scene scene = target.gameObject.scene;
            StringBuilder path = new StringBuilder(scene.path);
            if (path.Length == 0) path.Append(scene.name);
            Stack<string> segments = new Stack<string>();
            for (Transform current = target; current != null; current = current.parent)
                segments.Push(current.GetSiblingIndex() + ":" + current.name);
            while (segments.Count > 0) path.Append('/').Append(segments.Pop());
            return "s:" + path;
        }
    }
}
