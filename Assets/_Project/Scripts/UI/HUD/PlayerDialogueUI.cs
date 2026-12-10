using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using NightShiftJanitor.Localization;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;

namespace NightShiftJanitor.UI
{
    /// <summary>In-game subtitles and opt-in player thoughts above the hotbar.</summary>
    public sealed partial class PlayerDialogueUI : MonoBehaviour
    {
        private const float DefaultReadSeconds = 2f;
        private const float BaseCharacterSeconds = 0.082f;
        [SerializeField] private AudioClip thoughtSfx;
        [SerializeField, Range(0f, 1f)] private float thoughtVolume = 0.3f;
        [FormerlySerializedAs("thoughtPlaybackSpeed")]
        [SerializeField, Range(0.5f, 3f)] private float dialoguePlaybackSpeed = 1.25f;
        /// <summary>Typing speed with the player's text-speed preference (Settings > Gameplay).</summary>
        private float PlaybackSpeed => dialoguePlaybackSpeed * GameSettings.TextSpeedMultiplier;

        private static PlayerDialogueUI _gameplayDialogue;
        private RectTransform _canvasRect;
        private Image _frame;
        private CanvasGroup _group;
        private TextMeshProUGUI _text;
        private TextMeshProUGUI _speakerText;
        private string _currentSpeaker;
        private bool _currentIsThought;
        private Sprite _frameSprite;
        private AudioSource _thoughtAudio;
        private int[] _beatSamples;
        private bool _playTypingSound;
        private Image _blackout;
        private Coroutine _sequence;
        private string _currentLine = string.Empty;
        private Transform[] _lookTargets;
        private Vector3[] _lookPoints;
        private bool[] _usesLookPoints;
        private IInteractable _secondLineInteractable;
        private System.Action _onSecondFocusComplete;
        private System.Action _onComplete;
        private System.IDisposable _lineHudLease;
        private bool _revealImmediately, _advanceLine, _allowAdvance;
        private int _lineStartedFrame, _lastAdvanceFrame = -1;

        public bool IsRevealing => IsPlaying && _text && _text.maxVisibleCharacters < _text.textInfo.characterCount;

        public void AdvanceDialogue()
        {
            if (!IsPlaying || IsChoosing || !_allowAdvance || Time.timeScale <= 0f ||
                Time.frameCount <= _lineStartedFrame || _lastAdvanceFrame == Time.frameCount) return;
            _lastAdvanceFrame = Time.frameCount;
            if (IsRevealing) _revealImmediately = true;
            else _advanceLine = true;
        }

        private void Update()
        {
            if (Keyboard.current?.enterKey.wasPressedThisFrame == true ||
                Keyboard.current?.numpadEnterKey.wasPressedThisFrame == true ||
                TouchControls.PrimaryPressedThisFrame()) AdvanceDialogue();
        }

        public bool IsPlaying => _sequence != null;

        private void LateUpdate()
        {
            UpdateChoicesAndWarning();
            if (_text == null || _currentLine.Length == 0) return;
            UpdateLocalizedLine();
            ResizeFrame();
            if (_thoughtAudio.isPlaying)
            {
                _thoughtAudio.pitch = PlaybackSpeed;
                _thoughtAudio.volume = thoughtVolume;
            }
        }

        // Bilingual(vi, en) packs both wordings into one string: BilingualStart + vi + BilingualSplit + en. Control characters
        // never typed in a line, and never shown: every text the dialogue draws goes through Resolve first.
        private const char BilingualStart = '\u001E', BilingualSplit = '\u001F';

        /// <summary>
        /// A line, speaker name or choice for this dialogue that follows the language when the player switches it
        /// mid-line (GameLocalization.Pair picks one wording up front, so a line or an open choice would stay in the
        /// old language). Only meaningful as an argument to PlayerDialogueUI: elsewhere use GameLocalization.Pair.
        /// Plain strings still work everywhere (they are looked up with GameLocalization.Text, as before).
        /// </summary>
        public static string Bilingual(string vietnamese, string english) =>
            BilingualStart + (vietnamese ?? string.Empty) + BilingualSplit + (english ?? string.Empty);

