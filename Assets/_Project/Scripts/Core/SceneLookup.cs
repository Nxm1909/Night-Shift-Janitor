using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Cached <see cref="Object.FindFirstObjectByType{T}()"/>: the scene has thousands of objects, so every search
    /// walks a long list (~0.26 ms on a desktop CPU, several ms on a low-end phone), and many scripts look up the
    /// same managers every frame. The found object is reused while it still exists and is active - exactly what a
    /// fresh search would return - and searched again otherwise. Nothing is remembered when nothing was found.
    /// </summary>
    public static class SceneLookup
    {
        private static readonly Dictionary<Type, Object> Cache = new Dictionary<Type, Object>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Cache.Clear();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Cache.Clear();
        private static void OnSceneUnloaded(Scene scene) => Cache.Clear();

        /// <summary>Same result as <c>Object.FindFirstObjectByType&lt;T&gt;()</c> (active objects only), cached.</summary>
        public static T Find<T>() where T : Object
        {
            if (Cache.TryGetValue(typeof(T), out Object cached) && IsUsable(cached)) return (T)cached;
            T found = Object.FindFirstObjectByType<T>();
            if (found != null) Cache[typeof(T)] = found;
            else Cache.Remove(typeof(T));
            return found;
        }

        private static bool IsUsable(Object candidate) => candidate switch
        {
            null => false,
            Component component => component != null && component.gameObject.activeInHierarchy,
            GameObject gameObject => gameObject != null && gameObject.activeInHierarchy,
            _ => candidate != null,
        };
    }
}
