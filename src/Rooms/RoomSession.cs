using System.Net;
using VoxFloat.Vocabulary;

namespace VoxFloat.Rooms;

internal sealed class RoomRejected(string reason) : Exception(reason switch
{
    "invalid" => "邀请已失效，请向房主获取新邀请。",
    "duplicate" => "昵称已被使用，请换一个昵称。",
    "full" => "房间已满，最多允许 4 人同时在线。",
    _ => "无法加入，请确认双方使用相同版本。"
})
{
    internal string Reason { get; } = reason;
}

internal sealed class RoomSession : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly RoomInvite _invite;
    private readonly RoomServer? _host;
    private readonly string _name;
    private Task? _reading;
    private volatile RoomWire? _wire;
    internal bool IsHost => _host != null;
    internal string? Invitation => _host?.Invite.Encode();
    internal RoomMessage Roster { get; private set; }
    internal bool Connected => _wire != null && !_stop.IsCancellationRequested;

    private RoomSession(RoomServer? host, RoomInvite invite, string name, RoomWire wire, RoomMessage roster)
        => (_host, _invite, _name, _wire, Roster) = (host, invite, name, wire, roster);

    public static async Task<RoomSession> Open(string name, IPAddress? hostAddress, string inviteCode, CancellationToken stop)
    {
        if (!WordPack.Plain(name, 16)) throw new InvalidDataException("请输入 1–16 个字符的昵称。");
        RoomServer? host = null;
        try
        {
            if (hostAddress != null) host = new RoomServer(hostAddress);
            var invite = host?.Invite ?? RoomInvite.Decode(inviteCode);
            var (wire, roster) = await Join(invite, name, stop).ConfigureAwait(false);
            return new(host, invite, name, wire, roster);
        }
        catch
        {
            if (host != null) await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<(RoomWire, RoomMessage)> Join(RoomInvite invite, string name, CancellationToken stop)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(6500);
        var wire = await RoomWire.Connect(invite, timeout.Token).ConfigureAwait(false);
        try
        {
            wire.Send(new("join", Name: name, Ticket: invite.Ticket));
            var first = await wire.Read(timeout.Token).ConfigureAwait(false);
            if (first.Kind != "roster" || !first.ValidRoster() ||
                !first.People!.Any(p => p.Id == first.Sender && p.Name == name)) throw new RoomRejected(first.Kind);
            return (wire, first);
        }
        catch { await wire.DisposeAsync().ConfigureAwait(false); throw; }
    }

    public void Start(Action<RoomMessage> onEvent)
    {
        if (_reading != null) throw new InvalidOperationException("Already reading this session");
        onEvent(Roster);
        _reading = Task.Run(() => ReceiveLoop(onEvent));
    }

    internal bool Send(RoomCaption caption, int? expectedMember = null)
    {
        // A reconnect can finish while the UI still has a queued "reconnecting"
        // notification. Never let old consent cross to the new connection.
        var wire = _wire;
        return wire != null && (expectedMember == null || expectedMember == Roster.Sender)
            && caption.Valid() && wire.Send(new("caption", Caption: caption));
    }
    internal void Clear() => _wire?.Send(new("clear"));
    internal void Remove(int id) => _host?.Remove(id);
    internal void Interrupt() => _wire?.Abort();

    private async Task ReceiveLoop(Action<RoomMessage> onEvent)
    {
        while (!_stop.IsCancellationRequested && _wire is { } wire)
        {
            string? reason = null;
            try
            {
                var rate = Stopwatch.StartNew();
                int frames = 0;
                while (true)
                {
                    var packet = await wire.Read(_stop.Token).ConfigureAwait(false);
                    if (rate.ElapsedMilliseconds >= 1000) { rate.Restart(); frames = 0; }
                    if (++frames > 100) throw new InvalidDataException();
                    if (packet.Kind == "ping") continue;
                    if (packet.Kind is "closed" or "removed") { reason = packet.Kind; break; }
                    if (packet.Kind == "roster")
                    {
                        if (packet.Sender != Roster.Sender || !packet.ValidRoster()) throw new InvalidDataException();
                        Roster = packet;
                    }
                    else if (packet.Sender == Roster.Sender || !Roster.People!.Any(p => p.Id == packet.Sender)
                        || !(packet.Kind == "clear" || packet.Kind == "caption" && packet.Caption?.Valid() == true))
                        throw new InvalidDataException();
                    onEvent(packet);
                }
            }
            catch (Exception e) when (RoomWire.IsNetworkError(e)) { }
            finally
            {
                _wire = null;
                await wire.DisposeAsync().ConfigureAwait(false);
            }
            if (_stop.IsCancellationRequested) return;
            if (reason == null && _host == null)
            {
                onEvent(new("reconnecting"));
                // Rebuild the roster on rejoin. A network interruption never queues audio or replays old captions.
                foreach (int delay in new[] { 400, 1000, 2500, 4500, 7500 })
                {
                    try
                    {
                        await Task.Delay(delay, _stop.Token).ConfigureAwait(false);
                        var (connection, roster) = await Join(_invite, _name, _stop.Token).ConfigureAwait(false);
                        Roster = roster;
                        _wire = connection;
                        onEvent(roster);
                        break;
                    }
                    catch (RoomRejected e) when (e.Reason is "duplicate" or "full") { }
                    catch (RoomRejected) { reason = "invalid"; break; }
                    catch (Exception e) when (RoomWire.IsNetworkError(e))
                    {
                        if (_stop.IsCancellationRequested) return;
                    }
                }
                if (_wire != null) continue;
            }
            if (!_stop.IsCancellationRequested) onEvent(new(reason ?? "lost"));
            return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_host != null) await _host.DisposeAsync().ConfigureAwait(false);
        if (_reading != null) await _reading.ConfigureAwait(false);
        if (_wire != null) await _wire.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
