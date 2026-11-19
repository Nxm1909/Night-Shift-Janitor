using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using uPLibrary.Networking.M2Mqtt;
using uPLibrary.Networking.M2Mqtt.Messages;
using UnityEngine;

namespace NightShiftJanitor.AR.Sync
{
    /// <summary>
    /// A small MQTT connection (M2Mqtt) for the AR sync: connects and reconnects on a background thread, keeps the
    /// subscriptions, queues publishes while offline, and hands received messages and connection changes to the main
    /// thread through <see cref="Pump"/> (call it every frame).
    /// </summary>
    public sealed class ArSyncLink : IDisposable
    {
        public readonly string Host;
        public readonly int Port;
        public readonly string ClientId;

        /// <summary>Main thread (from Pump): connected / disconnected.</summary>
        public event Action<bool> ConnectionChanged;
        /// <summary>Main thread (from Pump): topic, UTF-8 payload.</summary>
        public event Action<string, string> MessageReceived;

        public bool Connected => _client != null && _client.IsConnected;
        public string LastError { get; private set; }

        readonly string _willTopic;
        readonly string _willMessage;
        readonly List<string> _subscriptions = new List<string>();
        readonly ConcurrentQueue<(string topic, byte[] payload, bool retain)> _outgoing = new ConcurrentQueue<(string, byte[], bool)>();
        readonly ConcurrentQueue<(string topic, string payload)> _incoming = new ConcurrentQueue<(string, string)>();
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        volatile bool _stop;
        volatile bool _resubscribe;
        Thread _thread;
        MqttClient _client;
        bool _reportedConnected;

        public ArSyncLink(string host, int port, string clientId, string willTopic = null, string willMessage = null)
        {
            Host = host;
            Port = port;
            ClientId = clientId;
            _willTopic = willTopic;
            _willMessage = willMessage;
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "AR sync MQTT" };
            _thread.Start();
        }

        public void Subscribe(string topic)
        {
            lock (_subscriptions)
                if (!_subscriptions.Contains(topic)) _subscriptions.Add(topic);
            _resubscribe = true;
            _wake.Set();
        }

        /// <summary>QoS 1. Queued while offline and sent once connected.</summary>
        public void Publish(string topic, string json, bool retain = false)
        {
            _outgoing.Enqueue((topic, Encoding.UTF8.GetBytes(json ?? ""), retain));
            _wake.Set();
        }

        public void Pump()
        {
            bool connected = Connected;
            if (connected != _reportedConnected)
            {
                _reportedConnected = connected;
                ConnectionChanged?.Invoke(connected);
            }
            while (_incoming.TryDequeue(out var message)) MessageReceived?.Invoke(message.topic, message.payload);
        }

        /// <summary>Sends what is queued (best effort, up to <paramref name="milliseconds"/>), then disconnects.</summary>
        public void Dispose() => Close(500);

        public void Close(int milliseconds)
        {
            if (_stop) return;
            var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (Connected && !_outgoing.IsEmpty && DateTime.UtcNow < deadline)
            {
                _wake.Set();
                Thread.Sleep(20);
            }
            _stop = true;
            _wake.Set();
            try
            {
                if (_client != null && _client.IsConnected) _client.Disconnect();
            }
            catch (Exception) { /* closing anyway */ }
        }

        void Run()
        {
            int delay = 1000;
            while (!_stop)
            {
                if (!Connected)
                {
                    if (TryConnect()) delay = 1000;
                    else
                    {
                        _wake.WaitOne(delay);
                        delay = Math.Min(delay * 2, 8000);
                        continue;
                    }
                }
                try
                {
                    if (_resubscribe) SubscribeAll();
                    while (Connected && _outgoing.TryPeek(out var message))
                    {
                        _client.Publish(message.topic, message.payload, MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE, message.retain);
                        _outgoing.TryDequeue(out _);
                    }
                }
                catch (Exception e)
                {
                    LastError = e.Message;   // the connection dropped: reconnect on the next loop
                }
                _wake.WaitOne(250);
            }
        }

        bool TryConnect()
        {
            try
            {
                // Fail fast on a wrong address instead of waiting for the system TCP timeout (about 20 s).
                using (var probe = new TcpClient())
                {
                    var attempt = probe.BeginConnect(Host, Port, null, null);
                    if (!attempt.AsyncWaitHandle.WaitOne(3000) || !probe.Connected)
                    {
                        LastError = $"{Host}:{Port} is not reachable";
                        return false;
                    }
                    probe.EndConnect(attempt);
                }
                var client = new MqttClient(Host, Port, false, null, null, MqttSslProtocols.None);
                client.MqttMsgPublishReceived += (_, e) =>
                    _incoming.Enqueue((e.Topic, e.Message != null ? Encoding.UTF8.GetString(e.Message) : ""));
                bool will = !string.IsNullOrEmpty(_willTopic);
                byte result = client.Connect(ClientId, null, null, will, MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE, will,
                    _willTopic, _willMessage, true, 20);
                if (result != MqttMsgConnack.CONN_ACCEPTED)
                {
                    LastError = $"broker refused the connection ({result})";
                    return false;
                }
                _client = client;
                _resubscribe = true;
                LastError = null;
                return true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                return false;
            }
        }

        void SubscribeAll()
        {
            string[] topics;
            lock (_subscriptions) topics = _subscriptions.ToArray();
            _resubscribe = false;
            if (topics.Length == 0) return;
            var qos = new byte[topics.Length];
            for (int i = 0; i < qos.Length; i++) qos[i] = MqttMsgBase.QOS_LEVEL_AT_LEAST_ONCE;
            _client.Subscribe(topics, qos);
        }

        /// <summary>JSON helpers (JsonUtility) that never throw.</summary>
        public static bool TryParse<T>(string json, out T value) where T : class
        {
            value = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                value = JsonUtility.FromJson<T>(json);
                return value != null;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