        /// <summary>The words to show now for a dialogue source: a Bilingual pair, or a table lookup.</summary>
        private static string Resolve(string source)
        {
            if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
            if (source[0] == BilingualStart)
            {
                int split = source.IndexOf(BilingualSplit, 1);
                if (split > 0) return GameLocalization.Pair(source.Substring(1, split - 1), source.Substring(split + 1));
                return GameLocalization.Text(source.Substring(1));
            }
            return GameLocalization.Text(source);
        }

        private void UpdateLocalizedLine()
        {
            string localized = _currentLine switch
            {
                "gì thế nhỉ" => GameLocalization.Pair(_currentLine, "What was that?"),
                "mình cần bật đèn..." => GameLocalization.Pair(_currentLine, "I need to turn on the lights..."),
                _ => Resolve(_currentLine)
            };
            string speaker = string.IsNullOrEmpty(_currentSpeaker) ? _currentSpeaker : Resolve(_currentSpeaker);
            // Older Marce lines still include the name in their localized text.
            if (localized.StartsWith("Marce:", System.StringComparison.Ordinal))
            {
                speaker = "Marce";
                localized = localized.Substring("Marce:".Length).TrimStart();
            }
            _speakerText.text = string.IsNullOrEmpty(speaker) ? string.Empty : speaker;
            _speakerText.gameObject.SetActive(!string.IsNullOrEmpty(speaker));
            if(_currentIsThought&&!localized.StartsWith("(",System.StringComparison.Ordinal))localized="("+localized+")";
            if (_text.text == localized) return;
            _text.text = localized;
            ResizeFrame(force: true);
            _text.ForceMeshUpdate();
        }

        public static PlayerDialogueUI Show(params string[] lines)
            => ShowSequence(null, null, null, lines);

        public static PlayerDialogueUI ShowThought(params string[] lines)
            => ShowSequence(null, null, null, lines, playTypingSound: true);

        /// <summary>A thought whose last line stays on screen until <paramref name="done"/> returns true.</summary>
        public static PlayerDialogueUI ShowThoughtUntil(System.Func<bool> done, params string[] lines)
            => ShowSequence(null, null, null, lines, playTypingSound: true, holdLastUntil: done);

        public static PlayerDialogueUI ShowConversation(params (string Text, bool IsPlayer)[] lines)
            => ShowConversation(null, lines);

