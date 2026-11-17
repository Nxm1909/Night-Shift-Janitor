using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;
using uPLibrary.Networking.M2Mqtt;
using uPLibrary.Networking.M2Mqtt.Messages;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NightShiftJanitor.Integrations.Adafruit
{
    /// <summary>
    /// Synchronizes X10 lights, Adafruit abnormal controls, and mission progress feeds.
    /// All Unity object access stays on the main thread; the worker owns MQTT operations.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AdafruitLightBridge : MonoBehaviour
    {
        private const string BrokerHost = "io.adafruit.com";
        private const int BrokerPort = 8883;
        private const int DefaultBindingCapacity = 6;
        private const int MaximumQueuedInboundMessages = 128;
        private const string UsernameEnvironmentVariable = "NSJ_ADAFRUIT_USERNAME";
        private const string KeyEnvironmentVariable = "NSJ_ADAFRUIT_KEY";

        [Serializable]
        public sealed class LightBinding
        {
            [SerializeField] private string label;
            [SerializeField] private string feedKey;
            [SerializeField] private LightSwitchInteract lightSwitch;

            public string Label => label;
            public string FeedKey => feedKey;
            public LightSwitchInteract Switch => lightSwitch;
        }

        private enum SignalKind
        {
            Connected,
            Disconnected,
            SessionReady,
            IncomingMessage,
            LocalPublishCompleted,
            MessagePublishCompleted,
            WorkerStopped
        }

        private enum CommandKind
        {
            SynchronizeSession,
            PublishLocalState,
            PublishMessage
        }

        private sealed class NetworkCommand
        {
            public CommandKind Kind;
            public int SessionGeneration;
            public int BindingIndex;
            public bool[] Snapshot;
            public string Topic;
            public string Payload;
            public int PublishedVersion;
            public string[] SnapshotTopics;
            public string[] SnapshotPayloads;
        }

        private sealed class BridgeSignal
        {
            public SignalKind Kind;
            public int SessionGeneration;
            public int BindingIndex;
            public int PublishedVersion;
            public bool Success;
            public string Topic;
            public string Payload;
            public string Detail;
        }

        private sealed class LocalState
        {
            public int SessionGeneration;
            public int Version;
            public bool IsOn;
        }

        private sealed class EchoMarker
        {
            public bool IsOn;
            public long CreatedAt;
        }

        [Header("Adafruit IO")]
        [SerializeField] private bool cloudEnabled = true;
        [SerializeField] private List<LightBinding> bindings = new List<LightBinding>(DefaultBindingCapacity);

        [Header("Gameplay lifecycle")]
        [SerializeField] private DayBootstrapper bootstrapper;
        [SerializeField] private StressEffectsController stressEffects;
        [SerializeField] private DayTransitionController dayTransition;
        [SerializeField] private AbnormalEvent[] lightEffectEvents = new AbnormalEvent[0];
        [SerializeField] private SmillyChaseEncounter smillyChase;
        [SerializeField] private MarceLittleGame marceGame;
        [SerializeField] private WeepingAngelEncounter weepingAngel;
        [SerializeField] private string weepingAngelTriggerFeedKey = "iot-cloud-night-shift-janitor.weeping-angel-trigger";
        [SerializeField] private MissionSystem missionSystem;
        [SerializeField] private string smillyTriggerFeedKey = "iot-cloud-night-shift-janitor.smilly-chase-trigger";
        [SerializeField] private string marceTriggerFeedKey = "iot-cloud-night-shift-janitor.marce-trigger";
        [SerializeField] private string dayProgressFeedKey = "iot-cloud-night-shift-janitor.day-progress";
        [SerializeField] private string campaignProgressFeedKey = "iot-cloud-night-shift-janitor.campaign-progress";
        [SerializeField, Min(1f)] private float progressPublishIntervalSeconds = 1f;

        [Header("Webcam blink metrics (deep learning eye-state model)")]
        [Tooltip("During a shift, publish the player's blink statistics from PlayerBlinkInput (webcam blink detector).")]
        [SerializeField] private bool publishBlinkMetrics = true;
        [SerializeField] private string blinkRateFeedKey = "iot-cloud-night-shift-janitor.blink-rate";
        [SerializeField] private string perclosFeedKey = "iot-cloud-night-shift-janitor.perclos";
        [SerializeField] private string blinkCountFeedKey = "iot-cloud-night-shift-janitor.blink-count";
        [SerializeField] private string longClosuresFeedKey = "iot-cloud-night-shift-janitor.long-closures";
        [SerializeField] private string blinkCameraStatusFeedKey = "iot-cloud-night-shift-janitor.blink-cam-status";
        [Tooltip("Live eye state from the webcam model: 1 while the eyes are closed, 0 when open. Sent on every change "
                 + "(a blink costs 2 data points), as long as the rate budget allows.")]
        [SerializeField] private string eyesClosedFeedKey = "iot-cloud-night-shift-janitor.eyes-closed";
        [Tooltip("Most ordinary blinks per minute sent to the eyes-closed feed (each costs 2 data points). Further blinks "
                 + "still count in blink-count. A held closure (longer than Held Closure Seconds) is not limited by this.")]
        [SerializeField, Range(0, 30)] private int eyeClosuresPerMinute = 15;
        [Tooltip("A closure that has lasted this long is a held closure (the Snatcher moves): it is sent as soon as the "
                 + "rate budget has room, even when the blinks per minute above are used up.")]
        [SerializeField, Min(0.1f)] private float heldClosureSeconds = 0.4f;
        [Tooltip("Shortest gap before a blink-data publish (QoS 0). Game feeds keep Publish Spacing Seconds.")]
        [SerializeField, Min(0.1f)] private float blinkPublishSpacingSeconds = 0.25f;
        [Tooltip("Shortest time between two updates of the same statistic (blink rate, PERCLOS, counts). "
                 + "A value that did not change is not sent again.")]
        [SerializeField, Min(1f)] private float blinkStatisticMinIntervalSeconds = 4f;
        [Tooltip("Data points per minute always kept free for light switches, progress and encounter states, "
                 + "so blink data never delays them.")]
        [SerializeField, Range(0, 40)] private int reservedGamePublishesPerMinute = 10;

        [Header("Connection")]
        [SerializeField, Min(1000)] private int connectTimeoutMilliseconds = 10000;
        [SerializeField, Min(1f)] private float reconnectInitialSeconds = 5f;
        [SerializeField, Min(1f)] private float reconnectMaxSeconds = 60f;

        [Header("Adafruit IO rate limit")]
        [Tooltip("Data points per minute allowed by the account: 60 for Adafruit IO+, 30 for a free account. "
                 + "The bridge uses 90% of it, and halves that for the rest of the run after a throttle notice.")]
        [SerializeField, Range(10, 600)] private int accountDataPointsPerMinute = 60;
        [SerializeField, Min(0.1f)] private float publishSpacingSeconds = 0.6f;
        [SerializeField, Range(1, 60)] private int maxStatePublishesPerMinute = 30;

        [Header("Diagnostics")]
        [SerializeField] private bool debugTrace;

        private static readonly object PublishLimiterLock = new object();
        private static readonly Queue<long> PublishTicks = new Queue<long>();
        private static long LastPublishTick;

        private readonly ConcurrentQueue<NetworkCommand> _networkCommands = new ConcurrentQueue<NetworkCommand>();
        private readonly ConcurrentQueue<BridgeSignal> _signals = new ConcurrentQueue<BridgeSignal>();
        private readonly ConcurrentQueue<BridgeSignal> _incomingMessages = new ConcurrentQueue<BridgeSignal>();
        private readonly ConcurrentDictionary<int, LocalState> _latestLocalStates = new ConcurrentDictionary<int, LocalState>();
        private readonly AutoResetEvent _workerWake = new AutoResetEvent(false);
        private readonly AutoResetEvent _acknowledgementWake = new AutoResetEvent(false);
        private readonly object _echoLock = new object();
        private readonly Dictionary<string, Queue<EchoMarker>> _expectedEchoes = new Dictionary<string, Queue<EchoMarker>>();
        private readonly Dictionary<string, double> _lastWarningTimes = new Dictionary<string, double>();

        private Dictionary<string, int> _bindingIndexByTopic = new Dictionary<string, int>(StringComparer.Ordinal);
        private Dictionary<string, int> _triggerIndexByTopic = new Dictionary<string, int>(StringComparer.Ordinal);
        private GameplaySaveBridge _saveBridge;
        private bool _pendingSmillyState;
        private bool _hasPendingSmillyState;
        private bool _lastObservedSmillyState;
        private bool _hasObservedSmillyState;
        private bool _pendingMarceState;
        private bool _hasPendingMarceState;
        private bool _lastObservedMarceState;
        private bool _hasObservedMarceState;
        private bool _pendingAngelState, _hasPendingAngelState, _lastObservedAngelState, _hasObservedAngelState;
        private int _angelStateVersion;
        private bool _angelStateQueued;
        private double _angelEndGraceUntil;
        private bool _dayProgressDirty;
        private bool _campaignProgressDirty;
        private double _nextProgressPublishTime;
        private int _dayProgressVersion;
        private int _campaignProgressVersion;
        private int _smillyStateVersion;
        private int _marceStateVersion;
        private bool _dayProgressQueued;
        private bool _campaignProgressQueued;
        private Action<bool>[] _switchHandlers;
        private bool[] _pendingRemoteCommands;
        private bool[] _pendingRemoteStates;
        private bool[] _dirtyLocalStates;
        private bool[] _localPublishQueued;
        private int[] _localStateVersions;
        private Queue<double> _localPublishTimes = new Queue<double>();
        private Thread _worker;
        private volatile bool _lifecycleActive;
        private int _workerSignalsDisposed;
        private bool _workerShouldRun;
        private volatile bool _stopRequested;
        private int _workerGeneration;
        private int _activeConnectionGeneration;
        private int _sessionGeneration;
        private bool _networkConnected;
        private volatile bool _gameplaySessionActive;
        private bool _sessionReady;
        private bool _applyingRemoteCommand;
        private double _nextLocalPublishTime;
        private double _serverThrottleUntil;
        private string _username;
        private string _apiKey;
        private string _status = "Not started";
        private int _publishAckId;
        private int _publishAckSucceeded;
        private int _subscribeAckId;
        private byte[] _grantedQosLevels;

        public string Status => _status;
        public bool IsReady => _sessionReady;

        private void Awake()
        {
            AllocateBindingState();
            BuildTopicLookup();
        }

        private void OnEnable()
        {
            _lifecycleActive = true;
            SubscribeGameplayEvents();
            SubscribeSwitchEvents();
            if (missionSystem != null) SubscribeMissionProgress();
            if (bootstrapper != null && bootstrapper.IsGameplayActive)
            {
                BeginGameplaySession();
            }
        }

        private void Start()
        {
            if (!cloudEnabled)
            {
                SetStatus("Cloud sync disabled");
                return;
            }

            if (!ValidateConfiguration(out string error))
            {
                SetStatus("Configuration invalid");
                Debug.LogError($"[{nameof(AdafruitLightBridge)}] {error}", this);
                return;
            }

            _username = Environment.GetEnvironmentVariable(UsernameEnvironmentVariable)?.Trim();
            _apiKey = Environment.GetEnvironmentVariable(KeyEnvironmentVariable);
            ResolveGameplaySaveBridge();
            SubscribeMissionProgress();
            BuildTopicLookup();
            if (string.IsNullOrWhiteSpace(_username) || string.IsNullOrWhiteSpace(_apiKey))
            {
                SetStatus("Missing environment credentials");
                Debug.LogWarning(
                    $"[{nameof(AdafruitLightBridge)}] Set {UsernameEnvironmentVariable} and {KeyEnvironmentVariable} before launching Unity or the player. Local switch controls remain available.",
                    this);
                return;
            }

            _workerShouldRun = true;
            StartWorkerIfNeeded();
        }

        private void Update()
        {
            DrainWorkerSignals();

            if (!_gameplaySessionActive && IsGameplaySessionAvailable())
            {
                BeginGameplaySession();
            }
            else if (_gameplaySessionActive && IsGameplaySessionUnavailable())
            {
                // Let the last OFF reach the dashboard before invalidating this session's queue.
                QueueAngelStateIfChanged();
                if (_angelStateQueued && _networkConnected)
                {
                    if (_angelEndGraceUntil <= 0d) _angelEndGraceUntil = Time.realtimeSinceStartupAsDouble + 5d;
                    if (Time.realtimeSinceStartupAsDouble < _angelEndGraceUntil) return;
                }
                _angelEndGraceUntil = 0d;
                EndGameplaySession("Gameplay session ended");
            }

            DrainInboundMessages();
            ApplyPendingRemoteCommands();
            ApplyPendingTriggerCommands();
            QueueLocalPublications();
            QueueSmillyStateIfChanged();
            QueueMarceStateIfChanged();
            QueueAngelStateIfChanged();
            QueueBlinkMetricsIfDue();

            if (_workerShouldRun && cloudEnabled && (_worker == null || !_worker.IsAlive))
            {
                StartWorkerIfNeeded();
            }
        }

        private void OnDisable()
        {
            _lifecycleActive = false;
            UnsubscribeGameplayEvents();
            UnsubscribeSwitchEvents();
            UnsubscribeMissionProgress();
            _hasPendingSmillyState = false;
            _hasObservedSmillyState = false;
            _hasPendingMarceState = false;
            _hasObservedMarceState = false;
            _hasPendingAngelState = false;
            _hasObservedAngelState = false;
            EndGameplaySession("Bridge disabled");

            _workerShouldRun = false;
            Interlocked.Increment(ref _workerGeneration);
            _stopRequested = true;
            _workerWake.Set();
            if (_worker != null && _worker.IsAlive && Thread.CurrentThread != _worker)
            {
                _worker.Join(1000);
            }

            _networkConnected = false;
            _sessionReady = false;
            _incomingMessages.Clear();
            _signals.Clear();
            _networkCommands.Clear();
            _latestLocalStates.Clear();
            SetStatus("Stopped");
        }

        private void OnDestroy()
        {
            if (_worker == null || !_worker.IsAlive) DisposeWorkerSignals();
        }

        private void OnApplicationQuit()
        {
            _stopRequested = true;
            _workerWake.Set();
        }

        private void SubscribeGameplayEvents()
        {
            if (bootstrapper != null)
            {
                bootstrapper.GameplaySessionStarted += OnGameplaySessionStarted;
            }
        }

        private void UnsubscribeGameplayEvents()
        {
            if (bootstrapper != null)
            {
                bootstrapper.GameplaySessionStarted -= OnGameplaySessionStarted;
            }
        }

        private void ResolveGameplaySaveBridge()
        {
            if (_saveBridge == null && bootstrapper != null) _saveBridge = bootstrapper.SaveBridge;
            if (missionSystem == null) missionSystem = FindAnyObjectByType<MissionSystem>();
        }

        private void SubscribeMissionProgress()
        {
            if (missionSystem == null) return;
            missionSystem.MissionAccepted -= OnMissionProgressChanged;
            missionSystem.OnObjectiveUpdated -= OnMissionObjectiveUpdated;
            missionSystem.StateRestored -= OnMissionProgressChanged;
            missionSystem.MissionAccepted += OnMissionProgressChanged;
            missionSystem.OnObjectiveUpdated += OnMissionObjectiveUpdated;
            missionSystem.StateRestored += OnMissionProgressChanged;
        }

        private void UnsubscribeMissionProgress()
        {
            if (missionSystem == null) return;
            missionSystem.MissionAccepted -= OnMissionProgressChanged;
            missionSystem.OnObjectiveUpdated -= OnMissionObjectiveUpdated;
            missionSystem.StateRestored -= OnMissionProgressChanged;
        }

        private void OnMissionProgressChanged() => MarkProgressDirty();
        private void OnMissionObjectiveUpdated(MissionObjectiveState _) => MarkProgressDirty();

        private void MarkProgressDirty()
        {
            _dayProgressDirty = true;
            _campaignProgressDirty = true;
            _dayProgressVersion++;
            _campaignProgressVersion++;
        }

        private void SubscribeSwitchEvents()
        {
            if (bindings == null) return;
            _switchHandlers = new Action<bool>[bindings.Count];
            for (int i = 0; i < bindings.Count; i++)
            {
                LightSwitchInteract target = bindings[i]?.Switch;
                if (target == null) continue;
                int bindingIndex = i;
                Action<bool> handler = state => OnSwitchLightsChanged(bindingIndex, state);
                _switchHandlers[i] = handler;
                target.LightsChanged += handler;
            }
        }

        private void UnsubscribeSwitchEvents()
        {
            if (bindings == null || _switchHandlers == null) return;
            for (int i = 0; i < Mathf.Min(bindings.Count, _switchHandlers.Length); i++)
            {
                LightSwitchInteract target = bindings[i]?.Switch;
                if (target != null && _switchHandlers[i] != null)
                {
                    target.LightsChanged -= _switchHandlers[i];
                    _switchHandlers[i] = null;
                }
            }
        }

        private void OnGameplaySessionStarted()
        {
            BeginGameplaySession();
        }

        private void BeginGameplaySession()
        {
            _angelStateQueued = false;
            _angelEndGraceUntil = 0d;
            _gameplaySessionActive = true;
            _sessionReady = false;
            _nextLocalPublishTime = 0d;
            ClearPendingCommands();
            _hasPendingSmillyState = false;
            _hasObservedSmillyState = false;
            _hasPendingMarceState = false;
            _hasObservedMarceState = false;
            _hasPendingAngelState = false;
            _hasObservedAngelState = false;
            _dayProgressDirty = true;
            _campaignProgressDirty = true;
            _dayProgressVersion++;
            _campaignProgressVersion++;
            Interlocked.Increment(ref _sessionGeneration);
            // Blink statistics are per shift; republish the camera status and the eye state for the new session.
            PlayerBlinkInput.ResetSessionStatistics();
            ResetBlinkPublishing();

            if (_networkConnected)
            {
                QueueSessionSnapshot();
            }
            else
            {
                SetStatus("Gameplay active; waiting for Adafruit IO");
            }
        }

        private void EndGameplaySession(string reason)
        {
            if (!_gameplaySessionActive && !_sessionReady) return;
            _gameplaySessionActive = false;
            _sessionReady = false;
            Interlocked.Increment(ref _sessionGeneration);
            ClearPendingCommands();
            _networkCommands.Clear();
            _latestLocalStates.Clear();
            _hasPendingSmillyState = false;
            _hasObservedSmillyState = false;
            _hasPendingMarceState = false;
            _hasObservedMarceState = false;
            _hasPendingAngelState = false;
            _hasObservedAngelState = false;
            _angelStateQueued = false;
            _angelEndGraceUntil = 0d;
            SetStatus(reason);
        }

        private bool IsGameplaySessionAvailable()
        {
            return bootstrapper != null && bootstrapper.IsGameplayActive &&
                   (stressEffects == null || (!stressEffects.IsFaintSequenceStarted && !stressEffects.IsGameOverVisible)) &&
                   (dayTransition == null || !dayTransition.IsTransitioning);
        }

        private bool IsGameplaySessionUnavailable()
        {
            return bootstrapper == null || !bootstrapper.IsGameplayActive ||
                   (stressEffects != null && (stressEffects.IsFaintSequenceStarted || stressEffects.IsGameOverVisible)) ||
                   (dayTransition != null && dayTransition.IsTransitioning);
        }

        private void QueueSessionSnapshot()
        {
            if (!_gameplaySessionActive || !_networkConnected)
                return;
            if (!ValidateConfiguration(out string error))
            {
                if (!string.IsNullOrEmpty(error)) SetStatus("Configuration invalid");
                return;
            }

            bool[] snapshot = new bool[bindings.Count];
            for (int i = 0; i < bindings.Count; i++)
            {
                snapshot[i] = bindings[i].Switch.LightsOn;
                _dirtyLocalStates[i] = false;
                _localPublishQueued[i] = false;
            }

            ClearPendingRemoteCommands();
            _latestLocalStates.Clear();
            int generation = _sessionGeneration;
            _networkCommands.Enqueue(new NetworkCommand
            {
                Kind = CommandKind.SynchronizeSession,
                SessionGeneration = generation,
                Snapshot = snapshot,
                SnapshotTopics = new[]
                {
                    BuildFeedTopic(_username, smillyTriggerFeedKey),
                    BuildFeedTopic(_username, marceTriggerFeedKey),
                    BuildFeedTopic(_username, dayProgressFeedKey),
                    BuildFeedTopic(_username, campaignProgressFeedKey),
                    BuildFeedTopic(_username, weepingAngelTriggerFeedKey)
                },
                SnapshotPayloads = new[]
                {
                    smillyChase != null && smillyChase.IsActive ? "1" : "0",
                    marceGame != null && marceGame.IsCloudAbnormalActive ? "1" : "0",
                    CurrentDayProgressPayload(),
                    CurrentCampaignProgressPayload(),
                    weepingAngel != null && weepingAngel.IsActive ? "1" : "0"
                }
            });
            _lastObservedSmillyState = smillyChase != null && smillyChase.IsActive;
            _hasObservedSmillyState = true;
            _lastObservedMarceState = marceGame != null && marceGame.IsCloudAbnormalActive;
            _hasObservedMarceState = true;
            _lastObservedAngelState = weepingAngel != null && weepingAngel.IsActive;
            _hasObservedAngelState = true;
            _dayProgressDirty = false;
            _campaignProgressDirty = false;
            _workerWake.Set();
            SetStatus("Synchronizing Unity state to Adafruit IO");
            Trace("Queued Unity-authoritative switch snapshot.");
        }

        private void OnSwitchLightsChanged(int bindingIndex, bool lightsOn)
        {
            if (_applyingRemoteCommand || bindingIndex < 0 || bindingIndex >= _dirtyLocalStates.Length) return;

            _pendingRemoteCommands[bindingIndex] = false;
            _dirtyLocalStates[bindingIndex] = true;
            int version = ++_localStateVersions[bindingIndex];
            _latestLocalStates[bindingIndex] = new LocalState
            {
                SessionGeneration = _sessionGeneration,
                Version = version,
                IsOn = lightsOn
            };
        }

        private void ApplyPendingRemoteCommands()
        {
            if (!_gameplaySessionActive || !_sessionReady || bootstrapper == null || bootstrapper.IsGameplayPaused)
                return;
            if (stressEffects != null && (stressEffects.IsFaintSequenceStarted || stressEffects.IsGameOverVisible))
                return;
            if (dayTransition != null && dayTransition.IsTransitioning)
                return;
            if (HasUnresetLightEffect()) return;

            for (int i = 0; i < _pendingRemoteCommands.Length; i++)
            {
                if (!_pendingRemoteCommands[i]) continue;
                LightSwitchInteract target = bindings[i].Switch;
                bool desiredState = _pendingRemoteStates[i];
                _pendingRemoteCommands[i] = false;
                if (target == null) continue;

                _applyingRemoteCommand = true;
                try
                {
                    // SetLights updates only the switch's owned lights and prompt state.
                    // It deliberately bypasses Interact(), its sound, and mission progress.
                    ApplyCloudState(target, desiredState);
                }
                finally
                {
                    _applyingRemoteCommand = false;
                }

                Trace($"Applied cloud state for '{bindings[i].Label}': {(desiredState ? "ON" : "OFF")}.");
            }
        }

        private bool HasUnresetLightEffect()
        {
            if (lightEffectEvents == null) return false;
            for (int i = 0; i < lightEffectEvents.Length; i++)
            {
                AbnormalEvent lightEffect = lightEffectEvents[i];
                if (lightEffect != null && (lightEffect.IsActive || !lightEffect.IsResetComplete)) return true;
            }
            return false;
        }

        private void QueueLocalPublications()
        {
            if (!_gameplaySessionActive || !_sessionReady || !_networkConnected || bindings == null)
                return;

            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _nextLocalPublishTime || now < _serverThrottleUntil) return;

            while (_localPublishTimes.Count > 0 && now - _localPublishTimes.Peek() >= 60d)
                _localPublishTimes.Dequeue();

            if (_localPublishTimes.Count >= maxStatePublishesPerMinute)
            {
                _nextLocalPublishTime = _localPublishTimes.Peek() + 60d;
                return;
            }

            for (int i = 0; i < _dirtyLocalStates.Length; i++)
            {
                if (!_dirtyLocalStates[i] || _localPublishQueued[i]) continue;
                _localPublishQueued[i] = true;
                _dirtyLocalStates[i] = false;
                _localPublishTimes.Enqueue(now);
                _nextLocalPublishTime = now + Mathf.Max(0.1f, publishSpacingSeconds);
                _networkCommands.Enqueue(new NetworkCommand
                {
                    Kind = CommandKind.PublishLocalState,
                    SessionGeneration = _sessionGeneration,
                    BindingIndex = i
                });
                _workerWake.Set();
                return;
            }

            if (now < _nextProgressPublishTime) return;
            if (_dayProgressDirty && !_dayProgressQueued)
            {
                QueueProgressPublication(0, dayProgressFeedKey, CurrentDayProgressPayload(), _dayProgressVersion, now);
                return;
            }
            if (_campaignProgressDirty && !_campaignProgressQueued)
                QueueProgressPublication(1, campaignProgressFeedKey, CurrentCampaignProgressPayload(), _campaignProgressVersion, now);
        }

        private void QueueProgressPublication(int index, string feedKey, string payload, int version, double now)
        {
            _localPublishTimes.Enqueue(now);
            _nextLocalPublishTime = now + Mathf.Max(0.1f, publishSpacingSeconds);
            _nextProgressPublishTime = now + Mathf.Max(1f, progressPublishIntervalSeconds);
            if (index == 0) _dayProgressQueued = true; else _campaignProgressQueued = true;
            _networkCommands.Enqueue(new NetworkCommand
            {
                Kind = CommandKind.PublishMessage,
                SessionGeneration = _sessionGeneration,
                BindingIndex = index,
                PublishedVersion = version,
                Topic = BuildFeedTopic(_username, feedKey),
                Payload = payload
            });
            _workerWake.Set();
        }

        private string CurrentDayProgressPayload()
        {
            float percent = missionSystem != null ? missionSystem.NormalizedProgress * 100f : 0f;
            return Mathf.Clamp(percent, 0f, 100f).ToString("0.##", CultureInfo.InvariantCulture);
        }

        private string CurrentCampaignProgressPayload()
        {
            ResolveGameplaySaveBridge();
            float percent = _saveBridge != null ? _saveBridge.CampaignProgressPercent : 0f;
            return Mathf.Clamp(percent, 0f, 100f).ToString("0.##", CultureInfo.InvariantCulture);
        }

        private void ApplyPendingTriggerCommands()
        {
            if (!_gameplaySessionActive || !_sessionReady || bootstrapper == null || bootstrapper.IsGameplayPaused ||
                (stressEffects != null && (stressEffects.IsFaintSequenceStarted || stressEffects.IsGameOverVisible)) ||
                (dayTransition != null && dayTransition.IsTransitioning)) return;

            if (_hasPendingSmillyState)
            {
                bool desiredState = _pendingSmillyState;
                _hasPendingSmillyState = false;
                bool accepted = smillyChase != null && smillyChase.SetCloudChaseActive(desiredState);
                bool actualState = smillyChase != null && smillyChase.IsActive;
                _lastObservedSmillyState = actualState;
                _hasObservedSmillyState = true;
                if (!accepted)
                {
                    WarnRateLimited("smilly-state-rejected", "Smilly state request was rejected by gameplay state, navigation or encounter arbitration.");
                    QueueSmillyStatePublication(actualState);
                }
                else if (actualState != desiredState) QueueSmillyStatePublication(actualState);
            }
            if (_hasPendingMarceState)
            {
                bool desiredState = _pendingMarceState;
                _hasPendingMarceState = false;
                string reason = null;
                bool accepted = marceGame != null && marceGame.SetCloudAbnormalActive(desiredState, out reason);
                bool actualState = marceGame != null && marceGame.IsCloudAbnormalActive;
                _lastObservedMarceState = actualState;
                _hasObservedMarceState = true;
                if (!accepted)
                {
                    WarnRateLimited("marce-state-rejected", "Marce state request was rejected: " +
                        (string.IsNullOrEmpty(reason) ? "Marce encounter is unavailable." : reason));
                    QueueMarceStatePublication(actualState);
                }
                else if (actualState != desiredState)
                {
                    QueueMarceStatePublication(actualState);
                }
            }
            if (_hasPendingAngelState)
            {
                bool desiredState = _pendingAngelState;
                _hasPendingAngelState = false;
                string reason = null;
                bool accepted = weepingAngel != null && weepingAngel.SetCloudActive(desiredState, out reason);
                bool actualState = weepingAngel != null && weepingAngel.IsActive;
                _lastObservedAngelState = actualState;
                _hasObservedAngelState = true;
                if (!accepted)
                {
                    WarnRateLimited("angel-state-rejected", "Angel state request was rejected: " +
                        (string.IsNullOrEmpty(reason) ? "Angel encounter is unavailable." : reason));
                    QueueAngelStatePublication(actualState);
                }
                else if (actualState != desiredState)
                {
                    QueueAngelStatePublication(actualState);
                }
            }
        }

        private void QueueAngelStateIfChanged()
        {
            if (!_gameplaySessionActive || !_sessionReady || weepingAngel == null) return;
            bool active = weepingAngel.IsActive;
            if (_hasObservedAngelState && active == _lastObservedAngelState) return;
            QueueAngelStatePublication(active);
        }

        private void QueueAngelStatePublication(bool active)
        {
            _lastObservedAngelState = active;
            _hasObservedAngelState = true;
            _angelStateQueued = true;
            _networkCommands.Enqueue(new NetworkCommand
            {
                Kind = CommandKind.PublishMessage,
                SessionGeneration = _sessionGeneration,
                BindingIndex = 4,
                PublishedVersion = ++_angelStateVersion,
                Topic = BuildFeedTopic(_username, weepingAngelTriggerFeedKey),
                Payload = active ? "1" : "0"
            });
            _workerWake.Set();
        }

        private void QueueMarceStateIfChanged()
        {
            if (!_gameplaySessionActive || !_sessionReady || marceGame == null) return;
            bool active = marceGame.IsCloudAbnormalActive;
            if (_hasObservedMarceState && active == _lastObservedMarceState) return;
            _lastObservedMarceState = active;
            _hasObservedMarceState = true;
            QueueMarceStatePublication(active);
        }

        private void QueueMarceStatePublication(bool active)
        {
            _lastObservedMarceState = active;
            _hasObservedMarceState = true;
            _networkCommands.Enqueue(new NetworkCommand
            {
                Kind = CommandKind.PublishMessage,
                SessionGeneration = _sessionGeneration,
                BindingIndex = 3,
                PublishedVersion = ++_marceStateVersion,
                Topic = BuildFeedTopic(_username, marceTriggerFeedKey),
                Payload = active ? "1" : "0"
            });
            _workerWake.Set();
        }

        private void QueueSmillyStateIfChanged()
        {
            if (!_gameplaySessionActive || !_sessionReady || smillyChase == null) return;
            bool active = smillyChase.IsActive;
            if (_hasObservedSmillyState && active == _lastObservedSmillyState) return;
            _lastObservedSmillyState = active;
            _hasObservedSmillyState = true;
            QueueSmillyStatePublication(active);
        }

        private void QueueSmillyStatePublication(bool active)
        {
            _networkCommands.Enqueue(new NetworkCommand
            {
                Kind = CommandKind.PublishMessage,
                SessionGeneration = _sessionGeneration,
                BindingIndex = 2,
                PublishedVersion = ++_smillyStateVersion,
                Topic = BuildFeedTopic(_username, smillyTriggerFeedKey),
                Payload = active ? "1" : "0"
            });
            _workerWake.Set();
        }

        private void DrainWorkerSignals()
        {
            while (_signals.TryDequeue(out BridgeSignal signal))
            {
                switch (signal.Kind)
                {
                    case SignalKind.Connected:
                        _networkConnected = true;
                        SetStatus("Connected; synchronizing gameplay state");
                        if (_gameplaySessionActive) QueueSessionSnapshot();
                        break;

                    case SignalKind.Disconnected:
                        if (_networkConnected)
                            Interlocked.Increment(ref _sessionGeneration);
                        _networkConnected = false;
                        _sessionReady = false;
                        _networkCommands.Clear();
                        _latestLocalStates.Clear();
                        for (int i = 0; i < _localPublishQueued.Length; i++)
                        {
                            _localPublishQueued[i] = false;
                            _dirtyLocalStates[i] = false;
                        }
                        _dayProgressQueued = false;
                        _campaignProgressQueued = false;
                        _hasPendingSmillyState = false;
                        _hasObservedSmillyState = false;
                        _hasPendingMarceState = false;
                        _hasObservedMarceState = false;
            _hasPendingAngelState = false;
            _hasObservedAngelState = false;
                        ClearPendingRemoteCommands();
                        SetStatus(string.IsNullOrEmpty(signal.Detail) ? "Disconnected; reconnecting" : signal.Detail);
                        break;

                    case SignalKind.SessionReady:
                        if (signal.SessionGeneration == _sessionGeneration && _gameplaySessionActive)
                        {
                            _sessionReady = true;
                            SetStatus("Ready");
                            Trace("Unity snapshot acknowledged and feed subscriptions are active.");
                        }
                        break;

                    case SignalKind.IncomingMessage:
                        if (signal.Topic != null &&
                            (signal.Topic.EndsWith("/errors", StringComparison.Ordinal) ||
                             signal.Topic.EndsWith("/throttle", StringComparison.Ordinal)))
                        {
                            HandleServiceMessage(signal.Topic, signal.Payload);
                        }
                        else
                        {
                            _incomingMessages.Enqueue(signal);
                            TrimInboundQueue();
                        }
                        break;

                    case SignalKind.LocalPublishCompleted:
                        if (signal.SessionGeneration == _sessionGeneration &&
                            signal.BindingIndex >= 0 && signal.BindingIndex < _localPublishQueued.Length)
                        {
                            int index = signal.BindingIndex;
                            _localPublishQueued[index] = false;
                            if (signal.Success && _localStateVersions[index] == signal.PublishedVersion)
                                _dirtyLocalStates[index] = false;
                        }
                        break;

                    case SignalKind.MessagePublishCompleted:
                        if (signal.SessionGeneration == _sessionGeneration)
                        {
                            if (signal.BindingIndex == 4 && signal.PublishedVersion == _angelStateVersion)
                            {
                                _angelStateQueued = false;
                                if (!signal.Success) _hasObservedAngelState = false;
                            }
                            if (signal.BindingIndex == 0)
                            {
                                _dayProgressQueued = false;
                                if (signal.Success && signal.PublishedVersion == _dayProgressVersion) _dayProgressDirty = false;
                            }
                            else if (signal.BindingIndex == 1)
                            {
                                _campaignProgressQueued = false;
                                if (signal.Success && signal.PublishedVersion == _campaignProgressVersion) _campaignProgressDirty = false;
                            }
                        }
                        break;

                    case SignalKind.WorkerStopped:
                        if (_lifecycleActive) SetStatus("Worker stopped");
                        break;
                }
            }
        }

        private void DrainInboundMessages()
        {
            while (_incomingMessages.TryDequeue(out BridgeSignal message))
            {
                if (message.SessionGeneration != _sessionGeneration) continue;
                if (_triggerIndexByTopic.TryGetValue(message.Topic, out int triggerIndex))
                {
                    if (!_gameplaySessionActive || !_sessionReady) continue;
                    if (!TryParseStatePayload(message.Payload, out bool desiredState))
                    {
                        WarnRateLimited("invalid-abnormal-state-" + triggerIndex,
                            "Ignoring invalid abnormal toggle value. Expected 0 or 1.");
                    }
                    else if (triggerIndex == 0)
                    {
                        _pendingSmillyState = desiredState;
                        _hasPendingSmillyState = true;
                    }
                    else if (triggerIndex == 1)
                    {
                        _pendingMarceState = desiredState;
                        _hasPendingMarceState = true;
                    }
                    else if (triggerIndex == 2)
                    {
                        _pendingAngelState = desiredState;
                        _hasPendingAngelState = true;
                    }
                    continue;
                }
                if (!_bindingIndexByTopic.TryGetValue(message.Topic, out int bindingIndex))
                {
                    WarnRateLimited("unknown-topic", $"Ignoring unbound Adafruit topic '{message.Topic}'.");
                    continue;
                }

                if (!_gameplaySessionActive || !_sessionReady) continue;
                ProcessFeedPayload(bindingIndex, message.Payload);
            }
        }

        private void ProcessFeedPayload(int bindingIndex, string payload)
        {
            if (bindingIndex < 0 || bindingIndex >= bindings.Count) return;
            if (!TryParseStatePayload(payload, out bool desiredState))
            {
                WarnRateLimited("invalid-payload-" + bindingIndex,
                    $"Ignoring invalid state for '{bindings[bindingIndex].Label}'. Expected payload 0 or 1.");
                return;
            }

            _pendingRemoteCommands[bindingIndex] = true;
            _pendingRemoteStates[bindingIndex] = desiredState;
            _dirtyLocalStates[bindingIndex] = false;
            _localPublishQueued[bindingIndex] = false;
            _latestLocalStates.TryRemove(bindingIndex, out _);
            Trace($"Received cloud state for '{bindings[bindingIndex].Label}': {(desiredState ? "ON" : "OFF")}.");
            ApplyPendingRemoteCommands();
        }

        private void HandleServiceMessage(string topic, string payload)
        {
            if (topic.EndsWith("/throttle", StringComparison.Ordinal))
            {
                int seconds = TryParseThrottleDelaySeconds(payload, out int suggested) ? suggested : 60;
                // The account allows less than configured (e.g. a free account set to 60): halve the budget for this run.
                int lowered = Math.Max(10, PublishBudgetPerMinute() / 2);
                Interlocked.Exchange(ref _publishCapOverride, lowered);
                Debug.LogWarning($"[{nameof(AdafruitLightBridge)}] Throttled by Adafruit IO: publishing at most {lowered} data points per minute "
                                 + $"for the rest of this run. Set Account Data Points Per Minute to the plan's limit (IO+ 60, free 30).", this);
                _serverThrottleUntil = Math.Max(_serverThrottleUntil, Time.realtimeSinceStartupAsDouble + seconds);
                Interlocked.Exchange(ref _serverThrottleUntilUtcTicks, DateTime.UtcNow.AddSeconds(seconds).Ticks);
                WarnRateLimited("server-throttle", $"Adafruit IO requested a {seconds}s publish pause. Check the Adafruit IO Monitor if it repeats.");
                _workerWake.Set();
                return;
            }

            WarnRateLimited("server-error", "Adafruit IO reported an MQTT error. Check the Adafruit IO Monitor for its message.");
            if (debugTrace && !string.IsNullOrWhiteSpace(payload))
                Debug.Log($"[{nameof(AdafruitLightBridge)}] Adafruit IO error: {Sanitize(payload)}", this);
        }

        private long _serverThrottleUntilUtcTicks;

        private const int BlinkMetricBindingIndex = -1;   // publish-only feeds: no echo tracking, no completion bookkeeping
        private const float PublishBudgetShare = 0.9f;     // part of the account rate the bridge allows itself
        private const double CameraStatusMinIntervalSeconds = 5d;
        private const double StatisticCheckIntervalSeconds = 0.25d;
        // Priority when the budget runs low: held closures (the Snatcher moves) may use the last 4 points, an ordinary
        // blink must leave those 4 free (two held closures), statistics must leave 6 free (one more blink).
        private const int HeldClosureReserve = 4;
        private const int EyeStateHeadroom = 6;
        internal const int NoEyeStateChange = -2;

        private int _publishCapOverride;                   // > 0 after a throttle notice: lowered budget for this run
        private int _publishedEyeState = -1;               // what the eyes-closed feed shows: -1 unknown, 0 open, 1 closed
        private double _eyesClosedSince = -1d;             // when the webcam model last saw the eyes close (-1 = open)
        private readonly Queue<double> _eyeClosurePublishTimes = new Queue<double>();
        private readonly Queue<double> _blinkPublishTimes = new Queue<double>();   // every blink-data publish queued in the last 60 s
        private readonly Dictionary<string, string> _lastStatisticPayload = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _lastStatisticTime = new Dictionary<string, double>(StringComparer.Ordinal);
        private double _nextStatisticCheckTime;
        private readonly ConcurrentDictionary<ushort, byte> _fireAndForgetIds = new ConcurrentDictionary<ushort, byte>();
        private volatile float _workerBlinkSpacingSeconds = 0.25f;

        private void ResetBlinkPublishing()
        {
            _publishedEyeState = -1;
            _eyesClosedSince = -1d;
            _eyeClosurePublishTimes.Clear();
            _blinkPublishTimes.Clear();
            _lastStatisticPayload.Clear();
            _lastStatisticTime.Clear();
            _nextStatisticCheckTime = 0d;
        }

        /// <summary>Data points per minute the whole bridge allows itself (worker limiter and blink budget).</summary>
        private int PublishBudgetPerMinute()
        {
            int budget = Mathf.Max(1, Mathf.FloorToInt(accountDataPointsPerMinute * PublishBudgetShare));
            int lowered = Volatile.Read(ref _publishCapOverride);
            return lowered > 0 ? Mathf.Min(budget, lowered) : budget;
        }

        private static int PublishesInLastMinute()
        {
            lock (PublishLimiterLock)
            {
                long now = Stopwatch.GetTimestamp();
                long minuteTicks = 60L * Stopwatch.Frequency;
                while (PublishTicks.Count > 0 && now - PublishTicks.Peek() >= minuteTicks)
                    PublishTicks.Dequeue();
                return PublishTicks.Count;
            }
        }

        /// <summary>
        /// Data points blink data may still use this minute. The game's own feeds (switches, progress, encounters) always
        /// keep reservedForGame; they only take blink room when they use more than that.
        /// </summary>
        /// <param name="allLastMinute">All publishes sent or queued in the last 60 s.</param>
        /// <param name="blinkLastMinute">The blink-data publishes among them.</param>
        internal static int BlinkPublishAllowance(int budgetPerMinute, int reservedForGame, int allLastMinute, int blinkLastMinute)
        {
            int game = Math.Max(0, allLastMinute - blinkLastMinute);
            return budgetPerMinute - Math.Max(reservedForGame, game) - blinkLastMinute;
        }

        /// <summary>
        /// Value to send to the eyes-closed feed now (0 or 1), or NoEyeStateChange.
        /// A closure costs two data points (closed, then open again), so it is only started when both fit; reopening
        /// after a sent closure is always sent, so the dashboard never stays on "closed". An ordinary blink that starts
        /// and ends while there is no room is skipped (it still counts in blink-count); a held closure ignores the
        /// blinks-per-minute limit, may use the last points an ordinary blink must leave free, and is sent as soon as
        /// the rate budget has room.
        /// </summary>
        internal static int NextEyeState(int published, bool webcamConnected, bool eyesClosed, int allowance,
            int closuresSentLastMinute, int maxClosuresPerMinute, bool heldClosure)
        {
            if (!webcamConnected) return published == 1 ? 0 : NoEyeStateChange;   // no webcam: only clear a shown closure
            int desired = eyesClosed ? 1 : 0;
            if (desired == published) return NoEyeStateChange;
            if (desired == 1)
            {
                if (heldClosure) return allowance >= 2 ? 1 : NoEyeStateChange;
                return allowance >= 2 + HeldClosureReserve && closuresSentLastMinute < maxClosuresPerMinute ? 1 : NoEyeStateChange;
            }
            if (published == -1 && allowance < 1) return NoEyeStateChange;          // first value of the session can wait
            return 0;
        }

        private void QueueBlinkMetricsIfDue()
        {
            if (!publishBlinkMetrics || !_gameplaySessionActive || !_sessionReady || !_networkConnected) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _serverThrottleUntil) return;
            while (_blinkPublishTimes.Count > 0 && now - _blinkPublishTimes.Peek() >= 60d) _blinkPublishTimes.Dequeue();
            int allowance = BlinkPublishAllowance(PublishBudgetPerMinute(), reservedGamePublishesPerMinute,
                PublishesInLastMinute() + _networkCommands.Count, _blinkPublishTimes.Count);

            // 1. Live eye state first: it is the value people watch and it changes in a fraction of a second.
            bool webcamClosed = PlayerBlinkInput.WebcamConnected && PlayerBlinkInput.WebcamEyesClosed;
            if (!webcamClosed) _eyesClosedSince = -1d;
            else if (_eyesClosedSince < 0d) _eyesClosedSince = now;
            if (IsValidFeedKey(eyesClosedFeedKey))
            {
                while (_eyeClosurePublishTimes.Count > 0 && now - _eyeClosurePublishTimes.Peek() >= 60d)
                    _eyeClosurePublishTimes.Dequeue();
                bool held = webcamClosed && now - _eyesClosedSince >= heldClosureSeconds;
                int next = NextEyeState(_publishedEyeState, PlayerBlinkInput.WebcamConnected, webcamClosed,
                    allowance, _eyeClosurePublishTimes.Count, eyeClosuresPerMinute, held);
                if (next != NoEyeStateChange)
                {
                    if (next == 1 && !held) _eyeClosurePublishTimes.Enqueue(now);   // held closures are not limited per minute
                    _publishedEyeState = next;
                    QueueBlinkMetric(eyesClosedFeedKey, next == 1 ? "1" : "0");
                    return;
                }
            }

            // 2. Statistics, one at a time and only when nothing is waiting, so an eye-state change is never queued
            //    behind them, and never into the last few points kept for the eye state. The one that changed and has
            //    waited longest goes first.
            if (_networkCommands.Count > 0 || allowance <= EyeStateHeadroom || now < _nextStatisticCheckTime) return;
            _nextStatisticCheckTime = now + StatisticCheckIntervalSeconds;
            string key = null, payload = null;
            double oldest = double.MaxValue;
            ConsiderStatistic(blinkCameraStatusFeedKey, PlayerBlinkInput.CameraStatus, CameraStatusMinIntervalSeconds, now,
                ref key, ref payload, ref oldest, priority: true);
            if (key == null && PlayerBlinkInput.WebcamConnected)   // no webcam data: do not publish misleading zeros
            {
                CultureInfo invariant = CultureInfo.InvariantCulture;
                double interval = Math.Max(1d, blinkStatisticMinIntervalSeconds);
                ConsiderStatistic(blinkCountFeedKey, PlayerBlinkInput.SessionBlinkCount.ToString(invariant), interval, now,
                    ref key, ref payload, ref oldest, false);
                ConsiderStatistic(longClosuresFeedKey, PlayerBlinkInput.SessionLongClosures.ToString(invariant), interval, now,
                    ref key, ref payload, ref oldest, false);
                ConsiderStatistic(blinkRateFeedKey, PlayerBlinkInput.BlinkRatePerMinute.ToString("0.#", invariant), interval, now,
                    ref key, ref payload, ref oldest, false);
                ConsiderStatistic(perclosFeedKey, PlayerBlinkInput.PerclosPercent.ToString("0.#", invariant), interval, now,
                    ref key, ref payload, ref oldest, false);
            }
            if (key == null) return;
            _lastStatisticPayload[key] = payload;
            _lastStatisticTime[key] = now;
            QueueBlinkMetric(key, payload);
        }

        private void ConsiderStatistic(string feedKey, string value, double minInterval, double now,
            ref string bestKey, ref string bestPayload, ref double bestTime, bool priority)
        {
            if (!IsValidFeedKey(feedKey) || string.IsNullOrEmpty(value)) return;
            if (_lastStatisticPayload.TryGetValue(feedKey, out string last) && last == value) return;
            double sent = _lastStatisticTime.TryGetValue(feedKey, out double t) ? t : double.MinValue;
            if (now - sent < minInterval) return;
            if (!priority && sent >= bestTime) return;
            bestKey = feedKey;
            bestPayload = value;
            bestTime = priority ? double.MinValue : sent;
        }

        private void QueueBlinkMetric(string feedKey, string payload)
        {
            if (!IsValidFeedKey(feedKey) || string.IsNullOrEmpty(payload)) return;
            _blinkPublishTimes.Enqueue(Time.realtimeSinceStartupAsDouble);
            _networkCommands.Enqueue(new NetworkCommand
            {
                Kind = CommandKind.PublishMessage,
                SessionGeneration = _sessionGeneration,
                BindingIndex = BlinkMetricBindingIndex,
                Topic = BuildFeedTopic(_username, feedKey),
                Payload = payload
            });
            _workerWake.Set();
        }

        private void QueueLocalPublicationsForVersion(NetworkCommand command, MqttClient client, int workerToken,
            int connectionToken, int connectTimeout, float spacingSeconds, int maxPerMinute,
            string username, string[] feedKeys)
        {
            if (command.BindingIndex < 0 || command.BindingIndex >= feedKeys.Length ||
                !_latestLocalStates.TryGetValue(command.BindingIndex, out LocalState state))
            {
                QueueLocalCompletion(command, false, -1);
                return;
            }

            if (state.SessionGeneration != command.SessionGeneration || !WaitForPublishSlot(
                    command.SessionGeneration, workerToken, spacingSeconds, maxPerMinute))
            {
                QueueLocalCompletion(command, false, state.Version);
                return;
            }

            if (!_latestLocalStates.TryGetValue(command.BindingIndex, out state) ||
                state.SessionGeneration != command.SessionGeneration || !IsWorkerCurrent(workerToken) ||
                connectionToken != Volatile.Read(ref _activeConnectionGeneration))
            {
                QueueLocalCompletion(command, false, state?.Version ?? -1);
                return;
            }

            string topic = BuildFeedTopic(username, feedKeys[command.BindingIndex]);
            string payload = state.IsOn ? "1" : "0";
            RegisterExpectedEcho(topic, state.IsOn);
            bool success = PublishWithAcknowledgement(client, topic, payload, connectTimeout, workerToken);
            QueueLocalCompletion(command, success, state.Version);
        }

        private void QueueLocalCompletion(NetworkCommand command, bool success, int version)
        {
            EnqueueSignal(new BridgeSignal
            {
                Kind = SignalKind.LocalPublishCompleted,
                SessionGeneration = command.SessionGeneration,
                BindingIndex = command.BindingIndex,
                PublishedVersion = version,
                Success = success
            });
        }

        private void PublishMessageOnWorker(NetworkCommand command, MqttClient client, int workerToken,
            int connectionToken, int timeoutMilliseconds, float spacingSeconds, int maxPerMinute)
        {
            bool success = false;
            try
            {
                bool blinkData = command.BindingIndex == BlinkMetricBindingIndex;
                if (command.SessionGeneration == Volatile.Read(ref _sessionGeneration) &&
                    connectionToken == Volatile.Read(ref _activeConnectionGeneration) &&
                    WaitForPublishSlot(command.SessionGeneration, workerToken,
                        blinkData ? Math.Min(spacingSeconds, _workerBlinkSpacingSeconds) : spacingSeconds, maxPerMinute))
                {
                    if (command.BindingIndex == BlinkMetricBindingIndex)
                        success = PublishWithoutAcknowledgement(client, command.Topic, command.Payload);
                    else
                    {
                        if (command.BindingIndex >= 2 && TryParseStatePayload(command.Payload, out bool state))
                            RegisterExpectedEcho(command.Topic, state);
                        success = PublishWithAcknowledgement(client, command.Topic, command.Payload, timeoutMilliseconds, workerToken);
                    }
                }
            }
            finally
            {
                EnqueueSignal(new BridgeSignal
                {
                    Kind = SignalKind.MessagePublishCompleted,
                    SessionGeneration = command.SessionGeneration,
                    BindingIndex = command.BindingIndex,
                    PublishedVersion = command.PublishedVersion,
                    Success = success
                });
            }
        }

        private void QueueSessionSnapshotOnWorker(NetworkCommand command, MqttClient client, ref bool subscribedThisConnection,
            int workerToken, int connectionToken, int connectTimeout, float spacingSeconds, int maxPerMinute,
            string username, string[] feedKeys, string[] triggerFeedKeys)
        {
            if (command.Snapshot == null || command.Snapshot.Length != feedKeys.Length) return;

            for (int i = 0; i < command.Snapshot.Length; i++)
            {
                if (!IsCurrentSession(command.SessionGeneration) || !IsWorkerCurrent(workerToken)) return;
                if (!WaitForPublishSlot(command.SessionGeneration, workerToken, spacingSeconds, maxPerMinute)) return;

                string topic = BuildFeedTopic(username, feedKeys[i]);
                bool state = command.Snapshot[i];
                if (subscribedThisConnection) RegisterExpectedEcho(topic, state);
                if (!PublishWithAcknowledgement(client, topic, state ? "1" : "0", connectTimeout, workerToken))
                    throw new InvalidOperationException("Adafruit IO did not acknowledge a state publish.");
            }

            if (command.SnapshotTopics != null && command.SnapshotPayloads != null &&
                command.SnapshotTopics.Length == command.SnapshotPayloads.Length)
            {
                for (int i = 0; i < command.SnapshotTopics.Length; i++)
                {
                    if (!IsCurrentSession(command.SessionGeneration) || !IsWorkerCurrent(workerToken)) return;
                    if (!WaitForPublishSlot(command.SessionGeneration, workerToken, spacingSeconds, maxPerMinute)) return;
                    if (subscribedThisConnection && TryParseStatePayload(command.SnapshotPayloads[i], out bool state))
                        RegisterExpectedEcho(command.SnapshotTopics[i], state);
                    if (!PublishWithAcknowledgement(client, command.SnapshotTopics[i], command.SnapshotPayloads[i], connectTimeout, workerToken))
                        throw new InvalidOperationException("Adafruit IO did not acknowledge a progress snapshot.");
                }
            }

            if (!IsCurrentSession(command.SessionGeneration) || !IsWorkerCurrent(workerToken) ||
                connectionToken != Volatile.Read(ref _activeConnectionGeneration)) return;

            if (!subscribedThisConnection)
            {
                SubscribeForSession(client, connectTimeout, workerToken, username, feedKeys,
                    triggerFeedKeys);
                subscribedThisConnection = true;
            }

            EnqueueSignal(new BridgeSignal
            {
                Kind = SignalKind.SessionReady,
                SessionGeneration = command.SessionGeneration
            });
        }

        private void SubscribeForSession(MqttClient client, int timeoutMilliseconds, int workerToken,
            string username, string[] feedKeys, string[] triggerFeedKeys)
        {
            string[] topics = new string[feedKeys.Length + triggerFeedKeys.Length + 2];
            byte[] qosLevels = new byte[topics.Length];
            for (int i = 0; i < feedKeys.Length; i++)
            {
                topics[i] = BuildFeedTopic(username, feedKeys[i]);
                qosLevels[i] = MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE;
            }
            for (int i = 0; i < triggerFeedKeys.Length; i++)
            {
                topics[feedKeys.Length + i] = BuildFeedTopic(username, triggerFeedKeys[i]);
                qosLevels[feedKeys.Length + i] = MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE;
            }
            topics[topics.Length - 2] = username + "/errors";
            topics[topics.Length - 1] = username + "/throttle";
            qosLevels[topics.Length - 2] = MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE;
            qosLevels[topics.Length - 1] = MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE;

            Interlocked.Exchange(ref _subscribeAckId, -1);
            _grantedQosLevels = null;
            ushort messageId = client.Subscribe(topics, qosLevels);
            if (!WaitForSubscriptionAcknowledgement(messageId, timeoutMilliseconds, workerToken))
                throw new TimeoutException("Adafruit IO did not acknowledge the feed subscriptions.");

            byte[] granted = _grantedQosLevels;
            if (granted == null || granted.Length != topics.Length)
                throw new InvalidOperationException("Adafruit IO returned an incomplete subscription acknowledgement.");
            for (int i = 0; i < granted.Length; i++)
            {
                if (granted[i] == 0x80)
                    throw new InvalidOperationException("Adafruit IO rejected one or more feed subscriptions.");
            }
        }

        private void StartWorkerIfNeeded()
        {
            if (!_lifecycleActive || !_workerShouldRun || string.IsNullOrWhiteSpace(_username) || string.IsNullOrWhiteSpace(_apiKey))
                return;
            if (_worker != null && _worker.IsAlive) return;

            _stopRequested = false;
            int workerToken = Interlocked.Increment(ref _workerGeneration);
            string username = _username;
            string apiKey = _apiKey;
            int timeout = Mathf.Max(1000, connectTimeoutMilliseconds);
            float initialBackoff = Mathf.Max(1f, reconnectInitialSeconds);
            float maximumBackoff = Mathf.Max(initialBackoff, reconnectMaxSeconds);
            float spacing = Mathf.Max(0.1f, publishSpacingSeconds);
            _workerBlinkSpacingSeconds = Mathf.Max(0.1f, Mathf.Min(spacing, blinkPublishSpacingSeconds));
            int maxPerMinute = PublishBudgetPerMinute();   // all publishes; switches keep their own maxStatePublishesPerMinute
            string[] feedKeys = new string[bindings.Count];
            for (int i = 0; i < bindings.Count; i++) feedKeys[i] = bindings[i].FeedKey;
            string[] triggerFeedKeys = { smillyTriggerFeedKey, marceTriggerFeedKey, weepingAngelTriggerFeedKey };

            _worker = new Thread(() => NetworkWorkerLoop(workerToken, username, apiKey, timeout,
                initialBackoff, maximumBackoff, spacing, maxPerMinute, feedKeys, triggerFeedKeys))
            {
                IsBackground = true,
                Name = "Adafruit IO MQTT"
            };
            _worker.Start();
            SetStatus("Connecting to Adafruit IO");
        }

        private void NetworkWorkerLoop(int workerToken, string username, string apiKey, int timeoutMilliseconds,
            float initialBackoffSeconds, float maximumBackoffSeconds, float spacingSeconds, int maxPerMinute,
            string[] feedKeys, string[] triggerFeedKeys)
        {
            float nextBackoff = initialBackoffSeconds;
            while (IsWorkerCurrent(workerToken))
            {
                MqttClient client = null;
                bool connectionReported = false;
                bool subscribedThisConnection = false;
                int connectionToken = Interlocked.Increment(ref _activeConnectionGeneration);
                MqttClient.MqttMsgPublishEventHandler receivedHandler = null;
                MqttClient.MqttMsgPublishedEventHandler publishedHandler = null;
                MqttClient.MqttMsgSubscribedEventHandler subscribedHandler = null;

                try
                {
                    client = new MqttClient(BrokerHost, BrokerPort, true, null, null, MqttSslProtocols.TLSv1_2);
                    client.ProtocolVersion = MqttProtocolVersion.Version_3_1_1;
                    client.Settings.TimeoutOnConnection = timeoutMilliseconds;
                    receivedHandler = (sender, args) => OnMqttMessageReceived(workerToken, connectionToken, args);
                    publishedHandler = (sender, args) => OnMqttPublishAcknowledged(workerToken, connectionToken, args);
                    subscribedHandler = (sender, args) => OnMqttSubscribeAcknowledged(workerToken, connectionToken, args);
                    client.MqttMsgPublishReceived += receivedHandler;
                    client.MqttMsgPublished += publishedHandler;
                    client.MqttMsgSubscribed += subscribedHandler;

                    string clientId = "nsj-" + Guid.NewGuid().ToString("N");
                    byte connectionResult = client.Connect(clientId, username, apiKey, true, 30);
                    if (connectionResult != 0)
                        throw new InvalidOperationException("Adafruit IO rejected the MQTT connection (CONNACK " + connectionResult.ToString(CultureInfo.InvariantCulture) + ").");

                    connectionReported = true;
                    EnqueueSignal(new BridgeSignal { Kind = SignalKind.Connected });
                    nextBackoff = initialBackoffSeconds;

                    while (IsWorkerCurrent(workerToken) && client.IsConnected)
                    {
                        if (_networkCommands.TryDequeue(out NetworkCommand command))
                        {
                            if (!IsCurrentSession(command.SessionGeneration)) continue;
                            if (command.Kind == CommandKind.SynchronizeSession)
                            {
                                QueueSessionSnapshotOnWorker(command, client, ref subscribedThisConnection,
                                    workerToken, connectionToken, timeoutMilliseconds, spacingSeconds, maxPerMinute,
                                    username, feedKeys, triggerFeedKeys);
                            }
                            else if (command.Kind == CommandKind.PublishLocalState)
                            {
                                QueueLocalPublicationsForVersion(command, client, workerToken, connectionToken,
                                    timeoutMilliseconds, spacingSeconds, maxPerMinute, username, feedKeys);
                            }
                            else
                                PublishMessageOnWorker(command, client, workerToken, connectionToken,
                                    timeoutMilliseconds, spacingSeconds, maxPerMinute);
                        }
                        else
                        {
                            _workerWake.WaitOne(100);
                        }
                    }
                }
                catch (Exception exception)
                {
                    if (IsWorkerCurrent(workerToken))
                    {
                        EnqueueSignal(new BridgeSignal
                        {
                            Kind = SignalKind.Disconnected,
                            Detail = "MQTT connection unavailable; retrying (" + exception.GetType().Name + ")."
                        });
                    }
                }
                finally
                {
                    if (client != null)
                    {
                        try
                        {
                            if (receivedHandler != null) client.MqttMsgPublishReceived -= receivedHandler;
                            if (publishedHandler != null) client.MqttMsgPublished -= publishedHandler;
                            if (subscribedHandler != null) client.MqttMsgSubscribed -= subscribedHandler;
                            if (client.IsConnected) client.Disconnect();
                        }
                        catch
                        {
                            // Closing a failed socket is best effort; the worker owns the client.
                        }
                    }

                    if (connectionReported && IsWorkerCurrent(workerToken))
                    {
                        EnqueueSignal(new BridgeSignal
                        {
                            Kind = SignalKind.Disconnected,
                            Detail = "Adafruit IO disconnected; reconnecting."
                        });
                    }
                }

                if (!IsWorkerCurrent(workerToken)) break;
                int waitMilliseconds = (int)Math.Ceiling(nextBackoff * 1000d);
                _workerWake.WaitOne(waitMilliseconds);
                nextBackoff = Math.Min(maximumBackoffSeconds, nextBackoff * 2f);
            }

            EnqueueSignal(new BridgeSignal { Kind = SignalKind.WorkerStopped });
            if (!_lifecycleActive) DisposeWorkerSignals();
        }

        private void OnMqttMessageReceived(int workerToken, int connectionToken, MqttMsgPublishEventArgs args)
        {
            if (!IsWorkerCurrent(workerToken) || connectionToken != Volatile.Read(ref _activeConnectionGeneration)) return;
            string payload = Encoding.UTF8.GetString(args.Message ?? Array.Empty<byte>());
            if (TryParseStatePayload(payload, out bool state) && ConsumeExpectedEcho(args.Topic, state)) return;

            EnqueueSignal(new BridgeSignal
            {
                Kind = SignalKind.IncomingMessage,
                SessionGeneration = Volatile.Read(ref _sessionGeneration),
                Topic = args.Topic,
                Payload = payload
            });
        }

        private void OnMqttPublishAcknowledged(int workerToken, int connectionToken, MqttMsgPublishedEventArgs args)
        {
            if (!IsWorkerCurrent(workerToken) || connectionToken != Volatile.Read(ref _activeConnectionGeneration)) return;
            if (_fireAndForgetIds.TryRemove(args.MessageId, out _)) return;   // QoS 0 blink data: nobody waits for it
            Interlocked.Exchange(ref _publishAckSucceeded, args.IsPublished ? 1 : 0);
            Interlocked.Exchange(ref _publishAckId, args.MessageId);
            try { _acknowledgementWake.Set(); }
            catch (ObjectDisposedException) { }
        }

        private void OnMqttSubscribeAcknowledged(int workerToken, int connectionToken, MqttMsgSubscribedEventArgs args)
        {
            if (!IsWorkerCurrent(workerToken) || connectionToken != Volatile.Read(ref _activeConnectionGeneration)) return;
            _grantedQosLevels = args.GrantedQoSLevels == null ? null : (byte[])args.GrantedQoSLevels.Clone();
            Interlocked.Exchange(ref _subscribeAckId, args.MessageId);
            try { _acknowledgementWake.Set(); }
            catch (ObjectDisposedException) { }
        }

        /// <summary>
        /// QoS 0 for blink data: it is replaced within seconds, so it does not wait for a PUBACK round trip and the next
        /// value is not held up. The TLS/TCP connection still delivers it in order.
        /// </summary>
        private bool PublishWithoutAcknowledgement(MqttClient client, string topic, string payload)
        {
            if (_fireAndForgetIds.Count > 64) _fireAndForgetIds.Clear();
            ushort messageId = client.Publish(topic, Encoding.UTF8.GetBytes(payload), MqttMsgBase.QOS_LEVEL_AT_MOST_ONCE, false);
            _fireAndForgetIds[messageId] = 0;
            return true;
        }

        private bool PublishWithAcknowledgement(MqttClient client, string topic, string payload,
            int timeoutMilliseconds, int workerToken)
        {
            Interlocked.Exchange(ref _publishAckId, -1);
            Interlocked.Exchange(ref _publishAckSucceeded, 0);
            ushort messageId = client.Publish(topic, Encoding.UTF8.GetBytes(payload),
                MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE, false);
            long deadline = Stopwatch.GetTimestamp() + (long)(timeoutMilliseconds / 1000d * Stopwatch.Frequency);

            while (IsWorkerCurrent(workerToken) && client.IsConnected && Stopwatch.GetTimestamp() < deadline)
            {
                if (Interlocked.CompareExchange(ref _publishAckId, -1, messageId) == messageId)
                    return Interlocked.Exchange(ref _publishAckSucceeded, 0) == 1;
                _acknowledgementWake.WaitOne(50);
            }

            if (!IsWorkerCurrent(workerToken)) return false;
            if (!client.IsConnected) throw new InvalidOperationException("MQTT connection closed before the publish acknowledgement arrived.");
            throw new TimeoutException("Adafruit IO publish acknowledgement timed out.");
        }

        private bool WaitForSubscriptionAcknowledgement(ushort messageId, int timeoutMilliseconds, int workerToken)
        {
            long deadline = Stopwatch.GetTimestamp() + (long)(timeoutMilliseconds / 1000d * Stopwatch.Frequency);
            while (IsWorkerCurrent(workerToken) && Stopwatch.GetTimestamp() < deadline)
            {
                if (Interlocked.CompareExchange(ref _subscribeAckId, -1, messageId) == messageId) return true;
                _acknowledgementWake.WaitOne(50);
            }
            return false;
        }

        private bool WaitForPublishSlot(int sessionGeneration, int workerToken, float spacingSeconds, int maxPerMinute)
        {
            while (IsWorkerCurrent(workerToken) && IsCurrentSession(sessionGeneration))
            {
                long serverThrottleUntil = Interlocked.Read(ref _serverThrottleUntilUtcTicks);
                long utcTicksRemaining = serverThrottleUntil - DateTime.UtcNow.Ticks;
                if (utcTicksRemaining > 0)
                {
                    int throttleWait = Math.Max(1, Math.Min(1000,
                        (int)Math.Ceiling(utcTicksRemaining / (double)TimeSpan.TicksPerMillisecond)));
                    _workerWake.WaitOne(throttleWait);
                    continue;
                }

                int lowered = Volatile.Read(ref _publishCapOverride);
                int cap = lowered > 0 ? Math.Min(maxPerMinute, lowered) : maxPerMinute;
                if (TryReservePublishSlot(spacingSeconds, cap, out int waitMilliseconds)) return true;
                _workerWake.WaitOne(Math.Max(1, waitMilliseconds));
            }
            return false;
        }

        private static bool TryReservePublishSlot(float spacingSeconds, int maxPerMinute, out int waitMilliseconds)
        {
            lock (PublishLimiterLock)
            {
                long now = Stopwatch.GetTimestamp();
                long minuteTicks = 60L * Stopwatch.Frequency;
                while (PublishTicks.Count > 0 && now - PublishTicks.Peek() >= minuteTicks)
                    PublishTicks.Dequeue();

                if (LastPublishTick != 0)
                {
                    long spacingTicks = (long)(Math.Max(0.1f, spacingSeconds) * Stopwatch.Frequency);
                    long spacingRemaining = spacingTicks - (now - LastPublishTick);
                    if (spacingRemaining > 0)
                    {
                        waitMilliseconds = Math.Max(1, (int)Math.Ceiling(spacingRemaining * 1000d / Stopwatch.Frequency));
                        return false;
                    }
                }

                if (PublishTicks.Count >= Math.Max(1, maxPerMinute))
                {
                    long remaining = minuteTicks - (now - PublishTicks.Peek());
                    waitMilliseconds = Math.Max(1, (int)Math.Ceiling(remaining * 1000d / Stopwatch.Frequency));
                    return false;
                }

                PublishTicks.Enqueue(now);
                LastPublishTick = now;
                waitMilliseconds = 0;
                return true;
            }
        }

        private void RegisterExpectedEcho(string topic, bool state)
        {
            lock (_echoLock)
            {
                RemoveExpiredEchoes();
                if (!_expectedEchoes.TryGetValue(topic, out Queue<EchoMarker> markers))
                {
                    markers = new Queue<EchoMarker>();
                    _expectedEchoes.Add(topic, markers);
                }
                markers.Enqueue(new EchoMarker { IsOn = state, CreatedAt = Stopwatch.GetTimestamp() });
            }
        }

        private bool ConsumeExpectedEcho(string topic, bool state)
        {
            lock (_echoLock)
            {
                RemoveExpiredEchoes();
                if (!_expectedEchoes.TryGetValue(topic, out Queue<EchoMarker> markers)) return false;
                if (markers.Count == 0 || markers.Peek().IsOn != state) return false;
                markers.Dequeue();
                if (markers.Count == 0) _expectedEchoes.Remove(topic);
                return true;
            }
        }

        private void RemoveExpiredEchoes()
        {
            long now = Stopwatch.GetTimestamp();
            long expiry = 5L * Stopwatch.Frequency;
            List<string> emptyTopics = null;
            foreach (KeyValuePair<string, Queue<EchoMarker>> pair in _expectedEchoes)
            {
                Queue<EchoMarker> markers = pair.Value;
                while (markers.Count > 0 && now - markers.Peek().CreatedAt > expiry) markers.Dequeue();
                if (markers.Count == 0)
                {
                    if (emptyTopics == null) emptyTopics = new List<string>();
                    emptyTopics.Add(pair.Key);
                }
            }
            if (emptyTopics == null) return;
            for (int i = 0; i < emptyTopics.Count; i++) _expectedEchoes.Remove(emptyTopics[i]);
        }

        private void EnqueueSignal(BridgeSignal signal)
        {
            if (_lifecycleActive && !_stopRequested) _signals.Enqueue(signal);
        }

        private void TrimInboundQueue()
        {
            while (_incomingMessages.Count > MaximumQueuedInboundMessages)
                if (!_incomingMessages.TryDequeue(out _)) break;
        }

        private bool ValidateConfiguration(out string error)
        {
            error = null;
            if (bindings == null || bindings.Count == 0)
            {
                error = $"At least one X10 switch binding is required; found {bindings?.Count ?? 0}.";
                return false;
            }

            HashSet<string> feedKeys = new HashSet<string>(StringComparer.Ordinal);
            HashSet<LightSwitchInteract> switches = new HashSet<LightSwitchInteract>();
            for (int i = 0; i < bindings.Count; i++)
            {
                LightBinding binding = bindings[i];
                if (binding == null || binding.Switch == null || string.IsNullOrWhiteSpace(binding.Label))
                {
                    error = $"Binding {i + 1} is missing its label or LightSwitchInteract reference.";
                    return false;
                }
                if (!IsValidFeedKey(binding.FeedKey))
                {
                    error = $"Binding '{binding.Label}' has an invalid Adafruit feed key.";
                    return false;
                }
                if (!feedKeys.Add(binding.FeedKey))
                {
                    error = $"The feed key '{binding.FeedKey}' is assigned more than once.";
                    return false;
                }
                if (!switches.Add(binding.Switch))
                {
                    error = $"The switch '{binding.Switch.name}' is assigned to more than one feed.";
                    return false;
                }
            }
            string[] featureKeys = { smillyTriggerFeedKey, marceTriggerFeedKey, dayProgressFeedKey, campaignProgressFeedKey, weepingAngelTriggerFeedKey };
            for (int i = 0; i < featureKeys.Length; i++)
            {
                if (!IsValidFeedKey(featureKeys[i]) || !feedKeys.Add(featureKeys[i]))
                {
                    error = "The abnormal/progress feed keys must be valid and unique alongside the light feeds.";
                    return false;
                }
            }
            if (smillyChase == null || marceGame == null || missionSystem == null || weepingAngel == null)
            {
                error = "Assign SmillyChaseEncounter, MarceLittleGame, WeepingAngelEncounter and MissionSystem for the Adafruit features.";
                return false;
            }
            if (bootstrapper == null || stressEffects == null || dayTransition == null ||
                lightEffectEvents == null || lightEffectEvents.Length != 2 ||
                lightEffectEvents[0] == null || lightEffectEvents[1] == null)
            {
                error = "Assign DayBootstrapper, StressEffectsController, DayTransitionController, and both light-effect AbnormalEvents.";
                return false;
            }
            if (lightEffectEvents[0] == lightEffectEvents[1])
            {
                error = "Flicker and Inside Darkness must reference two different AbnormalEvents.";
                return false;
            }
            return true;
        }

        private void AllocateBindingState()
        {
            int count = bindings == null ? 0 : bindings.Count;
            _pendingRemoteCommands = new bool[count];
            _pendingRemoteStates = new bool[count];
            _dirtyLocalStates = new bool[count];
            _localPublishQueued = new bool[count];
            _localStateVersions = new int[count];
            _switchHandlers = new Action<bool>[count];
        }

        private void BuildTopicLookup()
        {
            _bindingIndexByTopic.Clear();
            _triggerIndexByTopic.Clear();
            if (bindings == null) return;
            for (int i = 0; i < bindings.Count; i++)
            {
                LightBinding binding = bindings[i];
                if (binding == null || !IsValidFeedKey(binding.FeedKey)) continue;
                string topic = BuildFeedTopic(_username ?? "", binding.FeedKey);
                if (!_bindingIndexByTopic.ContainsKey(topic)) _bindingIndexByTopic.Add(topic, i);
            }
            if (IsValidFeedKey(smillyTriggerFeedKey))
                _triggerIndexByTopic[BuildFeedTopic(_username ?? "", smillyTriggerFeedKey)] = 0;
            if (IsValidFeedKey(marceTriggerFeedKey))
                _triggerIndexByTopic[BuildFeedTopic(_username ?? "", marceTriggerFeedKey)] = 1;
            if (IsValidFeedKey(weepingAngelTriggerFeedKey))
                _triggerIndexByTopic[BuildFeedTopic(_username ?? "", weepingAngelTriggerFeedKey)] = 2;
        }

        private void ClearPendingCommands()
        {
            ClearPendingRemoteCommands();
            Array.Clear(_dirtyLocalStates, 0, _dirtyLocalStates.Length);
            Array.Clear(_localPublishQueued, 0, _localPublishQueued.Length);
            _localPublishTimes.Clear();
            _dayProgressQueued = false;
            _campaignProgressQueued = false;
        }

        private void ClearPendingRemoteCommands()
        {
            if (_pendingRemoteCommands == null) return;
            Array.Clear(_pendingRemoteCommands, 0, _pendingRemoteCommands.Length);
        }

        private void SetStatus(string status)
        {
            _status = status;
            if (debugTrace) Debug.Log($"[{nameof(AdafruitLightBridge)}] {status}", this);
        }

        private void Trace(string message)
        {
            if (debugTrace) Debug.Log($"[{nameof(AdafruitLightBridge)}] {message}", this);
        }

        private void WarnRateLimited(string key, string message)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (_lastWarningTimes.TryGetValue(key, out double previous) && now - previous < 10d) return;
            _lastWarningTimes[key] = now;
            Debug.LogWarning($"[{nameof(AdafruitLightBridge)}] {message}", this);
        }

        private string Sanitize(string message)
        {
            if (string.IsNullOrEmpty(message)) return string.Empty;
            if (!string.IsNullOrEmpty(_apiKey)) message = message.Replace(_apiKey, "[redacted]");
            if (!string.IsNullOrEmpty(_username)) message = message.Replace(_username, "[username]");
            return message;
        }

        private bool IsWorkerCurrent(int workerToken)
        {
            return !_stopRequested && workerToken == Volatile.Read(ref _workerGeneration);
        }

        private bool IsCurrentSession(int sessionGeneration)
        {
            return sessionGeneration == Volatile.Read(ref _sessionGeneration) && _gameplaySessionActive;
        }

        private bool TryParseThrottleDelaySeconds(string payload, out int seconds)
        {
            seconds = 60;
            if (string.IsNullOrWhiteSpace(payload)) return false;
            Match untilMatch = Regex.Match(payload, @"(?<seconds>\d+)\s+seconds?\s+until\s+throttle", RegexOptions.IgnoreCase);
            if (untilMatch.Success && int.TryParse(untilMatch.Groups["seconds"].Value, out seconds))
            {
                seconds = Mathf.Clamp(seconds, 1, 600);
                return true;
            }

            Match windowMatch = Regex.Match(payload, @"next\s+(?<seconds>\d+)\s+seconds?", RegexOptions.IgnoreCase);
            if (windowMatch.Success && int.TryParse(windowMatch.Groups["seconds"].Value, out seconds))
            {
                seconds = Mathf.Clamp(seconds, 1, 600);
                return true;
            }
            return false;
        }

        internal static bool TryParseStatePayload(string payload, out bool isOn)
        {
            string normalized = payload?.Trim();
            if (normalized == "1")
            {
                isOn = true;
                return true;
            }
            if (normalized == "0")
            {
                isOn = false;
                return true;
            }
            isOn = false;
            return false;
        }


        internal static string BuildFeedTopic(string username, string feedKey)
        {
            return username + "/feeds/" + feedKey;
        }

        internal static void ApplyCloudState(LightSwitchInteract target, bool desiredState)
        {
            if (target != null) target.SetLights(desiredState);
        }

        private static bool IsValidFeedKey(string feedKey)
        {
            if (string.IsNullOrWhiteSpace(feedKey) || feedKey.Length > 64) return false;
            int groupSeparator = feedKey.IndexOf('.');
            if (groupSeparator != feedKey.LastIndexOf('.')) return false;
            if (groupSeparator < 0) return IsValidFeedKeySegment(feedKey, 0, feedKey.Length);

            return IsValidFeedKeySegment(feedKey, 0, groupSeparator) &&
                   IsValidFeedKeySegment(feedKey, groupSeparator + 1, feedKey.Length - groupSeparator - 1);
        }

        private static bool IsValidFeedKeySegment(string feedKey, int start, int length)
        {
            if (length <= 0 || !IsLowerAlphaNumeric(feedKey[start])) return false;
            for (int i = start + 1; i < start + length; i++)
            {
                char character = feedKey[i];
                if (!IsLowerAlphaNumeric(character) && character != '-' && character != '_') return false;
            }
            return true;
        }

        private static bool IsLowerAlphaNumeric(char character)
        {
            return (character >= 'a' && character <= 'z') || (character >= '0' && character <= '9');
        }

        private void DisposeWorkerSignals()
        {
            if (Interlocked.Exchange(ref _workerSignalsDisposed, 1) != 0) return;
            _workerWake.Dispose();
            _acknowledgementWake.Dispose();
        }
    }
}
