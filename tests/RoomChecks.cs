using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Authentication;
using System.Text.Json;
using VoxFloat;
using VoxFloat.Audio;
using VoxFloat.Rooms;
using VoxFloat.Vocabulary;

internal static class RoomChecks
{
    private static void Require(bool ok, string label)
    {
        if (!ok) throw new Exception("Room check failed: " + label);
    }

    private static readonly Preferences Local = new() { Nickname = "PrivateName", InputId = "NeverSendDevice",
        Corrections = "secret=private", StyleId = "bubble" };
    private static RoomCaption Caption(long number, int revision = 1, bool final = false) =>
        RoomCaption.Create(number, revision, new Transcript("试试 GitHub！", final, [new(3, 6, WordEffect.Gold)]), RoomLook.From(Local));

    internal static void Unit()
    {
        var packet = Caption(1);
        var encoded = JsonSerializer.Serialize(packet);
        Require(packet.Valid() && JsonSerializer.Deserialize<RoomCaption>(encoded)?.Valid() == true, "serialize");
        Require(!encoded.Contains("PrivateName") && !encoded.Contains("NeverSendDevice") && !encoded.Contains("secret"), "private data");
        var gate = new RevisionGate();
        Require(gate.Accept(packet) && !gate.Accept(packet) && gate.Accept(Caption(1, 3, true))
            && !gate.Accept(Caption(1, 4)) && gate.Accept(Caption(2)), "revisions");
        gate.Clear();
        Require(!gate.Accept(Caption(2, 2)) && gate.Accept(Caption(3, 1, true)), "clear");
        Require(!(packet with { Text = "bad\nname" }).Valid() && !(packet with { Text = "a" + new string('\u0300', 30) }).Valid()
            && !(packet with { Look = packet.Look with { Size = 999 } }).Valid()
            && !(packet with { Look = packet.Look with { Style = "script" } }).Valid()
            && !(packet with { Marks = [new(1, int.MaxValue, WordEffect.Punch)] }).Valid(), "invalid payload");
        var longText = string.Concat(Enumerable.Repeat("🧑‍💻字幕", 120));
        var tail = RoomCaption.Create(1, 1, new(longText, true), packet.Look);
        Require(tail.Valid() && longText.EndsWith(tail.Text) && !char.IsLowSurrogate(tail.Text[0]), "unicode tail");
        Require(RoomInvite.IsPrivate(IPAddress.Parse("100.100.10.1")) && !RoomInvite.IsPrivate(IPAddress.Parse("8.8.8.8"))
            && !RoomInvite.IsPrivate(IPAddress.Any), "private networks");
        List<RoomCaption> sent = [];
        var publisher = new RoomPublisher(sent.Add);
        publisher.Offer(new("本机", false), Local, true, 0);
        publisher.SetSharing(true);
        publisher.Offer(new("本机保护", true), Local, true, .02);
        publisher.Offer(new("桌面", true), Local, false, .04);
        Require(sent.Count == 0, "no pre-consent or loopback");
        publisher.Offer(new("新", false), Local, true, 1);
        publisher.Offer(new("新句", false), Local, true, 1.06);
        publisher.Offer(new("新句子", false), Local, true, 1.11);
        Require(sent.Count == 1 && publisher.Pending, "throttle");
        publisher.Flush(1.13);
        publisher.Offer(new("新句子！", true), new Preferences(), true, 1.15);
        publisher.Flush(2);
        Require(sent is [_, { Text: "新句子" }, { Final: true, Look.Style: "bubble" }], "coalesce, freeze look and flush final");
        publisher.Offer(new("下一句", false), Local, true, 2);
        publisher.Offer(new("待发送", false), Local, true, 2.01);
        publisher.SetSharing(false);
        publisher.Flush(3);
        Require(sent.Count == 4 && !publisher.Pending, "pending discarded when muted");
        publisher.SetSharing(true, 2);
        publisher.Offer(new("模型还在加载时说的内容", true), Local, true, 3.1);
        publisher.Offer(new("上一次共享的结尾", true) { CaptureEpoch = 1 }, Local, true, 3.2);
        var terms = new Lexicon(WordPack.Defaults(), false);
        publisher.Offer(terms.Apply(new("git hub", true) { CaptureEpoch = 2 }), Local, true, 3.3);
        Require(sent.Count == 5 && sent[^1].Text == "GitHub", "consent and correction preserve capture provenance");
        publisher.Offer(new("继续共享", true) { CaptureEpoch = 3 }, Local, true, 3.4);
        Require(sent.Count == 6 && sent[^1].Text == "继续共享", "enabling OBS does not revoke existing consent");
        Console.WriteLine("PASS: room privacy, schema ranges, Unicode boundaries, sender revisions, opt-in, pacing and stop");
    }

