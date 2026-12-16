using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using VoxFloat.Vocabulary;

namespace VoxFloat.Rooms;

/// <summary>One short-lived private room bound only to the interface selected by the host.</summary>
internal sealed class RoomServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly X509Certificate2 _certificate;
    private readonly SslStreamCertificateContext _context;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _accepting;
    private readonly Dictionary<int, (Member User, RoomWire Wire)> _clients = [];
    private readonly object _gate = new();
    private int _nextId;
    private bool _closing;
    internal RoomInvite Invite { get; }

    internal RoomServer(IPAddress address)
    {
        if (!RoomInvite.IsPrivate(address)) throw new InvalidDataException("请选择本机的局域网地址。");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=VoxFloat.Room", key, HashAlgorithmName.SHA256);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7));
        // Windows Schannel cannot use an ephemeral CNG private key (SEC_E_NO_CREDENTIALS).
        // Import into the current user's key container without PersistKeySet. Never install a trust root.
        var pfx = generated.Export(X509ContentType.Pkcs12);
        try { _certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
        try
        {
            _context = SslStreamCertificateContext.Create(_certificate, null, offline: true);
            _listener = new TcpListener(address, 0) { ExclusiveAddressUse = true };
            _listener.Start(8);
            Invite = new((IPEndPoint)_listener.LocalEndpoint, _certificate.GetCertHash(HashAlgorithmName.SHA256));
            _accepting = AcceptLoop();
        }
        catch { _certificate.Dispose(); throw; }
    }

    private async Task AcceptLoop()
    {
        List<Task> connections = [];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var tcp = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                connections.RemoveAll(t => t.IsCompletedSuccessfully);
                if (connections.Count >= 12 || tcp.Client.RemoteEndPoint is not IPEndPoint remote ||
                    !RoomInvite.IsPrivate(remote.Address)) { tcp.Dispose(); continue; }
                connections.Add(Serve(tcp));
            }
        }
        catch (Exception e) when (RoomWire.IsNetworkError(e)) { }
        finally
        {
            await Task.WhenAll(connections).ConfigureAwait(false);
        }
    }

    private async Task Serve(TcpClient tcp)
    {
        int id = 0;
        try
        {
            using var join = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            join.CancelAfter(5500);
            await using var wire = await RoomWire.Accept(tcp, _context, join.Token).ConfigureAwait(false);
            var hello = await wire.Read(join.Token).ConfigureAwait(false);
            if (hello.Kind != "join" || !WordPack.Plain(hello.Name, 16)) return;
            lock (_gate)
            {
                if (_closing || !Invite.Matches(hello.Ticket)) { wire.Close("invalid"); return; }
                if (_clients.Count >= RoomMessage.Capacity) { wire.Close("full"); return; }
                if (_clients.Values.Any(p => p.User.Name.Equals(hello.Name, StringComparison.OrdinalIgnoreCase)))
                { wire.Close("duplicate"); return; }
                id = ++_nextId;
                _clients.Add(id, (new(id, hello.Name!), wire));
                Announce();
            }
            var gate = new RevisionGate();
            var window = Stopwatch.StartNew();
            int count = 0;
            while (!_stop.IsCancellationRequested)
            {
                var message = await wire.Read(_stop.Token).ConfigureAwait(false);
                if (window.Elapsed >= TimeSpan.FromSeconds(1)) { count = 0; window.Restart(); }
                if (++count > 24) break;
                if (message.Kind == "ping") continue;
                RoomMessage send;
                if (message.Kind == "clear")
                {
                    gate.Clear();
                    send = new("clear", id);
                }
                else if (message.Kind == "caption" && message.Caption is { } caption && caption.Valid())
                {
                    if (!gate.Accept(caption)) continue;
                    send = new("caption", id, Caption: caption);
                }
                else break;
                lock (_gate)
                {
                    if (!_clients.ContainsKey(id) || _closing) return;
                    // Sender and roster are assigned by the host. No loopback and no backlog for late joiners.
                    foreach (var (peer, client) in _clients)
                        if (peer != id) client.Wire.Send(send);
                }
            }
        }
        catch (Exception e) when (RoomWire.IsNetworkError(e)) { }
        finally
        {
            tcp.Dispose();
            lock (_gate)
            {
                if (_clients.Remove(id) && !_closing)
                {
                    // The host's local connection can finish before DisposeAsync takes the lock.
                    // A roster without member 1 would make guests reconnect instead of leaving.
                    if (id == 1) CloseRoom();
                    else Announce();
                }
            }
        }
    }

    private void Announce()
    {
        var roster = _clients.Values.Select(c => c.User).OrderBy(m => m.Id).ToArray();
        foreach (var (id, client) in _clients) client.Wire.Send(new("roster", id, roster));
    }

    internal void Remove(int id)
    {
        lock (_gate)
        {
            if (id == 1 || !_clients.Remove(id, out var client)) return;
            Invite.Rotate();
            client.Wire.Close("removed");
            Announce();
        }
    }

    // Called under _gate for both shutdown orders.
    private void CloseRoom()
    {
        if (_closing) return;
        _closing = true;
        foreach (var c in _clients.Values) c.Wire.Close("closed");
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate) CloseRoom();
        _stop.Cancel();
        _listener.Stop();
        try { await _accepting.ConfigureAwait(false); }
        finally
        {
            _stop.Dispose();
            _certificate.Dispose();
        }
    }
}