        public static PlayerDialogueUI ShowConversation(string speaker, params (string Text, bool IsPlayer)[] lines)
        {
            var text = new string[lines.Length];
            var playerLines = new bool[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                (text[i], playerLines[i]) = lines[i];
            return ShowSequence(null, null, null, text, playerLines: playerLines, conversation: true, speaker: speaker);
        }

        public static PlayerDialogueUI ShowForSeconds(float seconds, params string[] lines)
            => ShowSequence(null, null, null, lines, lineSeconds: seconds);

        public static PlayerDialogueUI ShowBlackout(float seconds, float fadeSeconds, System.Action onCovered, string line)
            => ShowSequence(null, null, null, new[] { line }, lineSeconds: seconds, blackout: true,
                blackoutFadeSeconds: fadeSeconds, onBlackoutCovered: onCovered);

        public static PlayerDialogueUI ShowWithCameraTargets(Transform first, Transform second, params string[] lines)
            => ShowSequence(new[] { first, second }, null, null, lines);

        public static PlayerDialogueUI ShowWithCameraTargets(Transform first, Vector3 secondPoint, params string[] lines)
            => ShowSequence(new[] { first, (Transform)null }, new[] { Vector3.zero, secondPoint }, new[] { false, true }, lines);

        public static PlayerDialogueUI ShowThoughtWithCameraTargets(
            Vector3 firstPoint,
            Vector3 secondPoint,
            IInteractable secondLineInteractable,
            System.Action onSecondFocusComplete,
            System.Action onComplete,
            params string[] lines)
            => ShowSequence(
                new Transform[2],
                new[] { firstPoint, secondPoint },
                new[] { true, true },
                lines,
                secondLineInteractable,
                playTypingSound: true,
                onSecondFocusComplete: onSecondFocusComplete,
                onComplete: onComplete);

        private static PlayerDialogueUI ShowSequence(
            Transform[] targets,
            Vector3[] points,
            bool[] usesPoints,
            string[] lines,
            IInteractable secondLineInteractable = null,
            float lineSeconds = DefaultReadSeconds,
            bool blackout = false,
            bool playTypingSound = false,
            System.Action onSecondFocusComplete = null,
            System.Action onComplete = null,
            float blackoutFadeSeconds = 0f,
            System.Action onBlackoutCovered = null,
            bool[] playerLines = null,
            bool conversation = false,
            string speaker = null,
            System.Func<bool> holdLastUntil = null)
        {
            if (_gameplayDialogue == null)
                new GameObject("Player Dialogue").AddComponent<PlayerDialogueUI>();
            var dialogue = _gameplayDialogue;
            dialogue.Clear();
            if (lines == null || lines.Length == 0) return dialogue;
            if (conversation) dialogue._lineHudLease = BeginInteraction();
            if (blackout) dialogue.SetBlackout(true);
            dialogue._lookTargets = targets;
            dialogue._lookPoints = points;
            dialogue._usesLookPoints = usesPoints;
            dialogue._secondLineInteractable = secondLineInteractable;
            dialogue._onSecondFocusComplete = onSecondFocusComplete;
            dialogue._onComplete = onComplete;
            dialogue._allowAdvance = true;
            dialogue._sequence = dialogue.StartCoroutine(dialogue.Play(lines, lineSeconds, blackoutFadeSeconds,
                onBlackoutCovered, playTypingSound, playerLines, speaker, holdLastUntil));
            return dialogue;
        }

        private void Awake()
        {
            _gameplayDialogue = this;
            _thoughtAudio = gameObject.AddComponent<AudioSource>();
            _thoughtAudio.playOnAwake = false;
            _thoughtAudio.loop = true;
            _thoughtAudio.spatialBlend = 0f;
            _thoughtAudio.priority = 64;

            var root = new GameObject("Dialogue Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(transform, false);
            _canvasRect = root.GetComponent<RectTransform>();
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            var panel = new GameObject("Dialogue Frame", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            panel.transform.SetParent(_canvasRect, false);
            var rect = panel.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0);
            rect.anchoredPosition = new Vector2(0, 220);
            rect.sizeDelta = new Vector2(860, 104);
            _frame = panel.GetComponent<Image>();
            _frameSprite = CreateRoundedFrameSprite();
            _frame.sprite = _frameSprite;
            _frame.type = Image.Type.Sliced;
            _frame.color = new Color(0.012f, 0.012f, 0.015f, 0.9f);
            _frame.raycastTarget = false;
            _group = panel.GetComponent<CanvasGroup>();
            _group.alpha = 0;
            _group.interactable = false;
            _group.blocksRaycasts = false;
            var label = new GameObject("Dialogue Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(panel.transform, false);
            var labelRect = label.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(24, 14);
            labelRect.offsetMax = new Vector2(-24, -14);
            _text = label.GetComponent<TextMeshProUGUI>();
            _text.font = TMP_Settings.defaultFontAsset;
            _text.fontSize = 36;
            _text.color = Color.white;
            _text.alignment = TextAlignmentOptions.Center;
            _text.raycastTarget = false;
            var nameLabel = new GameObject("Dialogue Speaker", typeof(RectTransform), typeof(TextMeshProUGUI));
            nameLabel.transform.SetParent(panel.transform, false);
            var nameRect = nameLabel.GetComponent<RectTransform>();
            nameRect.anchorMin = nameRect.anchorMax = new Vector2(.5f, 1);
            nameRect.pivot = new Vector2(.5f, 0);
            nameRect.anchoredPosition = new Vector2(0, 8);
            nameRect.sizeDelta = new Vector2(860, 42);
            _speakerText = nameLabel.GetComponent<TextMeshProUGUI>();
            _speakerText.font = _text.font;
            _speakerText.fontSize = 30;
            _speakerText.color = new Color(.8f, .8f, .8f);
            _speakerText.alignment = TextAlignmentOptions.Center;
            _speakerText.raycastTarget = false;
            nameLabel.SetActive(false);
            GameLocalization.Changed += OnLanguageChanged;
        }

        /// <summary>The line re-resolves every LateUpdate; open choices and the warning follow here.</summary>
        private void OnLanguageChanged()
        {
            RefreshChoiceTexts();
            RefreshWarningText();
        }

        private void ResizeFrame(bool force = false)
        {
            float canvasWidth = _canvasRect.rect.width;
            float maxWidth = _blackout != null && _blackout.gameObject.activeSelf ? 1440f : 1300f;
            float width = Mathf.Min(maxWidth, (canvasWidth > 0f ? canvasWidth : 1920f) * 0.86f);
            var rect = _frame.rectTransform;
            if (!force && Mathf.Approximately(rect.sizeDelta.x, width)) return;
            float height = _text.GetPreferredValues(_text.text, width - 48f, 0f).y;
            rect.sizeDelta = new Vector2(width, Mathf.Max(76f, Mathf.Ceil(height) + 28f));
        }

        private static Sprite CreateRoundedFrameSprite()
        {
            const int size = 48;
            const int radius = 14;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "Dialogue Frame Corners",
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Abs(x + 0.5f - size * 0.5f) - (size * 0.5f - radius));
                    float dy = Mathf.Max(0f, Mathf.Abs(y + 0.5f - size * 0.5f) - (size * 0.5f - radius));
                    byte alpha = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy)));
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f,
                0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        private IEnumerator Play(string[] lines, float lineSeconds, float blackoutFadeSeconds,
            System.Action onBlackoutCovered, bool playTypingSound, bool[] playerLines, string speaker,
            System.Func<bool> holdLastUntil = null)
        {
            if (blackoutFadeSeconds > 0f)
            {
                _blackout.color = Color.clear;
                yield return FadeBlackout(0f, 1f, blackoutFadeSeconds, fadeText: false);
                onBlackoutCovered?.Invoke();
            }
            for (int i = 0; i < lines.Length; i++)
            {
                if (i == 1 && _secondLineInteractable != null)
                    NightShiftJanitor.Core.SceneLookup.Find<PlayerInteraction>()?.SetTemporaryTarget(_secondLineInteractable);

                if (_lookTargets != null && i < _lookTargets.Length)
                {
                    if (_usesLookPoints != null && i < _usesLookPoints.Length && _usesLookPoints[i])
                    {
                        var look = PlayerLook.Instance;
                        var onFocusComplete = i == 1 ? _onSecondFocusComplete : null;
                        if (look != null)
                            look.FocusOn(_lookPoints[i], 0.55f, interruptible: false, onComplete: onFocusComplete);
                        else
                            onFocusComplete?.Invoke();
                    }
                    else
                        PlayerLook.Instance?.FocusOn(_lookTargets[i], 0.45f);
                }
                _currentLine = lines[i] ?? string.Empty;
                // The source, not the translation: UpdateLocalizedLine resolves it every frame, so it follows a
                // language switch ("You" could not be looked up back to "Bạn").
                _currentSpeaker = playerLines != null && playerLines[i]
                    ? Bilingual("Bạn", "You") : speaker;
                _currentIsThought = playerLines==null&&playTypingSound;
                _playTypingSound = playerLines == null ? playTypingSound : playerLines[i];
                _text.maxVisibleCharacters = 0;
                _revealImmediately = false; _advanceLine = false;
                _lineStartedFrame = Time.frameCount;
                UpdateLocalizedLine();
                _group.alpha = 1;
                bool npcLine = playerLines != null ? !playerLines[i] : !_currentIsThought && _speakerText.gameObject.activeSelf;
                _npcVoicePitch = npcLine && !string.IsNullOrWhiteSpace(_currentLine) ? VoicePitch(Resolve(_currentSpeaker)) : 0f;
                _lettersSinceSyllable = 1;   // the first letter of a line already speaks
                yield return RevealLine();
                if (holdLastUntil != null && i == lines.Length - 1)
                    while (!holdLastUntil()) yield return null;   // a held thought ignores skip presses
                else
                {
                    // A reveal press only completes this line; a fresh press advances it.
                    float readTime = 0f;
                    while (readTime < lineSeconds && !_advanceLine)
                    { readTime += Time.deltaTime; yield return null; }
                }
            }
            if (blackoutFadeSeconds > 0f)
                yield return FadeBlackout(1f, 0f, blackoutFadeSeconds, fadeText: true);
            _sequence = null;
            Clear();
        }