    private static async Task Until(Func<bool> check, string label, int timeout = 4500)
    {
        using var stop = new CancellationTokenSource(timeout);
        while (!check())
        {
            if (stop.IsCancellationRequested) throw new Exception("Timed out: " + label);
            await Task.Delay(25);
        }
    }

    private static async Task Denied(string name, string invite, string reason)
    {
        try { await using var bad = await RoomSession.Open(name, null, invite, default); }
        catch (RoomRejected e) when (e.Reason == reason) { return; }
        throw new Exception("Admission should fail: " + reason);
    }

    internal static async Task Run()
    {
        var h = new ConcurrentQueue<RoomMessage>();
        var a = new ConcurrentQueue<RoomMessage>();
        var b = new ConcurrentQueue<RoomMessage>();
        var c = new ConcurrentQueue<RoomMessage>();
        await using var host = await RoomSession.Open("蓝", IPAddress.Loopback, "", default);
        host.Start(h.Enqueue);
        string code = host.Invitation!;
        var invalid = RoomInvite.Decode(code);
        invalid.Rotate();
        await Denied("陌生人", invalid.Encode(), "invalid");
        await Denied("蓝", code, "duplicate");
        var badPin = new RoomInvite(RoomInvite.Decode(code).Endpoint, new byte[32]);
        try
        {
            await using var invalidWire = await RoomWire.Connect(badPin, default);
            throw new Exception("Mismatching certificate accepted");
        }
        catch (AuthenticationException) { }
        Console.WriteLine("PASS: private TLS room, pinned certificate and invitation checks");
        await using var first = await RoomSession.Open("小夏", null, code, default);
        first.Start(a.Enqueue);
        await using var second = await RoomSession.Open("NOVA", null, code, default);
        second.Start(b.Enqueue);
        Require(host.Send(Caption(1)), "partial");
        Require(host.Send(Caption(1, 3, true)), "final");
        host.Send(Caption(1, 2));
        host.Send(Caption(1, 4));
        await Until(() => b.Any(x => x.Caption?.Final == true), "broadcast");
        await using var third = await RoomSession.Open("Mira", null, code, default);
        third.Start(c.Enqueue);
        await Until(() => a.Any(x => x.People?.Length == 4) && h.Any(x => x.People?.Length == 4), "four clients");
        await Denied("Five", code, "full");
        Require(a.Count(x => x.Caption != null) == 2 && h.All(x => x.Caption == null) && c.All(x => x.Caption == null),
            "no replay, no local echo, no stale revisions");
        first.Send(Caption(1, 1, true) with { Look = RoomLook.From(new() { StyleId = "comic" }) });
        second.Send(Caption(1, 1, true));
        third.Send(Caption(1, 1, true));
        await Until(() => h.Count(x => x.Caption != null) == 3 && c.Count(x => x.Caption != null) == 2, "parallel speakers");
        Require(h.Where(x => x.Caption != null).Select(x => x.Sender).Distinct().Count() == 3
            && h.Any(x => x.Caption?.Look.Style == "comic") && h.Any(x => x.Caption?.Look.Style == "bubble"), "speaker identity");
        first.Clear();
        await Until(() => b.Any(x => x.Kind == "clear" && x.Sender == first.Roster.Sender), "clear live captions");
        Console.WriteLine("PASS: 4 peers, capacity, simultaneous captions, style/marks, no duplicates and no transcript history");

        int before = second.Roster.Sender;
        second.Interrupt();
        await Until(() => b.Any(x => x.Kind == "reconnecting") && second.Roster.Sender != before && second.Connected, "automatic rejoin", 15000);
        Require(!second.Send(Caption(2, 1, true), before), "connection cannot inherit old sharing permission");
        second.Send(Caption(2, 1, true));
        await Until(() => h.Any(x => x.Caption?.Sentence == 2 && x.Sender == second.Roster.Sender), "after reconnect");
        host.Remove(third.Roster.Sender);
        await Until(() => c.Any(x => x.Kind == "removed") && !third.Connected, "remove");
        Require(host.Invitation != code, "invite rotated");
        await Denied("Mira", code, "invalid");
        Console.WriteLine("PASS: reconnect with fresh identity, remove, invalidate old invitation");
        await using var again = await RoomSession.Open("Mira", null, host.Invitation!, default);
        Require(again.Roster.People!.Length == 4, "new invite after removal");
        var d = new ConcurrentQueue<RoomMessage>();
        again.Start(d.Enqueue);
        await VerifyLiveTraffic([host, first, second, again], [h, a, b, d]);
        await CheckHostShutdown(false);
        await CheckHostShutdown(true);
        await CheckIndependentProcess();
    }

