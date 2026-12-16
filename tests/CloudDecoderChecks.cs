using System.Buffers.Binary;
using VoxFloat.Audio;
using VoxFloat.Audio.Cloud;

// Drive the production packetizer, stream lifecycle and fallback without audio devices or sockets.
internal static class CloudDecoderChecks
{
    private const string Detail = "private provider diagnostic";

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Cloud decoder: " + message);
    }

    private sealed class Provider(params Stream[] streams) : ICloudProvider
    {
        public string Id => "memory";
        public string Name => Id;
        public string Location => Id;
        public string CredentialId => Id;
        public Action? Connecting;
        public int Connections;

        public Task<ICloudStream> ConnectAsync(string key, CloudRequest request, CancellationToken cancel)
        {
            Connecting?.Invoke();
            cancel.ThrowIfCancellationRequested();
            return Task.FromResult<ICloudStream>(streams[Connections++]);
        }
    }

    private sealed class Stream(string? lateFinal = null) : ICloudStream
    {
        public long InputTokens => 10;
        public long OutputTokens => 5;
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenRegistration _abort;
        private Action<CloudSentence> _update = null!;
        public readonly List<byte[]> Packets = [];
        public int FailAfter = -1, Finishes, Disposals;

        public Task ReceiveAsync(Action<CloudSentence> update, CancellationToken cancel)
        {
            _update = update;
            _abort = cancel.Register(() => _end.TrySetCanceled(cancel));
            return lateFinal == null ? _end.Task : ReceiveFinal();
        }

        private async Task ReceiveFinal()
        {
            // The last revision arrives on the reader after the sender requests a finish.
            await _end.Task.ConfigureAwait(false);
            Emit(lateFinal!, true);
        }

        public void Emit(string text, bool final = false, int id = 0) => _update(new(id, text, final, []));
        public void Disconnect() => _end.SetException(new InvalidOperationException(Detail));

        public ValueTask SendAsync(ReadOnlyMemory<byte> pcm16, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (Packets.Count == FailAfter) return ValueTask.FromException(new InvalidOperationException(Detail));
            Packets.Add(pcm16.ToArray());
            return ValueTask.CompletedTask;
        }

        public Task FinishAsync(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Finishes++;
            _end.TrySetResult();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            Disposals++;
            _abort.Dispose();
            _end.TrySetCanceled();
        }
    }

    private sealed class Local : ISpeechDecoder
    {
        public readonly List<(float Sample, int Epoch)> Audio = [];
        public double MaxSeconds;
        public int Starts, Finishes, Disposals;
        public ISpeechDecoder Start() { Starts++; return this; }
        public string? Warning => null;
        public void SetMaxSeconds(double seconds) => MaxSeconds = seconds;
        public void FeedCaptured(float[] samples, int epoch) => Audio.AddRange(samples.Select(s => (s, epoch)));
        public void Feed(float[] samples) => FeedCaptured(samples, 0);
        public void Finish() => Finishes++;
        public void Dispose() => Disposals++;
    }

    private static CloudDecoder Open(Provider provider, Local local, List<Transcript> updates,
        bool fallback = true, CancellationToken stop = default) =>
        new(new(provider, false, fallback), new(), true, updates.Add, stop, () => "", local.Start);

    internal static void Run()
    {
        PacketsAndEpochs();
        foreach (bool fallback in new[] { false, true })
        {
            Failure(fallback, receive: false);
            Failure(fallback, receive: true);
        }
        FailedBoundary();
        CancelStartup();
        Console.WriteLine("PASS: cloud PCM packets, epoch isolation, delayed finals, local fallback and cancellation");
    }

    private static void PacketsAndEpochs()
    {
        var first = new Stream("private final");
        var second = new Stream("shared final");
        var provider = new Provider(first, second);
        var local = new Local();
        List<Transcript> updates = [];
        using var stop = new CancellationTokenSource();
        using (var decoder = Open(provider, local, updates, stop: stop.Token))
        {
            decoder.Feed([-2, -1, -.5f, 0, .5f, 1, 2]);
            decoder.Feed(new float[1592]);
            Check(first.Packets.Count == 0, "buffer less than 100 ms");
            decoder.Feed([.25f, -.25f]);
            var packet = first.Packets.Single();
            static short Pcm(byte[] bytes, int i) => BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2));
            short[] expected = [-32768, -32768, -16384, 0, 16384, 32767, 32767];
            Check(packet.Length == 3200 && expected.Select((value, i) => Pcm(packet, i) == value).All(b => b)
                && Pcm(packet, 1599) == 8192, "clamp to little-endian PCM16 and stop at exactly 1600 samples");
            first.Emit("private draft");
            decoder.FeedCaptured([.5f, .25f], 7);
            Check(first.Packets.Count == 2 && first.Packets[1].Length == 2 && Pcm(first.Packets[1], 0) == -8192
                && first.Finishes == 1 && first.Disposals == 1, "finish the old tail before changing streams");
            first.Emit("stale", true, 1);
            second.Emit("shared draft");
            decoder.Feed(new float[1598]);
            decoder.Feed([.75f]);
            stop.Cancel();
            decoder.Finish();
            decoder.Finish();
            decoder.FeedCaptured([1], 8);
            Check(decoder.Usage == new CloudUsage(3202, 20, 10), "sum usage once across both tasks");
            Check(second.Packets.Count == 2 && second.Packets[0].Length == 3200 && Pcm(second.Packets[0], 0) == 16384
                && second.Packets[1].Length == 2 && Pcm(second.Packets[1], 0) == 24576, "drain only the new epoch");
        }
        Check(updates.Select(t => (t.Text, t.Final, t.CaptureEpoch)).SequenceEqual([
            ("private draft", false, 0), ("private final", true, 0),
            ("shared draft", false, 7), ("shared final", true, 7)]), "late finals keep their original capture epoch");
        Check(second.Finishes == 1 && second.Disposals == 1 && provider.Connections == 2 && local.Starts == 0,
            "normal stop drains and closes exactly once");
    }

    private static void Failure(bool fallback, bool receive)
    {
        var stream = new Stream { FailAfter = receive ? -1 : 1 };
        var provider = new Provider(stream);
        var local = new Local();
        List<Transcript> updates = [];
        using (var decoder = Open(provider, local, updates, fallback))
        {
            decoder.SetMaxSeconds(2.5);
            if (receive) decoder.Feed(new float[1600]);
            decoder.Feed([.25f, -.25f]);
            stream.Emit("draft");
            if (receive) stream.Disconnect();
            // On send failure the first packet of this very call has already succeeded.
            float[] block = receive ? [.75f] : [.. new float[1598], .. Enumerable.Repeat(.5f, 1600), .75f];
            CloudError? error = null;
            try { decoder.Feed(block); }
            catch (CloudError ex) { error = ex; }
            stream.Emit("stale", true, 1);
            Check(updates.SequenceEqual([new Transcript("draft", false), new Transcript("draft", true)])
                && stream.Disposals == 1 && stream.Packets.Count == 1, "close failed stream and finalize its draft once");
            if (!fallback)
            {
                Check(error != null && !error.Message.Contains(Detail) && local.Starts == 0, "surface a safe failure without fallback");
                return;
            }
            Check(error == null && decoder.Warning is { Length: > 0 } warning && !warning.Contains(Detail)
                && local.Starts == 1 && local.MaxSeconds == 2.5, "switch to local once with current settings");
            float[] expected = receive ? [.25f, -.25f, .75f] : [.. Enumerable.Repeat(.5f, 1600), .75f];
            Check(local.Audio.SequenceEqual(expected.Select(s => (s, 0))), "recover only unsent samples in original order");
            decoder.SetMaxSeconds(4);
            decoder.FeedCaptured([-.5f], 3);
            decoder.Feed([.5f]);
            decoder.Finish();
            decoder.Finish();
            Check(local.MaxSeconds == 4 && local.Audio.TakeLast(2).SequenceEqual([(-.5f, 3), (.5f, 3)])
                && local.Finishes == 1 && provider.Connections == 1, "remain local and preserve subsequent epochs");
        }
        Check(local.Disposals == 1, "release local fallback");
    }

    private static void FailedBoundary()
    {
        var local = new Local();
        using var decoder = Open(new(new Stream { FailAfter = 0 }), local, []);
        decoder.Feed([-.25f]);
        decoder.FeedCaptured([.75f], 1);
        decoder.Finish();
        Check(local.Audio.SequenceEqual([(.75f, 1)]), "a failed old tail cannot enter the new sharing epoch");
    }

    private static void CancelStartup()
    {
        using var stop = new CancellationTokenSource();
        var provider = new Provider(new Stream()) { Connecting = stop.Cancel };
        var local = new Local();
        try { using var decoder = Open(provider, local, [], stop: stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && local.Starts == 0 && provider.Connections == 0)
        {
            return;
        }
        throw new Exception("Cloud decoder: cancel a pending connection without starting a local decoder");
    }
}
