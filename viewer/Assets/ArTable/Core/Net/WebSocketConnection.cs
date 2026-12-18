using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ArTable.Core.Net
{
    public enum ConnectionState
    {
        Disconnected,
        Connecting,
        Open,
        Closed,
        Failed,
    }

    /// <summary>
    /// Text-frame WebSocket client. Receiving runs on a background task and queues frames in
    /// <see cref="Incoming"/>; the owner drains the queue on its own thread. Sends are serialised.
    /// One instance per connection attempt.
    /// </summary>
    public sealed class WebSocketConnection : IDisposable
    {
        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private volatile ConnectionState _state = ConnectionState.Disconnected;

        public ConcurrentQueue<string> Incoming { get; } = new ConcurrentQueue<string>();
        public ConnectionState State => _state;
        public string Error { get; private set; }
        public Uri Uri { get; }

        public WebSocketConnection(Uri uri)
        {
            Uri = uri;
        }

        /// <summary>Connects, sends <paramref name="firstMessage"/> and starts receiving. Never throws; check <see cref="State"/>.</summary>
        public async Task ConnectAsync(string firstMessage, TimeSpan timeout)
        {
            _state = ConnectionState.Connecting;
            try
            {
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
                {
                    connectCts.CancelAfter(timeout);
                    await _socket.ConnectAsync(Uri, connectCts.Token).ConfigureAwait(false);
                }
                _state = ConnectionState.Open;
                await SendAsync(firstMessage).ConfigureAwait(false);
                _ = Task.Run(ReceiveLoop);
            }
            catch (Exception e)
            {
                Fail(e is OperationCanceledException ? "connection timed out" : e.Message);
            }
        }

        public async Task SendAsync(string text)
        {
            if (_state != ConnectionState.Open) return;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            await _sendLock.WaitAsync(_cts.Token).ConfigureAwait(false);
            try
            {
                await _socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, _cts.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Fail(e.Message);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private async Task ReceiveLoop()
        {
            var buffer = new byte[64 * 1024];
            var message = new MemoryStream();
            try
            {
                while (!_cts.IsCancellationRequested && _socket.State == WebSocketState.Open)
                {
                    WebSocketReceiveResult result =
                        await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _cts.Token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        Error = $"server closed the connection ({(int?)result.CloseStatus} {result.CloseStatusDescription})";
                        _state = ConnectionState.Closed;
                        return;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (result.EndOfMessage)
                    {
                        if (result.MessageType == WebSocketMessageType.Text)
                            Incoming.Enqueue(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                        message.SetLength(0);
                    }
                }
                if (_state == ConnectionState.Open) _state = ConnectionState.Closed;
            }
            catch (Exception e)
            {
                if (_state == ConnectionState.Open) Fail(e.Message); // not when we closed it ourselves
            }
        }

        private void Fail(string error)
        {
            Error = error;
            _state = ConnectionState.Failed;
        }

        /// <summary>Closes the connection. Returns at once; the close handshake finishes in the background (1 s at most).</summary>
        public void Dispose()
        {
            bool wasOpen = _state == ConnectionState.Open && _socket.State == WebSocketState.Open;
            _state = ConnectionState.Closed;
            Task.Run(async () =>
            {
                try
                {
                    // Close before cancelling: cancelling a pending ReceiveAsync aborts the socket,
                    // after which no close frame can be sent.
                    if (wasOpen)
                    {
                        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
                            await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "viewer closed", timeout.Token)
                                .ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                    // best effort
                }
                finally
                {
                    _cts.Cancel();
                    _socket.Dispose();
                    _cts.Dispose();
                }
            });
        }
    }
}
