using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public sealed class UITransitionAudio : MonoBehaviour
    {
        public static void Play(AudioClip clip, float volume)
        {
            if (!Application.isPlaying || clip == null) return;
            var root = new GameObject("Day UI Transition SFX");
            var source = root.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = true;
            source.clip = clip;
            source.volume = volume;
            source.Play();
            root.AddComponent<UITransitionAudio>().StartCoroutine(Cleanup(root, clip.length));
        }

        private static IEnumerator Cleanup(GameObject root, float duration)
        {
            yield return new WaitForSecondsRealtime(duration + 0.1f);
            Destroy(root);
        }
    }
}
