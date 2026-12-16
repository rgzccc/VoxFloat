using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using VoxFloat.Streaming;

internal static class ObsServerChecks
{
    internal static async Task Run()
    {
        static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException("OBS source: " + detail);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var cancel = timeout.Token;
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        int changes = 0;
        await using var source = new ObsServer(0, key, () => Interlocked.Increment(ref changes));
        var address = new Uri(source.Url);
        string origin = address.GetLeftPart(UriPartial.Authority);
        Check(address.Host == "127.0.0.1" && address.Fragment == "#" + key, "private loopback URL");

        async Task Connect(ClientWebSocket socket, string token, string from)
        {
            socket.Options.Proxy = null;
            socket.Options.SetRequestHeader("Origin", from);
            await socket.ConnectAsync(new Uri($"ws://{address.Authority}/frames/{token}"), cancel);
        }

        async Task Denied(string token, string from)
        {
            using var socket = new ClientWebSocket();
            try { await Connect(socket, token, from); }
            catch (WebSocketException) { return; }
            throw new InvalidOperationException("OBS source accepted an invalid browser request");
        }

        async Task Expect(ClientWebSocket socket, byte[] expected)
        {
            byte[] payload = new byte[128];
            while (true)
            {
                var frame = await socket.ReceiveAsync(payload.AsMemory(), cancel);
                if (frame.MessageType == WebSocketMessageType.Text) continue; // idle heartbeat
                Check(frame.MessageType == WebSocketMessageType.Binary && frame.EndOfMessage &&
                    payload.AsSpan(0, frame.Count).SequenceEqual(expected), "unexpected frame");
                return;
            }
        }

        async Task WaitFor(ObsServer server, int viewers)
        {
            while (server.Viewers != viewers) await Task.Delay(10, cancel);
        }

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var page = await http.GetAsync(address, cancel);
        string html = await page.Content.ReadAsStringAsync(cancel);
        Check(page.IsSuccessStatusCode && html.Contains("<canvas") && !html.Contains(key) &&
            page.Headers.CacheControl?.NoStore == true && !page.Headers.Contains("Access-Control-Allow-Origin"),
            "HTML source must not leak the key or be cached");
        using var wrongHost = new HttpRequestMessage(HttpMethod.Get, address);
        wrongHost.Headers.Host = "other.invalid";
        using var blocked = await http.SendAsync(wrongHost, cancel);
        Check(blocked.StatusCode == HttpStatusCode.NotFound, "wrong host");
        await Denied(key + "1", origin);
        await Denied(key, "https://other.invalid");
        Check(source.Viewers == 0 && changes == 0, "rejected requests must not wake the renderer");

        byte[] first = [137, 80, 78, 71, 1], second = [137, 80, 78, 71, 2];
        using var a = new ClientWebSocket();
        await Connect(a, key, origin);
        await WaitFor(source, 1);
        source.Publish(first);
        await Expect(a, first);
        using var b = new ClientWebSocket();
        await Connect(b, key, origin);
        await Expect(b, first);
        Check(source.Viewers == 2, "late join");
        source.Clear();
        await Expect(a, []);
        await Expect(b, []);
        await b.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", cancel);
        await WaitFor(source, 1);
        source.Publish(second);
        await Expect(a, second);

        await source.DisposeAsync();
        Check(source.Viewers == 0 && changes == 4, "shutdown must release viewers and notify");
        await using var restarted = new ObsServer(address.Port, key, () => { });
        Check(restarted.Url == source.Url, "stable address after restart");
        using var c = new ClientWebSocket();
        await Connect(c, key, origin);
        await WaitFor(restarted, 1);
        restarted.Publish(first);
        await Expect(c, first);
        Console.WriteLine("PASS: OBS loopback, origin, key, transparent page, late join, clear, disconnect and restart");
    }
}