    // Pass the ephemeral credential over a private pipe. It must never be present in command lines or logs.
    internal static async Task<int> RunPeer()
    {
        var invite = await Console.In.ReadLineAsync() ?? throw new InvalidDataException();
        if (!RoomInvite.Decode(invite).Endpoint.Address.Equals(IPAddress.Loopback)) return 2;
        var received = new ConcurrentQueue<RoomMessage>();
        await using var guest = await RoomSession.Open("独立访客", null, invite, default);
        guest.Start(received.Enqueue);
        if (!guest.Send(Caption(1, 1, false)) || !guest.Send(Caption(1, 2, true))) return 3;
        await Until(() => received.Any(m => m.Caption is { Text: "你好，已收到！", Final: true, Look.Style: "comic" }),
            "host reply", 8500);
        return 0;
    }

    private static async Task CheckIndependentProcess()
    {
        var received = new ConcurrentQueue<RoomMessage>();
        await using var host = await RoomSession.Open("主机", IPAddress.Loopback, "", default);
        host.Start(received.Enqueue);
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false)
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(RoomChecks).Assembly.Location);
        start.ArgumentList.Add("--room-peer");
        using var worker = Process.Start(start) ?? throw new InvalidOperationException("Cannot start local peer");
        await worker.StandardInput.WriteLineAsync(host.Invitation);
        worker.StandardInput.Close();
        await Until(() => received.Any(m => m.Caption?.Final == true) || worker.HasExited, "independent guest", 11000);
        Require(received.Where(m => m.Caption != null).Select(m => m.Caption).ToList() is
            [{ Revision: 1, Final: false }, { Revision: 2, Final: true, Look.Style: "bubble", Marks.Length: 1 }],
            "remote process, marks and final revision");
        Require(host.Send(RoomCaption.Create(1, 1, new("你好，已收到！", true),
            RoomLook.From(new() { StyleId = "comic" }))), "host reply");
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Require(worker.ExitCode == 0, "independent peer read reply");
        Console.WriteLine("PASS: independent Windows processes exchanged TLS captions, effects and confirmations");
    }

    private static async Task VerifyLiveTraffic(RoomSession[] sessions, ConcurrentQueue<RoomMessage>[] logs)
    {
        const int count = 40;
        var ids = sessions.Select(s => s.Roster.Sender).ToArray();
        for (int revision = 1; revision <= count; revision++)
        {
            var frame = Caption(100, revision, final: revision == count);
            foreach (var session in sessions) Require(session.Send(frame), "live send");
            await Task.Delay(125);
        }
        await Until(() => logs.All(log => log.Count(m => m.Caption is { Sentence: 100, Final: true }) == 3),
            "live finals");
        for (int i = 0; i < logs.Length; ++i)
        {
            var frames = logs[i].Where(m => m.Caption?.Sentence == 100).ToList();
            Require(frames.Count == count * 3 && frames.All(m => m.Sender != ids[i]), "frame loss, duplicate or echo");
            foreach (int id in ids.Where(id => id != ids[i]))
                Require(frames.Where(m => m.Sender == id).Select(m => m.Caption!.Revision).SequenceEqual(Enumerable.Range(1, count)),
                    "interleaved revisions");
        }
        Console.WriteLine($"PASS: 4 simultaneous senders at 8 Hz, {count * 12} ordered deliveries without replay or loss");
    }

    private static async Task CheckHostShutdown(bool disconnectFirst)
    {
        var inbox = new ConcurrentQueue<RoomMessage>();
        RoomSession guest;
        await using (var host = await RoomSession.Open("房主", IPAddress.Loopback, "", default))
        {
            host.Start(_ => { });
            guest = await RoomSession.Open("访客", null, host.Invitation!, default);
            guest.Start(inbox.Enqueue);
            if (disconnectFirst)
            {
                // Force the host connection to close before server disposal.
                host.Interrupt();
                await Until(() => inbox.Any(m => m.Kind is "closed" or "reconnecting"), "host disconnected");
            }
        }
        await using (guest)
        {
            await Until(() => inbox.Any(m => m.Kind == "closed"), "host closed");
            Require(!guest.Connected && !inbox.Any(m => m.Kind == "reconnecting"), "graceful closure");
        }
        Console.WriteLine($"PASS: host shutdown without reconnecting (disconnect first: {disconnectFirst})");
    }
}
