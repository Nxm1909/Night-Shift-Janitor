using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.AR.Sync
{
    /// <summary>
    /// Phone side of the shift sync, started when the scanned QR code carries a session and a server (s=, h=):
    /// follows the PC's trash state (spots picked up on the PC disappear from the AR map) and reports each spot
    /// cleaned on the phone, which removes it from the PC game.
    /// </summary>
    public sealed class ArPhoneSync : IDisposable
    {
        public readonly string SessionId;
        public readonly string AreaId;
        public readonly string Device;

        /// <summary>Spots that are gone on the PC side (latest state). Main thread.</summary>
        public event Action<HashSet<string>> HiddenChanged;
        /// <summary>The shift ended on the PC.</summary>
        public event Action ShiftEnded;
        /// <summary>The PC answered <see cref="ReportDone"/> (main thread).</summary>
        public event Action<ArSyncReward> RewardReceived;

        public bool Connected => _link.Connected;
        public bool HasState { get; private set; }
        public bool ShiftOpen { get; private set; } = true;
        public HashSet<string> Hidden { get; } = new HashSet<string>();
        public string Server => $"{_link.Host}:{_link.Port}";
        public string LastError => _link.LastError;

        readonly ArSyncLink _link;

        public static bool TryStart(ArQrPayload payload, out ArPhoneSync sync)
        {
            sync = null;
            if (!payload.IsOnline || !ArSyncTopics.TrySplitServer(payload.Server, out var host, out int port)) return false;
            sync = new ArPhoneSync(payload.SessionId, payload.AreaId, host, port, ArSyncTopics.DeviceId());
            return true;
        }

        public ArPhoneSync(string session, string area, string host, int port, string device)
        {
            SessionId = session;
            AreaId = area;
            Device = device;
            string presence = ArSyncTopics.Phone(session, device);
            _link = new ArSyncLink(host, port, "nsj-phone-" + device, presence,
                JsonUtility.ToJson(new ArSyncPresence { online = false, area = area }));
            _link.MessageReceived += OnMessage;
            _link.ConnectionChanged += connected =>
            {
                if (connected) _link.Publish(presence, JsonUtility.ToJson(new ArSyncPresence { online = true, area = area }), retain: true);
            };
            _link.Subscribe(ArSyncTopics.State(session));
            _link.Subscribe(ArSyncTopics.Reward(session));
            _link.Start();
        }

        public void Pump() => _link.Pump();

        public void ReportCleaned(ArTrashPoint point, bool byGesture)
        {
            if (point == null) return;
            Hidden.Add(point.id);
            _link.Publish(ArSyncTopics.Clean(SessionId), JsonUtility.ToJson(new ArSyncClean
            {
                area = AreaId,
                trash = point.id,
                via = byGesture ? "gesture" : "button",
                device = Device,
            }));
        }

        /// <summary>Tells the PC the area is done, so it can pay the reward.</summary>
        public void ReportDone(int cleaned, float seconds, int byGesture, int byButton)
        {
            _link.Publish(ArSyncTopics.Done(SessionId), JsonUtility.ToJson(new ArSyncDone
            {
                area = AreaId, cleaned = cleaned, seconds = seconds, gesture = byGesture, button = byButton, device = Device,
            }));
        }

        void OnMessage(string topic, string json)
        {
            if (topic == ArSyncTopics.Reward(SessionId))
            {
                if (ArSyncLink.TryParse(json, out ArSyncReward reward) && reward.device == Device) RewardReceived?.Invoke(reward);
                return;
            }
            if (topic != ArSyncTopics.State(SessionId) || !ArSyncLink.TryParse(json, out ArSyncState state)) return;
            HasState = true;
            Hidden.Clear();
            if (state.hidden != null) Hidden.UnionWith(state.hidden);
            HiddenChanged?.Invoke(Hidden);
            if (ShiftOpen && !state.open)
            {
                ShiftOpen = false;
                ShiftEnded?.Invoke();
            }
        }

        public void Dispose()
        {
            // A clean disconnect does not fire the last will: say goodbye explicitly.
            _link.Publish(ArSyncTopics.Phone(SessionId, Device), JsonUtility.ToJson(new ArSyncPresence { online = false, area = AreaId }), retain: true);
            _link.Close(800);
        }
    }
}
