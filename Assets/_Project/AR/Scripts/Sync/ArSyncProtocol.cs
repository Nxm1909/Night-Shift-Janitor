using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace NightShiftJanitor.AR.Sync
{
    /// <summary>
    /// MQTT topics and JSON messages shared by the PC game (ArSyncHost) and the phone (ArPhoneSync), through the Docker
    /// broker (Docker/docker-compose.yml). Everything for one shift lives under <c>nsj/s/&lt;session id&gt;/</c>.
    /// </summary>
    public static class ArSyncTopics
    {
        public const int DefaultPort = 1883;

        public static string Root(string session) => $"nsj/s/{session}/";
        /// <summary>Retained, PC: <see cref="ArSyncState"/>.</summary>
        public static string State(string session) => Root(session) + "state";
        /// <summary>Phone: <see cref="ArSyncClean"/>.</summary>
        public static string Clean(string session) => Root(session) + "clean";
        /// <summary>PC: <see cref="ArSyncPcEvent"/>.</summary>
        public static string Pc(string session) => Root(session) + "pc";
        /// <summary>Phone: the minigame was finished, <see cref="ArSyncDone"/>.</summary>
        public static string Done(string session) => Root(session) + "done";
        /// <summary>PC: answer to <see cref="Done"/>, <see cref="ArSyncReward"/>.</summary>
        public static string Reward(string session) => Root(session) + "reward";
        /// <summary>Retained, phone: <see cref="ArSyncPresence"/> (last will: offline).</summary>
        public static string Phone(string session, string device) => Root(session) + "phone/" + device;

        /// <summary>A short id that is safe in a topic and readable on the dashboard.</summary>
        public static string NewSessionId(System.Random random = null)
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            random ??= new System.Random();
            var id = new StringBuilder(6);
            for (int i = 0; i < 6; i++) id.Append(alphabet[random.Next(alphabet.Length)]);
            return id.ToString();
        }

        /// <summary>Topic-safe name of this device: model plus a short hash of its id.</summary>
        public static string DeviceId()
        {
            string model = new string((SystemInfo.deviceModel ?? "device").Where(char.IsLetterOrDigit).Take(16).ToArray());
            uint hash = 2166136261;
            foreach (char c in SystemInfo.deviceUniqueIdentifier ?? "") hash = (hash ^ c) * 16777619;
            return $"{(model.Length > 0 ? model : "device")}-{hash & 0xffff:x4}";
        }

        /// <summary>"host:port" -> (host, port).</summary>
        public static bool TrySplitServer(string server, out string host, out int port)
        {
            host = null;
            port = DefaultPort;
            if (string.IsNullOrWhiteSpace(server)) return false;
            server = server.Trim();
            int colon = server.LastIndexOf(':');
            if (colon > 0 && int.TryParse(server.Substring(colon + 1), out int p) && p > 0 && p < 65536)
            {
                host = server.Substring(0, colon);
                port = p;
            }
            else host = server;
            return host.Length > 0;
        }

        /// <summary>
        /// This PC's IPv4 address on the local network (the phone connects to it). Prefers a Wi-Fi or Ethernet adapter
        /// with a private address (192.168.x, 10.x, 172.16-31.x) and a gateway; skips virtual adapters and VPNs
        /// (Hyper-V, WSL, Docker, VirtualBox, VMware, Radmin, Tailscale, ZeroTier, Hamachi...). Null when none is found.
        /// </summary>
        public static string LocalIPv4()
        {
            string[] skipNames =
            {
                "virtual", "vethernet", "wsl", "docker", "vmware", "vbox", "hyper-v", "loopback", "bluetooth",
                "vpn", "radmin", "tailscale", "zerotier", "hamachi", "wireguard", "openvpn", "tap-", "tunnel", "npcap",
            };
            string best = null;
            int bestScore = int.MinValue;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    string label = (nic.Name + " " + nic.Description).ToLowerInvariant();
                    if (skipNames.Any(label.Contains)) continue;
                    var properties = nic.GetIPProperties();
                    bool hasGateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                                          !g.Address.Equals(IPAddress.Any));
                    bool physical = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                    nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                                    nic.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet;
                    foreach (var unicast in properties.UnicastAddresses)
                    {
                        var address = unicast.Address;
                        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) continue;
                        byte[] b = address.GetAddressBytes();
                        if (b[0] == 169 && b[1] == 254) continue;   // no DHCP lease
                        bool lan = b[0] == 192 && b[1] == 168 || b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31;
                        int score = (lan ? 4 : 0) + (hasGateway ? 2 : 0) + (physical ? 1 : 0);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = address.ToString();
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AR Sync] Could not list network interfaces: {e.Message}");
            }
            return best;
        }
    }

    /// <summary>Retained by the PC: which trash spots of the catalog are gone (cleaned on either side or not part of today's shift).</summary>
    [Serializable]
    public sealed class ArSyncState
    {
        public int day;
        public bool open = true;
        public string[] hidden = Array.Empty<string>();
    }

    /// <summary>The phone cleaned a trash spot.</summary>
    [Serializable]
    public sealed class ArSyncClean
    {
        public string area;
        public string trash;
        public string via;      // gesture | button
        public string device;
    }

    /// <summary>PC game event: start (day), end, pickup (area, trash).</summary>
    [Serializable]
    public sealed class ArSyncPcEvent
    {
        public string type;
        public int day;
        public string area;
        public string trash;
    }

    /// <summary>The phone finished an area's minigame.</summary>
    [Serializable]
    public sealed class ArSyncDone
    {
        public string area;
        public int cleaned;
        public float seconds;
        public int gesture;
        public int button;
        public string device;
    }

    /// <summary>The PC's answer: whether the in-game money was paid (one reward per day).</summary>
    [Serializable]
    public sealed class ArSyncReward
    {
        public string area;
        public int amount;
        public bool granted;
        public string device;
    }

    /// <summary>Phone presence in a shift (retained; the broker publishes online = false when the phone drops).</summary>
    [Serializable]
    public sealed class ArSyncPresence
    {
        public bool online;
        public string area;
    }
}