        private IEnumerator RevealLine()
        {
            if (_playTypingSound && _thoughtAudio.clip != thoughtSfx)
            {
                _thoughtAudio.clip = thoughtSfx;
                _beatSamples = FindBeatSamples(thoughtSfx);
            }
            bool hasAudio = _playTypingSound && _beatSamples is { Length: > 0 };
            if (hasAudio)
            {
                _thoughtAudio.pitch = PlaybackSpeed;
                _thoughtAudio.volume = thoughtVolume;
                _thoughtAudio.Play();
            }

            int nextBeat = 0;
            int previousSample = 0;
            float pendingCharacters = 0f;
            bool sourcePaused = false;
            while (_text.maxVisibleCharacters < _text.textInfo.characterCount)
            {
                if (Time.timeScale <= 0f || (hasAudio && AudioListener.pause))
                {
                    if (hasAudio && !sourcePaused && Time.timeScale <= 0f && !AudioListener.pause)
                    {
                        _thoughtAudio.Pause();
                        sourcePaused = true;
                    }
                    yield return null;
                    continue;
                }
                if (sourcePaused)
                {
                    _thoughtAudio.UnPause();
                    sourcePaused = false;
                }

                if (_revealImmediately) break;

                int beats = 0;
                if (hasAudio && _thoughtAudio.isPlaying)
                {
                    // Sample positions already account for pitch changes and audio pauses.
                    int sample = _thoughtAudio.timeSamples;
                    if (sample < previousSample)
                    {
                        beats = _beatSamples.Length - nextBeat;
                        nextBeat = 0;
                    }
                    while (nextBeat < _beatSamples.Length && _beatSamples[nextBeat] <= sample)
                    {
                        nextBeat++;
                        beats++;
                    }
                    previousSample = sample;
                }
                else
                {
                    pendingCharacters += Time.unscaledDeltaTime * PlaybackSpeed / BaseCharacterSeconds;
                    beats = Mathf.FloorToInt(pendingCharacters);
                    pendingCharacters -= beats;
                }
                while (beats-- > 0 && _text.maxVisibleCharacters < _text.textInfo.characterCount)
                {
                    RevealNextCharacter();
                    SpeakRevealedLetter();
                }
                yield return null;
            }
            if (hasAudio) _thoughtAudio.Stop();
            _text.maxVisibleCharacters = int.MaxValue;
        }

