using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.AR;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.Rendering;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// The AR exorcism inside the mobile game. Tapping the shift's QR code (ArQrBoard) pauses the game, starts ARCore,
    /// loads the AR scene on top (ArLaunch tells it which zone) and hides the game's cameras, canvases and audio
    /// listener. The AR scene hides a copy of the code in the room; once the player finds it the map appears and the code
    /// is used for this shift (like the hand sigil, once per shift). Leaving unloads the scene, stops ARCore, restores
    /// the game and pays the reward (money and a little less stress) if every monster was banished.
    /// </summary>
    public sealed class MobileArMinigame : MonoBehaviour
    {
        public const string ArScenePath = "Assets/_Project/AR/Scenes/ARMinigame.unity";
        const int StressRelief = 15;

        public static bool Running { get; private set; }

        readonly List<Behaviour> _hidden = new List<Behaviour>();
        GameObject _toast;
        Text _toastText;
        float _toastUntil;

        public static bool TryLaunch(ArQrBoard board)
        {
            if (Running || board == null) return false;
            var bootstrapper = SceneLookup.Find<DayBootstrapper>();
            if (bootstrapper != null && !bootstrapper.CanPauseGameplay) return false;
            var host = new GameObject("Mobile AR Minigame").AddComponent<MobileArMinigame>();
            host.StartCoroutine(host.Run(board.AreaId, bootstrapper));
            return true;
        }

        IEnumerator Run(string areaId, DayBootstrapper bootstrapper)
        {
            Running = true;
            bootstrapper?.PauseGameplay();
            Toast(GameLocalization.Pair("Đang mở camera AR...", "Opening the AR camera..."), 30f);
            yield return null;   // let the toast draw before ARCore blocks a moment

            ArPhrase error = new ArPhrase("?", "?");
            yield return ArXrControl.Start(e => error = e);
            if (error != null)
            {
                Done(bootstrapper, FailureMessage(error));
                yield break;
            }

            Scene game = SceneManager.GetActiveScene();
            HideToast();
            HideGame();
            MobileGraphics.SetArMode(true);
            LinkArText(true);
            ArMinigameOutcome outcome = null;
            bool closed = false;
            ArLaunch.Begin(new ArLaunchRequest
            {
                AreaId = areaId,
                MapShown = MarkUsedThisShift,
                Closed = o => { outcome = o; closed = true; },
            });

            AsyncOperation load = SceneManager.LoadSceneAsync(ArScenePath, LoadSceneMode.Additive);
            if (load == null)
            {
                ArLaunch.Clear();
                LinkArText(false);
                ArXrControl.Stop();
                MobileGraphics.SetArMode(false);
                RestoreGame();
                Done(bootstrapper, GameLocalization.Pair("Bản build này thiếu scene AR", "This build has no AR scene"));
                yield break;
            }
            yield return load;
            Scene ar = SceneManager.GetSceneByPath(ArScenePath);
            if (ar.IsValid()) SceneManager.SetActiveScene(ar);   // the AR scene's lighting, no game fog
            while (!closed) yield return null;

            if (game.IsValid()) SceneManager.SetActiveScene(game);
            if (ar.IsValid() && ar.isLoaded) yield return SceneManager.UnloadSceneAsync(ar);
            ArLaunch.Clear();
            LinkArText(false);
            ArXrControl.Stop();
            MobileGraphics.SetArMode(false);
            RestoreGame();
            Done(bootstrapper, Reward(outcome));
        }

        /// <summary>Pays a won minigame; the message for every ending.</summary>
        static string Reward(ArMinigameOutcome outcome)
        {
            if (outcome == null) return null;
            if (outcome.Failure != null) return FailureMessage(outcome.Failure);
            if (!outcome.Won)
                return outcome.Started
                    ? GameLocalization.Pair("Nhiệm vụ AR thất bại. Mã QR đã biến mất đến ca sau.", "AR task failed. The QR code is gone until the next shift.")
                    : null;

            int money = ArSyncHost.ConfiguredReward();
            if (money > 0)
            {
                var economy = EconomySystem.Instance;
                if (economy != null) economy.AddMoney(money, "AR exorcism");
                else if (PlayerDataManager.Instance?.Data?.economy != null) PlayerDataManager.Instance.Data.economy.money += money;
            }
            var stress = SceneLookup.Find<StressSystem>();
            if (stress != null && stress.IsReady) stress.SetStress(Mathf.Max(0, stress.CurrentStress - StressRelief));
            string amount = NightShiftJanitor.UI.HudStyle.Money(money);
            return GameLocalization.Pair($"Trừ tà thành công: +{amount}, bớt căng thẳng", $"Exorcism done: +{amount}, less stress");
        }

        /// <summary>Why AR could not open, all in the game's current language.</summary>
        static string FailureMessage(ArPhrase reason) =>
            GameLocalization.Pair("Không mở được nhiệm vụ AR: " + reason.Vietnamese, "Could not open the AR task: " + reason.English);

        // ── AR texts follow the game's language ───────────────────────────────

        bool _arTextLinked;

        /// <summary>While the AR scene is up its texts come from GameLocalization and follow its language changes.</summary>
        void LinkArText(bool on)
        {
            if (on == _arTextLinked) return;
            _arTextLinked = on;
            if (on)
            {
                ArText.Pair = GameLocalization.Pair;
                GameLocalization.Changed += ArText.RaiseChanged;
            }
            else
            {
                GameLocalization.Changed -= ArText.RaiseChanged;
                ArText.Pair = null;
            }
        }

        /// <summary>The hidden code was found and the map is up: no more AR code this shift.</summary>
        static void MarkUsedThisShift()
        {
            var run = PlayerDataManager.Instance != null ? PlayerDataManager.Instance.Data?.run : null;
            if (run != null) run.arRewardDay = Mathf.Max(1, run.currentDay);
            ArQrBoard.RefreshAll();
        }

        void Done(DayBootstrapper bootstrapper, string message)
        {
            if (!string.IsNullOrEmpty(message)) Toast(message, 4f);
            else HideToast();
            bootstrapper?.ResumeGameplay();
            Running = false;
            StartCoroutine(DestroyWhenToastEnds());
        }

        IEnumerator DestroyWhenToastEnds()
        {
            while (_toast != null && _toast.activeSelf && Time.unscaledTime < _toastUntil) yield return null;
            Destroy(gameObject);
        }

        // ── hiding the game under the AR scene ─────────────────────────────────

        void HideGame()
        {
            _hidden.Clear();
            foreach (var camera in FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) Hide(camera);
            foreach (var listener in FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) Hide(listener);
            foreach (var events in FindObjectsByType<EventSystem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) Hide(events);
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (canvas.isRootCanvas) Hide(canvas);
        }

        void Hide(Behaviour behaviour)
        {
            if (behaviour == null || !behaviour.enabled) return;
            behaviour.enabled = false;
            _hidden.Add(behaviour);
        }

        void RestoreGame()
        {
            foreach (var behaviour in _hidden)
                if (behaviour != null) behaviour.enabled = true;
            _hidden.Clear();
        }

        // ── toast ──────────────────────────────────────────────────────────────

        void Toast(string message, float seconds)
        {
            if (_toast == null)
            {
                _toast = new GameObject("AR Toast");
                _toast.transform.SetParent(transform, false);
                var canvas = _toast.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 450;
                var scaler = _toast.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
                panel.transform.SetParent(_toast.transform, false);
                var rect = (RectTransform)panel.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.anchoredPosition = new Vector2(0f, 150f);
                rect.sizeDelta = new Vector2(1100f, 72f);
                var image = panel.GetComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0.75f);
                image.raycastTarget = false;
                var text = new GameObject("Text", typeof(RectTransform), typeof(Text));
                text.transform.SetParent(panel.transform, false);
                var textRect = (RectTransform)text.transform;
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = textRect.offsetMax = Vector2.zero;
                _toastText = text.GetComponent<Text>();
                _toastText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _toastText.fontSize = 30;
                _toastText.alignment = TextAnchor.MiddleCenter;
                _toastText.color = new Color(0.92f, 0.9f, 0.86f);
                _toastText.raycastTarget = false;
            }
            _toastText.text = message;
            _toast.SetActive(true);
            _toastUntil = Time.unscaledTime + seconds;
        }

        void HideToast()
        {
            if (_toast != null) _toast.SetActive(false);
        }

        void Update()
        {
            if (_toast != null && _toast.activeSelf && Time.unscaledTime >= _toastUntil) _toast.SetActive(false);
        }

        void OnDestroy()
        {
            LinkArText(false);
            if (!Running) return;
            // destroyed mid-way (scene reload): never leave the game hidden or AR running
            Running = false;
            ArLaunch.Clear();
            ArXrControl.Stop();
            MobileGraphics.SetArMode(false);
            RestoreGame();
        }
    }
}
