using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace VoxFloat.Streaming;

/// <summary>Local, read-only browser source. The page receives transparent image frames only.</summary>
internal sealed class ObsServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Channel<byte[]>> _viewers = [];
    private readonly Action _demandChanged;
    private readonly Task _accepting;
    private readonly string _host, _path;
    private readonly byte[] _page;
    private byte[]? _latest;
    private int _disposed;

    internal string Url { get; }
    internal int Viewers { get { lock (_viewers) return _viewers.Count; } }

    internal ObsServer(int port, string key, Action demandChanged)
    {
        if (key.Length != 32 || !key.All(char.IsAsciiHexDigitLower)) throw new ArgumentException(nameof(key));
        using var page = typeof(ObsServer).Assembly.GetManifestResourceStream("VoxFloat.Streaming.ObsPage.html")
            ?? throw new InvalidOperationException("缺少 OBS 浏览器源页面。");
        using var content = new StreamReader(page);
        _page = Encoding.UTF8.GetBytes(content.ReadToEnd());
        _demandChanged = demandChanged;
        _listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        _listener.Start(12);
        var endpoint = (IPEndPoint)_listener.LocalEndpoint;
        _host = endpoint.Port == 80 ? "127.0.0.1" : endpoint.ToString();
        _path = "/frames/" + key;
        // The fragment never accompanies the page request or appears in a referrer.
        Url = $"http://{_host}/#{key}";
        _accepting = Accept();
    }

    internal void Publish(byte[] png)
    {
        lock (_viewers)
        {
            if (_stop.IsCancellationRequested) return;
            _latest = png.Length == 0 ? null : png;
            foreach (var queue in _viewers) queue.Writer.TryWrite(png);
        }
    }

    internal void Clear() => Publish([]);

    private async Task Accept()
    {
        List<Task> connections = [];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                connections.RemoveAll(c => c.IsCompleted);
                if (connections.Count >= 12) client.Dispose();
                else connections.Add(Serve(client));
            }
        }
        catch (Exception ex) when (_stop.IsCancellationRequested && ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally { await Task.WhenAll(connections).ConfigureAwait(false); }
    }

    private async Task Serve(TcpClient client)
    {
        using var connection = client;
        try
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(3500);
            var token = timeout.Token;
            byte[] request = new byte[8192];
            int length = 0;
            while (length < request.Length)
            {
                int count = await stream.ReadAsync(request.AsMemory(length), token).ConfigureAwait(false);
                if (count == 0) return;
                length += count;
                if (request.AsSpan(0, length).EndsWith("\r\n\r\n"u8)) break;
            }
            if (!request.AsSpan(0, length).EndsWith("\r\n\r\n"u8)) return;
            string[] lines = Encoding.ASCII.GetString(request, 0, length).Split("\r\n");
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length - 2; ++i)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0 || !headers.TryAdd(lines[i][..colon], lines[i][(colon + 1)..].Trim())) return;
            }
            string Header(string name) => headers.GetValueOrDefault(name, "");
            async Task Respond(string message) => await stream.WriteAsync(Encoding.ASCII.GetBytes(message), token).ConfigureAwait(false);
            if (Header("Host") == _host && lines[0] == "GET / HTTP/1.1")
            {
                await Respond("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n" +
                    $"Content-Length: {_page.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
                    "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
                    $"connect-src ws://{_host}; frame-ancestors 'none'; base-uri 'none'\r\nConnection: close\r\n\r\n").ConfigureAwait(false);
                await stream.WriteAsync(_page, token).ConfigureAwait(false);
                return;
            }

            string nonce = Header("Sec-WebSocket-Key");
            if (Header("Host") != _host || Header("Origin") != $"http://{_host}" || lines[0] != $"GET {_path} HTTP/1.1" ||
                !Header("Upgrade").Equals("websocket", StringComparison.OrdinalIgnoreCase) ||
                !Header("Connection").Split(',').Any(t => t.Trim().Equals("upgrade", StringComparison.OrdinalIgnoreCase)) ||
                Header("Sec-WebSocket-Version") != "13" || nonce.Length != 24 ||
                !Convert.TryFromBase64String(nonce, new byte[16], out int bytes) || bytes != 16)
            {
                await Respond("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n").ConfigureAwait(false);
                return;
            }
            // Required by the RFC 6455 opening handshake.
            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(nonce + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await Respond("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                $"Sec-WebSocket-Accept: {accept}\r\n\r\n").ConfigureAwait(false);
            timeout.CancelAfter(Timeout.Infinite);
            using var socket = WebSocket.CreateFromStream(stream, true, null, Timeout.InfiniteTimeSpan);
            await StreamFrames(socket).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or WebSocketException or IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task StreamFrames(WebSocket socket)
    {
        // One slot per source. An OBS scene that is behind skips obsolete frames.
        var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1)
        {
            SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest
        });
        using var end = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        lock (_viewers)
        {
            if (end.IsCancellationRequested || _viewers.Count >= 8) return;
            _viewers.Add(queue);
            if (_latest != null) queue.Writer.TryWrite(_latest);
        }
        async Task WatchClient()
        {
            // There are no client commands. Any message or close ends the subscription.
            try { await socket.ReceiveAsync(new byte[1].AsMemory(), end.Token).ConfigureAwait(false); }
            finally { end.Cancel(); }
        }

        var reading = WatchClient();
        try
        {
            _demandChanged();
            while (!end.IsCancellationRequested)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(end.Token);
                deadline.CancelAfter(2000);
                var type = WebSocketMessageType.Binary;
                byte[] frame;
                try { frame = await queue.Reader.ReadAsync(deadline.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!end.IsCancellationRequested)
                {
                    // Keep an idle caption visible, while a stalled server can be detected by the page.
                    type = WebSocketMessageType.Text;
                    frame = "alive"u8.ToArray();
                }
                end.CancelAfter(3000);
                await socket.SendAsync(frame.AsMemory(), type, true, end.Token).ConfigureAwait(false);
                end.CancelAfter(Timeout.Infinite);
            }
        }
        finally
        {
            lock (_viewers)
            {
                _viewers.Remove(queue);
                if (_viewers.Count == 0) _latest = null;
            }
            end.Cancel();
            _demandChanged();
            await reading.ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        _listener.Stop();
        try { await _accepting.ConfigureAwait(false); }
        finally
        {
            lock (_viewers) _latest = null;
            _stop.Dispose();
        }
    }
}
