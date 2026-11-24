using System;
using System.Diagnostics;
using System.Net.Sockets;
using NightShiftJanitor.AR.Sync;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>Docker sync (MQTT): message format, and a round trip through the broker when Docker is running.</summary>
    public sealed class ArSyncTests
    {
        const string Broker = "127.0.0.1";

        [Test]
        public void OnlineQrCodeCarriesSessionAndServer()
        {
            var text = new ArQrPayload("sanh-giua", "K7P2QX", "192.168.1.20:1883").ToString();
            Assert.That(ArQrPayload.TryParse(text, out var payload), Is.True);
            Assert.That(payload.IsOnline, Is.True);
            Assert.That(payload.SessionId, Is.EqualTo("K7P2QX"));
            Assert.That(ArSyncTopics.TrySplitServer(payload.Server, out var host, out int port), Is.True);
            Assert.That((host, port), Is.EqualTo(("192.168.1.20", 1883)));
            Assert.That(ArSyncTopics.TrySplitServer("10.0.0.5", out host, out port) && host == "10.0.0.5" && port == 1883, Is.True);
            Assert.That(ArQrPayload.TryParse(new ArQrPayload("sanh-giua").ToString(), out payload) && !payload.IsOnline, Is.True);
        }

        [Test]
        public void MessagesSurviveJson()
        {
            var state = new ArSyncState { day = 3, open = false, hidden = new[] { "a", "s:Assets/Scenes/MainScene.unity/3:TrashItems/0:Can" } };
            Assert.That(ArSyncLink.TryParse(JsonUtility.ToJson(state), out ArSyncState back), Is.True);
            Assert.That(back.day, Is.EqualTo(3));
            Assert.That(back.open, Is.False);
            Assert.That(back.hidden, Is.EqualTo(state.hidden));
            Assert.That(ArSyncLink.TryParse("not json", out ArSyncState _), Is.False);
            Assert.That(ArSyncLink.TryParse("", out ArSyncClean _), Is.False);
            string id = ArSyncTopics.NewSessionId();
            Assert.That(id, Has.Length.EqualTo(6).And.Match("^[A-Z2-9]+$"));
            Assert.That(ArSyncTopics.DeviceId(), Does.Match("^[A-Za-z0-9]+-[0-9a-f]{4}$"));
        }

        [Test]
        public void PhoneAndPcExchangeTrashThroughTheBroker()
        {
            if (!BrokerRunning()) Assert.Ignore("Docker broker not running on 127.0.0.1:1883 (docker compose up -d in Docker/).");

            string session = "test-" + ArSyncTopics.NewSessionId();   // the API does not store test-* sessions
            var pc = new ArSyncLink(Broker, ArSyncTopics.DefaultPort, "nsj-test-pc-" + session);
            ArPhoneSync phone = null;
            try
            {
                string cleaned = null;
                pc.MessageReceived += (topic, json) =>
                {
                    if (topic == ArSyncTopics.Clean(session) && ArSyncLink.TryParse(json, out ArSyncClean clean)) cleaned = clean.trash + "|" + clean.via;
                };
                pc.Subscribe(ArSyncTopics.Clean(session));
                pc.Start();
                Assert.That(Wait(() => pc.Connected, pc.Pump), Is.True, "PC connects: " + pc.LastError);
                pc.Publish(ArSyncTopics.State(session), JsonUtility.ToJson(new ArSyncState { day = 2, hidden = new[] { "picked-on-pc" } }), retain: true);

                // The phone joins later: the retained state reaches it at once.
                phone = new ArPhoneSync(session, "sanh-giua", Broker, ArSyncTopics.DefaultPort, "Test-0000");
                Assert.That(Wait(() => phone.HasState, phone.Pump), Is.True, "phone receives the state: " + phone.LastError);
                Assert.That(phone.Hidden, Is.EquivalentTo(new[] { "picked-on-pc" }));

                phone.ReportCleaned(new ArTrashPoint { id = "cleaned-on-phone" }, byGesture: true);
                Assert.That(Wait(() => cleaned != null, () => { pc.Pump(); phone.Pump(); }), Is.True, "PC receives the clean");
                Assert.That(cleaned, Is.EqualTo("cleaned-on-phone|gesture"));

                bool ended = false;
                phone.ShiftEnded += () => ended = true;
                pc.Publish(ArSyncTopics.State(session), JsonUtility.ToJson(new ArSyncState { day = 2, open = false }), retain: true);
                Assert.That(Wait(() => ended, phone.Pump), Is.True, "phone hears the end of the shift");
            }
            finally
            {
                phone?.Dispose();
                // leave no retained test data on the broker
                pc.Publish(ArSyncTopics.State(session), "", retain: true);
                pc.Publish(ArSyncTopics.Phone(session, "Test-0000"), "", retain: true);
                pc.Close(1000);
            }
        }

        static bool BrokerRunning()
        {
            try
            {
                using var client = new TcpClient();
                var attempt = client.BeginConnect(Broker, ArSyncTopics.DefaultPort, null, null);
                return attempt.AsyncWaitHandle.WaitOne(500) && client.Connected;
            }
            catch (Exception)
            {
                return false;
            }
        }

        static bool Wait(Func<bool> condition, Action pump, int milliseconds = 8000)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                pump();
                if (condition()) return true;
                System.Threading.Thread.Sleep(20);
            }
            return false;
        }
    }
}
