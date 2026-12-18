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
        private Task _receiveTask = Task.CompletedTask;
        private int _closed; // 0 or 1, set once by Close

        /// <summary>How long <see cref="Dispose"/> blocks at most while the close handshake completes.</summary>
        public static readonly TimeSpan DefaultCloseWait = TimeSpan.FromMilliseconds(500);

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
                _receiveTask = Task.Run(ReceiveLoop);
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
                // keep reading after we sent our close (CloseSent) so the server's close reply is consumed
                while (!_cts.IsCancellationRequested &&
                       (_socket.State == WebSocketState.Open || _socket.State == WebSocketState.CloseSent))
                {
                    WebSocketReceiveResult result =
                        await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), _cts.Token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        if (_state == ConnectionState.Open)
                        {
                            Error = $"server closed the connection ({(int?)result.CloseStatus} {result.CloseStatusDescription})";
                            _state = ConnectionState.Closed;
                        }
                        if (_socket.State == WebSocketState.CloseReceived)
                        {
                            // server started the close: answer it so the handshake completes
                            try
                            {
                                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
                                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token)
                                        .ConfigureAwait(false);
                            }
                            catch (Exception)
                            {
                                // best effort
                            }
                        }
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

        /// <summary>Closes the connection, blocking at most <see cref="DefaultCloseWait"/>.</summary>
        public void Dispose() => Close(DefaultCloseWait);

        /// <summary>
        /// Sends a close frame, waits for the server's reply, then releases the socket. Blocks the caller
        /// for at most <paramref name="maxWait"/> (about a millisecond on a local network).
        /// <para>
        /// It must not return before the close frame is out: Unity can reload scripts or end Play mode
        /// right after OnDisable, and a close still pending in the background is lost (the server then
        /// sees an abnormal 1006 disconnect). If the wait runs out, cleanup still finishes in the background.
        /// </para>
        /// </summary>
        public void Close(TimeSpan maxWait)
        {
            if (Interlocked.Exchange(ref _closed, 1) == 1) return;
            bool wasOpen = _state == ConnectionState.Open && _socket.State == WebSocketState.Open;
            _state = ConnectionState.Closed;
            Task closing = CloseAndReleaseAsync(wasOpen);
            try
            {
                closing.Wait(maxWait);
            }
            catch (Exception)
            {
                // CloseAndReleaseAsync handles its own errors
            }
        }

        private async Task CloseAndReleaseAsync(bool wasOpen)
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
                    // let the receive loop read the server's close reply, completing the handshake
                    await Task.WhenAny(_receiveTask, Task.Delay(500)).ConfigureAwait(false);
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
        }
    }
}
