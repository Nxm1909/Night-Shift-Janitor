using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Save
{
    /// <summary>
    /// Provides a scene-stable runtime identity and the current shift's removal ledger.
    /// An id written into the scene file can end up on several objects (an object copied with Ctrl+D, or a group of
    /// light switches that all got their parent's id): such a shared id would make every save fail as a duplicate, so
    /// each object that carries one uses its own hierarchy path instead (deterministic: the same for every run).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PersistentWorldObject : MonoBehaviour
    {
        private static readonly HashSet<string> RemovedIds = new HashSet<string>(StringComparer.Ordinal);
        [SerializeField, HideInInspector] private string _stableId;
        private string _runtimeId;
        private string _resolvedId;
        /// <summary>Per loaded scene: the ids that more than one object of the scene carries in the file.</summary>
        private static readonly Dictionary<int, HashSet<string>> SharedIdsByScene = new Dictionary<int, HashSet<string>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRemovedLedger()
        {
            RemovedIds.Clear();
            SharedIdsByScene.Clear();
            SceneManager.sceneUnloaded -= ForgetScene;
            SceneManager.sceneUnloaded += ForgetScene;
        }

        private static void ForgetScene(Scene scene) => SharedIdsByScene.Remove(scene.handle);

        public string StableId => !string.IsNullOrEmpty(_runtimeId) ? "r:" + _runtimeId : SceneId;

        /// <summary>The id from the scene file, or the hierarchy path when another object of the scene has the same one.</summary>
        private string SceneId
        {
            get
            {
                if (_resolvedId != null) return _resolvedId;
                if (string.IsNullOrEmpty(_stableId) || !gameObject.scene.IsValid()) return _stableId;
                _resolvedId = SharedIds(gameObject.scene).Contains(_stableId) ? BuildSceneId(transform) : _stableId;
                return _resolvedId;
            }
        }

        private static HashSet<string> SharedIds(Scene scene)
        {
            if (SharedIdsByScene.TryGetValue(scene.handle, out HashSet<string> shared)) return shared;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            shared = new HashSet<string>(StringComparer.Ordinal);
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (PersistentWorldObject item in root.GetComponentsInChildren<PersistentWorldObject>(true))
                {
                    if (string.IsNullOrEmpty(item._stableId) || seen.Add(item._stableId)) continue;
                    shared.Add(item._stableId);
                    counts[item._stableId] = counts.TryGetValue(item._stableId, out int n) ? n + 1 : 2;
                }
            SharedIdsByScene[scene.handle] = shared;
            foreach (var pair in counts)
                Debug.LogWarning($"[Save] {pair.Value} objects in '{scene.name}' share the save id '{pair.Key}'; " +
                                 "each uses its own hierarchy path instead.");
            return shared;
        }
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
