using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// New game only: the VHS intro film with its soundtrack, then the game fades in from the film's closing black
    /// with the player standing just inside the gate, the controls card, and the guard's arrival scene from there
    /// (the film already showed the walk to the gate). Hold Esc to skip the film.
    /// </summary>
    public sealed partial class CampusArrivalCutscene
    {
        [Header("New game intro")]
        [SerializeField] private VideoClip introVideo;
        [Tooltip("The same film with English subtitles and title cards burned in; played when the game is in English.")]
        [SerializeField] private VideoClip introVideoEnglish;
        private VideoClip IntroFilm => GameLocalization.Language == 1 && introVideoEnglish != null ? introVideoEnglish : introVideo;
        [Tooltip("The film's sound: the phone game music, then the room, the phone, the moped and the night at the gate.")]
        [SerializeField] private AudioClip introSoundtrack;
        [Tooltip("Where the player stands when the game fades in after the film (feet on the floor).")]
        [SerializeField] private Vector3 introStandPosition = new Vector3(55.01f, -0.06f, 22.27f);
        [SerializeField] private float introStandYaw;
        [Tooltip("Camera pitch at the fade-in (negative looks up).")]
        [SerializeField] private float introStandPitch;
        [Tooltip("Film time from which its picture is black (it steps down to black before the end).")]
        [SerializeField, Min(0f)] private float introBlackFromSeconds = 59.3f;
        [SerializeField, Min(.1f)] private float introFadeInSeconds = 1.8f;
        [Header("Intro voices and subtitles")]
        [Tooltip("The spoken lines in order: the mother's three (with her burned-in subtitles), then Hưng's sigh and his \"hmm\".")]
        [SerializeField] private AudioClip[] introVoiceLines = System.Array.Empty<AudioClip>();
        [Tooltip("Film time of each line (a line never starts before the previous one has finished).")]
        [SerializeField] private float[] introVoiceTimes = { 9f, 11.5f, 15.35f, 18.2f, 24.2f };
        [SerializeField, Range(0f, 1f)] private float introVoiceVolume = 1f;


        private Coroutine _introRoutine;
        private GameObject _introRoot;
        private RenderTexture _introTexture;
        private bool _arriveStanding, _arrivedFromIntro;

        private bool IsIntroPlaying => _introRoutine != null;

        private bool ShouldPlayIntro(PlayerSaveData data) => introVideo != null && data?.run != null &&
            data.run.currentDay == 1 && !data.run.introCutsceneSeen && !data.run.campusArrivalSeen;

        private IEnumerator PlayIntro()
        {
            PrepareArrival();
            Stage = "IntroFilm";
            LockArrivalControls();
            HorrorScreens.HideGameplayHud(this);
            shift?.SetCinematicPaused(this, true);

            BuildIntroCanvas(out RawImage picture, out Image backdrop, out Image black);
            var video = _introRoot.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.source = VideoSource.VideoClip;
            video.clip = IntroFilm;
            video.renderMode = VideoRenderMode.RenderTexture;
            _introTexture = new RenderTexture((int)IntroFilm.width, (int)IntroFilm.height, 0, RenderTextureFormat.ARGB32);
            _introTexture.Create();
            video.targetTexture = _introTexture;
            picture.texture = _introTexture;
            video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            video.isLooping = false;
            video.audioOutputMode = VideoAudioOutputMode.None;
            var voice = _introRoot.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 0f;
            voice.ignoreListenerPause = true;
            voice.volume = introVoiceVolume;
            NightShiftJanitor.Audio.AudioVolumes.Route(voice, NightShiftJanitor.Audio.AudioCategory.Voice);
            int nextVoice = 0;
            double voiceFreeAt = 0;
            var music = _introRoot.AddComponent<AudioSource>();
            music.playOnAwake = false;
            music.spatialBlend = 0f;
            music.ignoreListenerPause = true;
            music.clip = introSoundtrack;
            NightShiftJanitor.Audio.AudioVolumes.Route(music, NightShiftJanitor.Audio.AudioCategory.Music);

            bool ended = false, failed = false;
            video.loopPointReached += _ => ended = true;
            video.errorReceived += (_, message) => { failed = true; Debug.LogWarning("[Intro] " + message, this); };
            video.Prepare();
            float deadline = Time.realtimeSinceStartup + 10f;
            while (!video.isPrepared && !failed && Time.realtimeSinceStartup < deadline) yield return null;

            bool placed = false;
            if (video.isPrepared && !failed)
            {
                video.Play();
                if (music.clip != null) music.Play();
                float skipHeld = 0f;
                deadline = Time.realtimeSinceStartup + (float)IntroFilm.length + 5f;
                while (!ended && !failed && Time.realtimeSinceStartup < deadline)
                {
                    // No uninitialised texture before the first decoded frame.
                    if (video.frame >= 0) picture.enabled = true;
                    if (!placed && video.time >= introBlackFromSeconds) { PlaceAtIntroStand(); placed = true; }
                    // The spoken lines with their subtitles; a long line pushes the next one back a little.
                    while (introVoiceLines != null && nextVoice < introVoiceLines.Length && nextVoice < introVoiceTimes.Length &&
                           video.time >= System.Math.Max(introVoiceTimes[nextVoice], voiceFreeAt))
                    {
                        AudioClip line = introVoiceLines[nextVoice++];
                        if (line == null) continue;
                        voice.PlayOneShot(line, introVoiceVolume);
                        voiceFreeAt = video.time + line.length + .1f;
                    }
                    bool held = (Keyboard.current != null && Keyboard.current.escapeKey.isPressed) || TouchControls.ScreenHeldToSkip;
                    skipHeld = held ? skipHeld + Time.unscaledDeltaTime : 0f;
                    ShowIntroSkipHint(held, skipHeld);
                    // The held Esc must not open the pause menu once the film is gone.
                    if (skipHeld >= Mathf.Max(.1f, skipHoldSeconds)) { _consumeEscapeUntilReleased = true; break; }
                    yield return null;
                }
                HideSkipHint();
                if (!ended)
                {
                    // Skipped: close to black quickly and let the music fall away with it.
                    float from = music.volume;
                    for (float t = 0f; t < .35f; t += Time.unscaledDeltaTime)
                    {
                        black.color = new Color(0f, 0f, 0f, t / .35f);
                        music.volume = Mathf.Lerp(from, 0f, t / .35f);
                        yield return null;
                    }
                }
            }
            black.color = Color.black;
            picture.enabled = false;
            backdrop.enabled = false;   // only the fade layer stays, so fading it out reveals the world
            video.Stop();
            music.Stop();
            voice.Stop();
            if (!placed) PlaceAtIntroStand();
            if (Run != null) Run.introCutsceneSeen = true;

            // A beat of black, then the game fades in where the film left off.
            yield return new WaitForSecondsRealtime(.35f);
            for (float t = 0f; t < introFadeInSeconds; t += Time.unscaledDeltaTime)
            {
                black.color = new Color(0f, 0f, 0f, 1f - Mathf.SmoothStep(0f, 1f, t / introFadeInSeconds));
                yield return null;
            }
            black.color = Color.clear;
            DestroyIntroCanvas();

            bool closed = false;
            ControlsTutorialCard.Show(true, () => closed = true);
            while (!closed) yield return null;

            HorrorScreens.RestoreGameplayHud(this);
            shift?.SetCinematicPaused(this, false);
            _introRoutine = null;
            _arriveStanding = true;
            Begin();
        }

        private void PlaceAtIntroStand()
        {
            float bottom = capsule.center.y - capsule.height * .5f;
            capsule.enabled = false;
            player.transform.SetPositionAndRotation(introStandPosition - Vector3.up * bottom, Quaternion.Euler(0f, introStandYaw, 0f));
            capsule.enabled = true;
            look.RestoreCameraPitch(introStandPitch);
            movement.RestoreVelocity(Vector3.zero);
            LightingModeController.NotifyTeleported(player.transform);
        }

        private void BuildIntroCanvas(out RawImage picture, out Image backdrop, out Image black)
        {
            _introRoot = new GameObject("Intro Film", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _introRoot.transform.SetParent(transform, false);
            var canvas = _introRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 890;   // under the skip hint (900)
            backdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            backdrop.transform.SetParent(_introRoot.transform, false);
            StretchIntro(backdrop.rectTransform);
            backdrop.color = Color.black;
            picture = new GameObject("Film", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter)).GetComponent<RawImage>();
            picture.transform.SetParent(_introRoot.transform, false);
            StretchIntro(picture.rectTransform);
            var fit = picture.GetComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fit.aspectRatio = introVideo.height > 0 ? (float)introVideo.width / introVideo.height : 16f / 9f;
            picture.raycastTarget = false;
            picture.enabled = false;
            black = new GameObject("Fade", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            black.transform.SetParent(_introRoot.transform, false);
            StretchIntro(black.rectTransform);
            black.color = Color.clear;
            black.raycastTarget = false;
        }

        private static void StretchIntro(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void ShowIntroSkipHint(bool held, float seconds)
        {
            // Touch: the hint shows for a moment after a touch, then while the screen is held.
            if (!held && !TouchControls.TouchedWithin(SkipHintSeconds)) { HideSkipHint(); return; }
            EnsureSkipHint();
            _skipHintRoot.SetActive(true);
            _skipHint.text = SkipHintText;
            _skipFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(seconds / Mathf.Max(.1f, skipHoldSeconds)), 0f);
        }

        private void DestroyIntroCanvas()
        {
            if (_introRoot != null) Destroy(_introRoot);
            _introRoot = null;
            if (_introTexture != null) { _introTexture.Release(); Destroy(_introTexture); }
            _introTexture = null;
        }

        /// <summary>Stops the intro mid-way (scene unload, return to menu) without leaving its overlay behind.</summary>
        private void StopIntro()
        {
            if (_introRoutine == null) return;
            StopCoroutine(_introRoutine);
            _introRoutine = null;
            DestroyIntroCanvas();
            HideSkipHint();
            HorrorScreens.RestoreGameplayHud(this);
            shift?.SetCinematicPaused(this, false);
            if (player) player.UnlockScriptedControls(this);
        }
    }
}