        // NPC voice: a mumbled syllable as the letters come out (every second letter, never faster than a mouth can
        // move), the "talking" style of games without voice acting. 0 = the line is not an NPC's.
        private float _npcVoicePitch;
        private float _nextSyllableAt;
        private int _lettersSinceSyllable;
        private const float MinSyllableSeconds = 0.075f;

        private void SpeakRevealedLetter()
        {
            if (_npcVoicePitch <= 0f || _text.maxVisibleCharacters <= 0) return;
            int index = Mathf.Min(_text.maxVisibleCharacters, _text.textInfo.characterCount) - 1;
            char letter = _text.textInfo.characterInfo[index].character;
            if (!char.IsLetterOrDigit(letter)) { _lettersSinceSyllable = 1; return; }   // a pause, then a new word
            if (++_lettersSinceSyllable < 2 || Time.unscaledTime < _nextSyllableAt) return;
            _lettersSinceSyllable = 0;
            _nextSyllableAt = Time.unscaledTime + MinSyllableSeconds;
            NightShiftJanitor.Audio.GameSfx.PlayVoiceSyllable(_npcVoicePitch);
        }

        /// <summary>One shared mumble, pitched for who is talking: a child higher, the guard lower.</summary>
        private static float VoicePitch(string speaker)
        {
            string name = (speaker ?? string.Empty).ToLowerInvariant();
            if (name.Contains("marce")) return 1.35f;
            if (name.Contains("guard") || name.Contains("bảo vệ")) return 0.82f;
            if (name.Contains("shopkeeper") || name.Contains("cửa hàng")) return 0.95f;
            return 1f;
        }

        private void RevealNextCharacter()
        {
            int count = _text.textInfo.characterCount;
            int index = _text.maxVisibleCharacters;
            while (index < count && char.IsWhiteSpace(_text.textInfo.characterInfo[index].character)) index++;
            if (index < count) index++;
            while (index < count)
            {
                char next = _text.textInfo.characterInfo[index].character;
                UnicodeCategory category = char.GetUnicodeCategory(next);
                if (!char.IsWhiteSpace(next) && category != UnicodeCategory.NonSpacingMark &&
                    category != UnicodeCategory.SpacingCombiningMark && category != UnicodeCategory.EnclosingMark) break;
                index++;
            }
            _text.maxVisibleCharacters = index;
        }

