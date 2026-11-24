using System.Collections;
using System.Reflection;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class MenuMusicTimelineTests
{
    [Test]
    public void SmillyNegativeZImportFront_RemainsAimedAtTheCamera()
    {
        Vector3 correctedFace = Quaternion.Euler(3.62f, 180f, 180f) * Vector3.back;
        Vector3 faceWithoutAuthoredYaw = Quaternion.Euler(3.62f, 0f, 180f) * Vector3.back;

        Assert.That(Vector3.Dot(correctedFace, Vector3.forward), Is.GreaterThan(0.99f));
        Assert.That(Vector3.Dot(faceWithoutAuthoredYaw, Vector3.forward), Is.LessThan(-0.99f),
            "Omitting authored yaw reverses the source FBX's negative-Z face axis after LookRotation.");
    }

    [UnityTest]
    public IEnumerator PausedListener_UsesSourceSamplesForCues_AndRealtimeForTailLoopAndReopen()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        bool previousListenerPause = AudioListener.pause;
        float previousTimeScale = Time.timeScale;
        GameObject root = null;
        AudioClip clip = null;
        MenuMusicTimeline timeline = null;
        try
        {
            AudioListener.pause = true;
            Time.timeScale = 0f;

            root = new GameObject("MenuMusicTimelineRegression");
            root.AddComponent<AudioListener>();
            AudioSource music = root.AddComponent<AudioSource>();
            AudioSource buttons = root.AddComponent<AudioSource>();
            const int frequency = 22050;
            clip = AudioClip.Create("Menu Timeline Regression", frequency * 120, 1, frequency, false);
            music.clip = clip;
            timeline = root.AddComponent<MenuMusicTimeline>();
            timeline.Configure(music, buttons);

            Assert.That(timeline.StartTimeline(), Is.True);
            Assert.That(music.ignoreListenerPause, Is.True);
            yield return null;
            Assert.That(music.isPlaying, Is.True,
                "Menu playback must start immediately while the listener and game time are paused.");
            int initialSamples = music.timeSamples;
            double pausedDspTime = AudioSettings.dspTime;
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(AudioSettings.dspTime, Is.EqualTo(pausedDspTime).Within(0.005d),
                "This regression setup requires the listener-paused DSP clock to remain frozen.");
            Assert.That(music.timeSamples, Is.GreaterThan(initialSamples),
                "An ignoreListenerPause menu source must keep advancing its playback samples.");

            foreach (float cueTime in new[] { 31f, 37f, 42f, 92f, 111f })
            {
                music.timeSamples = Mathf.RoundToInt(cueTime * frequency);
                Assert.That(timeline.PlaybackSeconds, Is.EqualTo(cueTime).Within(1f / frequency),
                    "The paused-listener clock must reach the anomalous cue at " + cueTime + " seconds.");
            }

            music.timeSamples = Mathf.RoundToInt(116.8f * frequency);
            InvokeUpdate(timeline);
            Assert.That(music.mute, Is.True, "The music must be muted at the start of the silent tail.");
            Assert.That(buttons.mute, Is.True, "Menu button audio must share the silent tail.");

            int sessionBeforeReopen = timeline.SessionId;
            timeline.StopTimeline();
            Assert.That(music.mute, Is.False, "Stopping the menu timeline must restore the source mute state.");
            Assert.That(buttons.mute, Is.False, "Stopping the menu timeline must restore button audio mute state.");
            Assert.That(music.ignoreListenerPause, Is.False, "Stopping must restore the authored listener-pause setting.");

            Assert.That(timeline.StartTimeline(), Is.True);
            Assert.That(timeline.SessionId, Is.GreaterThan(sessionBeforeReopen));
            Assert.That(timeline.LoopIndex, Is.Zero);
            yield return null; // Let the immediate Play establish the realtime baseline.

            SetField(timeline, "_cycleStartRealtime", Time.realtimeSinceStartupAsDouble - 118.801d);
            InvokeUpdate(timeline);
            Assert.That(timeline.LoopIndex, Is.EqualTo(1), "The silent tail must end in a realtime loop at 118.8 seconds.");
            Assert.That(music.mute, Is.False, "Starting the next loop must clear the prior loop's silence state.");

            timeline.StopTimeline();
            Assert.That(timeline.StartTimeline(), Is.True, "The menu timeline must reopen after a completed loop.");
            Assert.That(timeline.LoopIndex, Is.Zero);
            Assert.That(timeline.PlaybackSeconds, Is.LessThan(0.1f));
        }
        finally
        {
            if (timeline != null) timeline.StopTimeline();
            if (root != null) Object.Destroy(root);
            if (clip != null) Object.Destroy(clip);
            AudioListener.pause = previousListenerPause;
            Time.timeScale = previousTimeScale;
        }
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    private static void InvokeUpdate(MenuMusicTimeline timeline) =>
        typeof(MenuMusicTimeline).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(timeline, null);

    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
}
