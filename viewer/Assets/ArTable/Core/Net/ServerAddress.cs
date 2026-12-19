namespace ArTable.Core.Net
{
    /// <summary>Turns what a user types for the server into a WebSocket URL.</summary>
    public static class ServerAddress
    {
        public const int DefaultPort = 8765;

        /// <summary>
        /// Accepts "192.168.1.20", "192.168.1.20:9000", "mypc.local" or a full ws:// / wss:// URL.
        /// Adds ws:// when no scheme is given and the default port when none is given. Empty input gives "".
        /// </summary>
        public static string Normalise(string input)
        {
            string url = (input ?? "").Trim();
            if (url.Length == 0) return url;
            if (!url.StartsWith("ws://") && !url.StartsWith("wss://")) url = "ws://" + url;

            int hostStart = url.IndexOf("//") + 2;
            int pathStart = url.IndexOf('/', hostStart);
            string host = pathStart < 0 ? url.Substring(hostStart) : url.Substring(hostStart, pathStart - hostStart);
            bool hasPort = host.StartsWith("[") ? host.Contains("]:") : host.Contains(":");
            if (!hasPort)
                url = url.Substring(0, hostStart) + host + ":" + DefaultPort + (pathStart < 0 ? "" : url.Substring(pathStart));
            return url;
        }

        /// <summary>
        /// The reverse, for editing: what the user would type to get this URL. Drops "ws://" and the
        /// default port, so "ws://192.168.1.20:8765" gives "192.168.1.20". Keeps wss://, other ports and paths.
        /// </summary>
        public static string Shorten(string url)
        {
            string s = (url ?? "").Trim();
            if (s.StartsWith("ws://")) s = s.Substring(5);
            string port = ":" + DefaultPort;
            int hostStart = s.StartsWith("wss://") ? 6 : 0;
            int pathStart = s.IndexOf('/', hostStart);
            int hostEnd = pathStart < 0 ? s.Length : pathStart;
            if (hostEnd - hostStart > port.Length && string.CompareOrdinal(s, hostEnd - port.Length, port, 0, port.Length) == 0)
                s = s.Remove(hostEnd - port.Length, port.Length);
            return s;
        }
    }
}