        private static int[] FindBeatSamples(AudioClip clip)
        {
            if (clip == null || clip.samples == 0) return System.Array.Empty<int>();
            var pcm = new float[clip.samples * clip.channels];
            if (!clip.GetData(pcm, 0)) return System.Array.Empty<int>();

            var beats = new List<int>();
            int window = Mathf.Max(1, clip.frequency / 200);
            bool aboveThreshold = false;
            for (int start = 0; start + window <= clip.samples; start += window)
            {
                float energy = 0f;
                int end = (start + window) * clip.channels;
                for (int index = start * clip.channels; index < end; index++)
                    energy += pcm[index] * pcm[index];
                float rms = Mathf.Sqrt(energy / (window * clip.channels));
                if (rms >= 0.06f && !aboveThreshold)
                {
                    if (beats.Count == 0 || start - beats[beats.Count - 1] >= clip.frequency / 20)
                        beats.Add(start);
                    aboveThreshold = true;
                }
                else if (rms < 0.025f) aboveThreshold = false;
            }
            return beats.ToArray();
        }

        private IEnumerator FadeBlackout(float start, float end, float seconds, bool fadeText)
        {
            float elapsed = 0f;
            while (elapsed < seconds)
            {
                float alpha = Mathf.SmoothStep(start, end, elapsed / seconds);
                _blackout.color = new Color(0f, 0f, 0f, alpha);
                if (fadeText) _group.alpha = alpha;
                yield return null;
                elapsed += Time.deltaTime;
            }

            _blackout.color = new Color(0f, 0f, 0f, end);
            if (fadeText) _group.alpha = end;
        }

        public void Clear()
        {
            CancelChoices();
            _lineHudLease?.Dispose();
            _lineHudLease = null;
            if (_sequence != null) StopCoroutine(_sequence);
            _sequence = null;
            if (_thoughtAudio != null) _thoughtAudio.Stop();
            _allowAdvance = false; _revealImmediately = false; _advanceLine = false;
            _currentLine = string.Empty;
            _currentSpeaker = null;
            if (_speakerText) { _speakerText.text = string.Empty; _speakerText.gameObject.SetActive(false); }
            _lookTargets = null;
            _lookPoints = null;
            _usesLookPoints = null;
            if (_secondLineInteractable != null)
                NightShiftJanitor.Core.SceneLookup.Find<PlayerInteraction>()?.ClearTemporaryTarget(_secondLineInteractable);
            _secondLineInteractable = null;
            SetBlackout(false);
            if (_group != null) _group.alpha = 0;
            if (_text != null)
            {
                _text.maxVisibleCharacters = int.MaxValue;
                _text.text = string.Empty;
            }
            _onSecondFocusComplete = null;
            var onComplete = _onComplete;
            _onComplete = null;
            onComplete?.Invoke();
        }

        private void SetBlackout(bool visible)
        {
            if(!_group||!_text)return;
            if (_blackout == null && visible)
            {
                var background = new GameObject("Dialogue Blackout", typeof(RectTransform), typeof(Image));
                _blackout = background.GetComponent<Image>();
                _blackout.color = Color.black;
                _blackout.raycastTarget = false;
                var rect = _blackout.rectTransform;
                rect.SetParent(_canvasRect, false);
                rect.SetAsFirstSibling();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }

            if (_blackout != null)
            {
                _blackout.gameObject.SetActive(visible);
                _blackout.color = Color.black;
            }
            var frame = (RectTransform)_group.transform;
            frame.anchorMin = frame.anchorMax = new Vector2(0.5f, visible ? 0.5f : 0f);
            frame.anchoredPosition = visible ? Vector2.zero : new Vector2(0, _interactionDepth>0?64:220);
            frame.sizeDelta = visible ? new Vector2(1440, 230) : new Vector2(860, 104);
            _text.fontSize = visible ? 52f : 36f;
        }

        private void OnDisable(){Clear();_interactionDepth=1;ReleaseHud();}

        private void OnDestroy()
        {
            GameLocalization.Changed -= OnLanguageChanged;
            if (_gameplayDialogue == this) _gameplayDialogue = null;
            if (_frameSprite == null) return;
            Destroy(_frameSprite.texture);
            Destroy(_frameSprite);
        }
    }
}
