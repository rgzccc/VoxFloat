using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace VoxFloat.Rooms;

/// <summary>Length-delimited UTF-8 over an authenticated TLS stream. One reader and one bounded writer per socket.</summary>
internal sealed class RoomWire : IAsyncDisposable
{
    private const int MaxBytes = 12 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 9, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly Channel<RoomMessage> _outbox = Channel.CreateBounded<RoomMessage>(new BoundedChannelOptions(32)
    {
        SingleReader = true, AllowSynchronousContinuations = false
    });
    private readonly TcpClient _client;
    private readonly SslStream _ssl;
    private readonly CancellationTokenSource _end = new();
    private readonly Task _writing;

    private RoomWire(TcpClient client, SslStream ssl)
    {
        _client = client;
        _ssl = ssl;
        _writing = WriteLoop();
    }

    internal static bool IsNetworkError(Exception e) => e is IOException or SocketException or OperationCanceledException
        or AuthenticationException or ObjectDisposedException or InvalidDataException or JsonException;

    internal static async Task<RoomWire> Accept(TcpClient client, SslStreamCertificateContext context, CancellationToken stop)
    {
        client.NoDelay = true;
        var ssl = new SslStream(client.GetStream());
        try
        {
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificateContext = context, AllowRenegotiation = false, AllowTlsResume = false
            }, stop).ConfigureAwait(false);
            return new(client, ssl);
        }
        catch { ssl.Dispose(); throw; }
    }

    internal static async Task<RoomWire> Connect(RoomInvite invite, CancellationToken stop)
    {
        var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        SslStream? ssl = null;
        try
        {
            await tcp.ConnectAsync(invite.Endpoint, stop).ConfigureAwait(false);
            ssl = new SslStream(tcp.GetStream());
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "VoxFloat.Room", AllowRenegotiation = false, AllowTlsResume = false,
                RemoteCertificateValidationCallback = (_, cert, _, _) => invite.Validate(cert)
            }, stop).ConfigureAwait(false);
            return new(tcp, ssl);
        }
        catch
        {
            ssl?.Dispose();
            tcp.Dispose();
            throw;
        }
    }

    internal bool Send(RoomMessage message)
    {
        if (_outbox.Writer.TryWrite(message)) return true;
        // A stalled peer cannot consume unbounded memory or block the room.
        Abort();
        return false;
    }

    internal async Task<RoomMessage> Read(CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop, _end.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        byte[] header = new byte[4];
        await _ssl.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < 2 or > MaxBytes) throw new InvalidDataException();
        byte[] payload = new byte[length];
        await _ssl.ReadExactlyAsync(payload, timeout.Token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<RoomMessage>(payload, Json) ?? throw new InvalidDataException();
    }

    private async Task WriteLoop()
    {
        try
        {
            byte[] header = new byte[4];
            while (!_end.IsCancellationRequested)
            {
                RoomMessage? item;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
                deadline.CancelAfter(4000);
                try
                {
                    if (!await _outbox.Reader.WaitToReadAsync(deadline.Token).ConfigureAwait(false)) break;
                    if (!_outbox.Reader.TryRead(out item)) continue;
                }
                catch (OperationCanceledException) when (!_end.IsCancellationRequested) { item = new("ping"); }
                var bytes = JsonSerializer.SerializeToUtf8Bytes(item, Json);
                if (bytes.Length > MaxBytes) throw new InvalidDataException();
                BinaryPrimitives.WriteInt32BigEndian(header, bytes.Length);
                using var write = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
                write.CancelAfter(5000);
                await _ssl.WriteAsync(header, write.Token).ConfigureAwait(false);
                await _ssl.WriteAsync(bytes, write.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (IsNetworkError(e)) { }
        finally { Abort(); }
    }

    internal void Close(string reason)
    {
        Send(new(reason));
        _outbox.Writer.TryComplete();
    }

    internal void Abort()
    {
        _outbox.Writer.TryComplete();
        try { _end.Cancel(); }
        catch (ObjectDisposedException) { }
        _client.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        _outbox.Writer.TryComplete();
        if (!_writing.IsCompleted)
        {
            try { await _writing.WaitAsync(TimeSpan.FromMilliseconds(600)).ConfigureAwait(false); }
            catch (TimeoutException) { Abort(); }
        }
        await _writing.ConfigureAwait(false);
        _ssl.Dispose();
        _end.Dispose();
    }
}
