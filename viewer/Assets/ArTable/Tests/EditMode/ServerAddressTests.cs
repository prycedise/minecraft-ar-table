using ArTable.Core.Net;
using NUnit.Framework;

namespace ArTable.Tests
{
    public class ServerAddressTests
    {
        [TestCase("192.168.1.20", "ws://192.168.1.20:8765")]
        [TestCase("  192.168.1.20  ", "ws://192.168.1.20:8765")]
        [TestCase("192.168.1.20:9000", "ws://192.168.1.20:9000")]
        [TestCase("mypc.local", "ws://mypc.local:8765")]
        [TestCase("ws://localhost:8765", "ws://localhost:8765")]
        [TestCase("ws://localhost", "ws://localhost:8765")]
        [TestCase("wss://example.org/table", "wss://example.org:8765/table")]
        [TestCase("[::1]", "ws://[::1]:8765")]
        [TestCase("[::1]:9000", "ws://[::1]:9000")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void Normalise(string input, string expected)
        {
            Assert.AreEqual(expected, ServerAddress.Normalise(input));
        }

        [TestCase("ws://192.168.1.20:8765", "192.168.1.20")]
        [TestCase("ws://192.168.1.20:9000", "192.168.1.20:9000")]
        [TestCase("ws://mypc.local:8765/table", "mypc.local/table")]
        [TestCase("wss://example.org:8765", "wss://example.org")]
        [TestCase("ws://[::1]:8765", "[::1]")]
        [TestCase("ws://localhost:87650", "localhost:87650")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void Shorten(string url, string expected)
        {
            Assert.AreEqual(expected, ServerAddress.Shorten(url));
        }

        [TestCase("192.168.1.20")]
        [TestCase("mypc.local:9000/table")]
        [TestCase("wss://example.org")]
        public void ShortenUndoesNormalise(string typed)
        {
            Assert.AreEqual(typed, ServerAddress.Shorten(ServerAddress.Normalise(typed)));
        }
    }
}
