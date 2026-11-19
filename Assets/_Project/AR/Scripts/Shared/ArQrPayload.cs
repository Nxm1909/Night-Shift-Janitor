using System;
using System.Collections.Generic;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Text carried by the QR boards in the PC game and read by the AR app:
    /// <c>nsj-ar://area?id=phong-hoc-north-b&amp;v=1</c>. Session and server fields are optional and
    /// reserved for the Docker sync (MQTT); the app runs offline when they are missing.
    /// </summary>
    public readonly struct ArQrPayload
    {
        public const string Scheme = "nsj-ar://area";
        public const int Version = 1;

        public readonly string AreaId;
        public readonly string SessionId;
        public readonly string Server;

        public ArQrPayload(string areaId, string sessionId = null, string server = null)
        {
            AreaId = areaId;
            SessionId = sessionId;
            Server = server;
        }

        public bool IsOnline => !string.IsNullOrEmpty(SessionId) && !string.IsNullOrEmpty(Server);

        public override string ToString()
        {
            var text = $"{Scheme}?id={Uri.EscapeDataString(AreaId)}&v={Version}";
            if (!string.IsNullOrEmpty(SessionId)) text += "&s=" + Uri.EscapeDataString(SessionId);
            if (!string.IsNullOrEmpty(Server)) text += "&h=" + Uri.EscapeDataString(Server);
            return text;
        }

        public static bool TryParse(string text, out ArQrPayload payload)
        {
            payload = default;
            if (string.IsNullOrEmpty(text)) return false;
            text = text.Trim();
            if (!text.StartsWith(Scheme + "?", StringComparison.OrdinalIgnoreCase)) return false;
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in text.Substring(Scheme.Length + 1).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                fields[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            if (!fields.TryGetValue("id", out var id) || string.IsNullOrWhiteSpace(id)) return false;
            fields.TryGetValue("s", out var session);
            fields.TryGetValue("h", out var server);
            payload = new ArQrPayload(id, session, server);
            return true;
        }
    }
}
