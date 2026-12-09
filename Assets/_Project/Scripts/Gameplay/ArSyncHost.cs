using NightShiftJanitor.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.AR;
using NightShiftJanitor.AR.Sync;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// PC side of the AR sync through the Docker MQTT broker (Docker/docker-compose.yml).
    /// - Every shift gets a session id; while the broker is reachable the AR QR codes carry it with this PC's LAN address,
    ///   so the phone joins the shift.
    /// - Publishes which trash spots of the AR catalog are gone (retained state): picked up here, cleaned on the phone,
    ///   or not part of today's shift.
    /// - Trash cleaned on the phone is removed here too; a soda can counts for the collect-can objective.
    /// Without Docker nothing changes: the codes stay offline and the phone plays on its own.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ArSyncHost : MonoBehaviour
    {
        [SerializeField] private bool syncEnabled = true;
        [Tooltip("Broker address seen from this PC (Docker publishes it on localhost).")]
        [SerializeField] private string brokerHost = "127.0.0.1";
        [SerializeField] private int brokerPort = ArSyncTopics.DefaultPort;
        [Tooltip("Broker address written in the QR code for the phone. Empty: this PC's LAN IPv4 address.")]
        [SerializeField] private string advertisedHost = "";
        [SerializeField] private ArAreaCatalog catalog;
        [SerializeField] private ShiftEventChannel shiftEvents;
        [SerializeField, Min(0.1f)] private float pollSeconds = 0.5f;

        [Header("Minigame reward")]
        [Tooltip("In-game money paid when the phone finishes an area's AR minigame.")]
        [SerializeField, Min(0)] private int minigameReward = 1000000;
        [Tooltip("Pay at most one AR reward per day; once it is paid every AR QR code disappears until the next day, " +
                 "so the minigame cannot be farmed for money (e.g. after the schoolyard the tenth-floor code is gone).")]
        [SerializeField] private bool oneRewardPerDay = true;

        public static ArSyncHost Instance { get; private set; }
        /// <summary>Session or connection changed: the QR codes must be redrawn.</summary>
        public static event Action Changed;
        /// <summary>A minigame reward was paid: the QR codes check <see cref="CodesHiddenToday"/>.</summary>
        public static event Action RewardPaid;

        /// <summary>Money paid for a finished AR minigame (also read by the mobile game, where this host is switched off).</summary>
        public static int ConfiguredReward()
        {
            var host = Instance != null ? Instance : FindFirstObjectByType<ArSyncHost>(FindObjectsInactive.Include);
            return host != null ? host.minigameReward : 0;
        }

        /// <summary>True when today's AR reward is already paid and the codes must stay hidden.</summary>
        public static bool CodesHiddenToday
        {
            get
            {
                var host = Instance;
                if (host == null || !host.oneRewardPerDay) return false;
                int day = CurrentDay();
                return day > 0 && PlayerDataManager.Instance != null && PlayerDataManager.Instance.Data?.run != null &&
                       PlayerDataManager.Instance.Data.run.arRewardDay == day;
            }
        }

        public string SessionId { get; private set; }
        public bool Online => _link != null && _link.Connected && !_ended;
        /// <summary>"host:port" the phone connects to.</summary>
        public string Server { get; private set; }

        private sealed class PcTrash
        {
            public string AreaId;
            public WorldItemPickup Pickup;
            public bool WasPresent;   // seen in the world during this session: its disappearance is a pickup
        }

        private readonly Dictionary<string, PcTrash> _pcTrash = new Dictionary<string, PcTrash>();
        private readonly Dictionary<string, string> _areaOfTrash = new Dictionary<string, string>();
        private readonly HashSet<string> _cleanedOnPhone = new HashSet<string>();
        private HashSet<string> _published = new HashSet<string>();
        private ArSyncLink _link;
        private bool _ended = true;
        private float _nextPoll;
        private bool _forcePublish;

        private GameObject _toast;
        private Text _toastText;
        private float _toastUntil;

        public void Configure(ArAreaCatalog areas, ShiftEventChannel events)
        {
            catalog = areas;
            shiftEvents = events;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnEnable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged += OnPhaseChanged;
        }

        private void OnDisable()
        {
            if (shiftEvents != null) shiftEvents.OnPhaseChanged -= OnPhaseChanged;
        }

        private void Start()
        {
            if (!syncEnabled || catalog == null) return;
            string lan = string.IsNullOrWhiteSpace(advertisedHost)
                ? (IsLoopback(brokerHost) ? ArSyncTopics.LocalIPv4() : brokerHost)
                : advertisedHost.Trim();
            Server = string.IsNullOrEmpty(lan) ? null : $"{lan}:{brokerPort}";
            _link = new ArSyncLink(brokerHost, brokerPort, $"nsj-pc-{ArSyncTopics.NewSessionId()}");
            _link.ConnectionChanged += OnConnectionChanged;
            _link.MessageReceived += OnMessage;
            _link.Start();
            BeginSession();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_toast != null) Destroy(_toast);
            if (_link == null) return;
            EndSession();
            _link.Close(800);
            _link = null;
        }

        private static bool IsLoopback(string host) =>
            string.IsNullOrWhiteSpace(host) || host == "localhost" || host.StartsWith("127.") || host == "::1";

        // ── session ──────────────────────────────────────────────────────────

        private void OnPhaseChanged(ShiftPhase phase)
        {
            if (_link == null) return;
            if (phase == ShiftPhase.IN_PROGRESS)
            {
                if (_ended) BeginSession();
                else
                {
                    MapPcTrash();            // today's cans are chosen when the shift starts
                    _forcePublish = true;
                }
            }
            else if (phase == ShiftPhase.ENDED) EndSession();
        }

        private void BeginSession()
        {
            SessionId = ArSyncTopics.NewSessionId();
            _ended = false;
            _cleanedOnPhone.Clear();
            _published = new HashSet<string>();
            MapPcTrash();
            _link.Subscribe(ArSyncTopics.Clean(SessionId));
            _link.Subscribe(ArSyncTopics.Done(SessionId));
            _link.Publish(ArSyncTopics.Pc(SessionId), JsonUtility.ToJson(new ArSyncPcEvent { type = "start", day = CurrentDay() }));
            _forcePublish = true;
            Debug.Log($"[AR Sync] Shift session {SessionId}, phone server {Server ?? "(no LAN address)"}");
            Changed?.Invoke();
        }

        private void EndSession()
        {
            if (_ended || _link == null) return;
            PublishState(Hidden(), open: false);
            _link.Publish(ArSyncTopics.Pc(SessionId), JsonUtility.ToJson(new ArSyncPcEvent { type = "end", day = CurrentDay() }));
            _ended = true;
            Changed?.Invoke();
        }

        private static int CurrentDay() =>
            PlayerDataManager.Instance != null && PlayerDataManager.Instance.Data != null ? PlayerDataManager.Instance.Data.run.currentDay : 0;

        /// <summary>Links each catalog trash spot baked from the PC game to its WorldItemPickup (same place).</summary>
        private void MapPcTrash()
        {
            _pcTrash.Clear();
            _areaOfTrash.Clear();
            var pickups = FindObjectsByType<WorldItemPickup>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var area in catalog.areas)
            foreach (var point in area.trash)
            {
                _areaOfTrash[point.id] = area.id;
                if (!point.fromPcGame) continue;
                Vector3 world = area.worldOrigin + point.localPosition;
                WorldItemPickup best = null;
                float bestDistance = 0.35f;
                foreach (var pickup in pickups)
                {
                    if (pickup == null) continue;
                    Vector3 p = pickup.PersistenceRoot.transform.position;
                    if (Mathf.Abs(p.y - world.y) > 3f) continue;
                    float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(world.x, world.z));
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = pickup;
                    }
                }
                _pcTrash[point.id] = new PcTrash { AreaId = area.id, Pickup = best };
            }
        }

        private static bool Present(PcTrash trash) =>
            trash.Pickup != null && trash.Pickup.PersistenceRoot != null && trash.Pickup.PersistenceRoot.activeInHierarchy;

        private HashSet<string> Hidden()
        {
            var hidden = new HashSet<string>(_cleanedOnPhone);
            foreach (var pair in _pcTrash)
                if (!Present(pair.Value)) hidden.Add(pair.Key);
            return hidden;
        }

        private void PublishState(HashSet<string> hidden, bool open = true)
        {
            var state = new ArSyncState { day = CurrentDay(), open = open, hidden = hidden.OrderBy(id => id, StringComparer.Ordinal).ToArray() };
            _link.Publish(ArSyncTopics.State(SessionId), JsonUtility.ToJson(state), retain: true);
            _published = hidden;
        }

        // ── per frame ────────────────────────────────────────────────────────

        private void Update()
        {
            if (_link == null) return;
            _link.Pump();
            if (_toast != null && _toast.activeSelf && Time.unscaledTime > _toastUntil) _toast.SetActive(false);
            if (_ended || (Time.unscaledTime < _nextPoll && !_forcePublish)) return;
            _nextPoll = Time.unscaledTime + pollSeconds;

            // Spots that were in the world and are now destroyed were picked up by the player: report them.
            foreach (var pair in _pcTrash)
            {
                var trash = pair.Value;
                if (Present(trash))
                {
                    trash.WasPresent = true;
                    continue;
                }
                if (!trash.WasPresent || trash.Pickup != null) continue;   // deactivated (not today's) or never matched
                trash.WasPresent = false;
                if (_cleanedOnPhone.Contains(pair.Key)) continue;
                _link.Publish(ArSyncTopics.Pc(SessionId), JsonUtility.ToJson(new ArSyncPcEvent
                    { type = "pickup", day = CurrentDay(), area = trash.AreaId, trash = pair.Key }));
            }
            var hidden = Hidden();
            if (!_forcePublish && hidden.SetEquals(_published)) return;
            _forcePublish = false;
            PublishState(hidden);
        }

        private void OnConnectionChanged(bool connected)
        {
            Debug.Log(connected
                ? $"[AR Sync] Connected to the broker {brokerHost}:{brokerPort}; QR codes now carry session {SessionId}"
                : $"[AR Sync] Broker {brokerHost}:{brokerPort} not reachable ({_link.LastError}); QR codes are offline");
            if (connected) _forcePublish = true;
            Changed?.Invoke();
        }

        private void OnMessage(string topic, string json)
        {
            if (topic == ArSyncTopics.Done(SessionId))
            {
                if (ArSyncLink.TryParse(json, out ArSyncDone done)) PayReward(done);
                return;
            }
            if (_ended || topic != ArSyncTopics.Clean(SessionId) || !ArSyncLink.TryParse(json, out ArSyncClean clean)) return;
            if (string.IsNullOrEmpty(clean.trash) || !_areaOfTrash.TryGetValue(clean.trash, out var areaId)) return;
            if (!_cleanedOnPhone.Add(clean.trash)) return;

            if (_pcTrash.TryGetValue(clean.trash, out var trash) && Present(trash))
            {
                bool countsForObjective = trash.Pickup.IsSodaCan;
                GameObject root = trash.Pickup.PersistenceRoot;
                PersistentWorldObject.MarkRemoved(root);
                Destroy(root);
                if (countsForObjective) MissionEvents.ReportProgress(ObjectiveId.CollectCan, 1f);
            }
            var area = catalog.Find(areaId);
            string where = area != null ? GameLocalization.Text(area.displayName) : areaId;
            ShowToast(clean.via == "gesture"
                ? GameLocalization.Pair($"Điện thoại đã dọn một bãi rác ở {where} (cử chỉ tay)", $"The phone cleared a litter pile in {where} (hand gesture)")
                : GameLocalization.Pair($"Điện thoại đã dọn một bãi rác ở {where}", $"The phone cleared a litter pile in {where}"));
            _forcePublish = true;
        }

        /// <summary>Pays the minigame reward (once per day when <see cref="oneRewardPerDay"/>) and answers the phone.</summary>
        private void PayReward(ArSyncDone done)
        {
            var area = catalog.Find(done.area);
            if (area == null || done.cleaned <= 0) return;
            bool granted = minigameReward > 0 && !CodesHiddenToday;
            if (granted)
            {
                var economy = EconomySystem.Instance;
                if (economy != null) economy.AddMoney(minigameReward, "AR minigame " + area.id);
                else if (PlayerDataManager.Instance?.Data?.economy != null) PlayerDataManager.Instance.Data.economy.money += minigameReward;
                if (PlayerDataManager.Instance?.Data?.run != null) PlayerDataManager.Instance.Data.run.arRewardDay = CurrentDay();
                ShowToast(GameLocalization.Pair($"Hoàn thành minigame AR ở {GameLocalization.Text(area.displayName)}: +{NightShiftJanitor.UI.HudStyle.Money(minigameReward)}",
                    $"AR minigame done in {GameLocalization.Text(area.displayName)}: +{NightShiftJanitor.UI.HudStyle.Money(minigameReward)}"));
            }
            else ShowToast(GameLocalization.Pair($"Minigame AR ở {GameLocalization.Text(area.displayName)} xong, nhưng hôm nay đã nhận thưởng rồi",
                $"AR minigame in {GameLocalization.Text(area.displayName)} done, but today's reward was already paid"));
            _link.Publish(ArSyncTopics.Reward(SessionId), JsonUtility.ToJson(new ArSyncReward
                { area = area.id, amount = granted ? minigameReward : 0, granted = granted, device = done.device }));
            Debug.Log($"[AR Sync] minigame {area.id} done by {done.device}: {done.cleaned} cleaned in {done.seconds:0}s, reward {(granted ? minigameReward : 0)}");
            if (granted) RewardPaid?.Invoke();
        }

        // ── toast ────────────────────────────────────────────────────────────

        private void ShowToast(string message)
        {
            if (_toast == null)
            {
                _toast = new GameObject("AR Sync Toast");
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
                rect.sizeDelta = new Vector2(900f, 64f);
                panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.72f);
                var text = new GameObject("Text", typeof(RectTransform), typeof(Text));
                text.transform.SetParent(panel.transform, false);
                var textRect = (RectTransform)text.transform;
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = textRect.offsetMax = Vector2.zero;
                _toastText = text.GetComponent<Text>();
                _toastText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                _toastText.fontSize = 28;
                _toastText.alignment = TextAnchor.MiddleCenter;
                _toastText.color = new Color(0.55f, 1f, 0.75f);
            }
            _toastText.text = message;
            _toast.SetActive(true);
            _toastUntil = Time.unscaledTime + 4f;
        }
    }
}
