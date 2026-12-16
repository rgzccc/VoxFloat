using System.IO;
using System.Diagnostics;
using NAudio.Wave;
using VoxFloat.Audio;

// Exercise the same event, queue, silence and shutdown path as WASAPI, without recording the user.
internal sealed class SyntheticInput(string file, Action complete) : IWaveIn
{
    public WaveFormat WaveFormat { get; set; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;
    private readonly CancellationTokenSource _stop = new();
    private Task? _task;
    public void StartRecording()
    {
        _task = Task.Run(async () =>
        {
            Exception? error = null;
            try
            {
                using var reader = new WaveFileReader(file);
                float[] wave = new float[reader.SampleCount];
                int n = reader.ToSampleProvider().Read(wave, 0, wave.Length);
                if (reader.WaveFormat.SampleRate != 16000 || reader.WaveFormat.Channels != 1)
                    throw new InvalidDataException("16 kHz mono fixture expected");
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < n && !_stop.IsCancellationRequested; i += 800)
                {
                    var frames = Math.Min(n-i, 800);
                    var packet = new float[frames * 6];
                    for (int j = 0; j < packet.Length; j++) packet[j] = wave[i + j / 6];
                    var raw = new byte[packet.Length * sizeof(float)];
                    Buffer.BlockCopy(packet, 0, raw, 0, raw.Length);
                    DataAvailable?.Invoke(this, new WaveInEventArgs(raw, raw.Length));
                    var ms = (i+frames) / 16 - (int)clock.ElapsedMilliseconds;
                    if (ms > 0) await Task.Delay(ms);
                }
                complete();
                // Simulate a paused player: no further data, no signal of end of utterance.
                await Task.Delay(Timeout.Infinite, _stop.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { error = e; }
            finally { RecordingStopped?.Invoke(this, new StoppedEventArgs(error)); }
        });
    }
    public void StopRecording() => _stop.Cancel();
    public void Dispose()
    {
        StopRecording();
        _task?.Wait();
        _stop.Dispose();
    }
}

internal static class PipelineChecks
{
    // All the audio is captured before the decoder gets a chance to start.
    private sealed class BufferedInput(Action enable, Action stop) : IWaveIn
    {
        public WaveFormat WaveFormat { get; set; } = new(16000, 16, 1);
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        public void StartRecording()
        {
            void Push(string path, int count)
            {
                using var reader = new WaveFileReader(path);
                var bytes = new byte[count];
                int read = reader.Read(bytes, 0, bytes.Length);
                DataAvailable?.Invoke(this, new WaveInEventArgs(bytes, read));
            }
            Push("models/test_wavs/0.wav", 32000 * 2);
            enable();
            Push("models/test_wavs/1.wav", 16000); // crosses the consent boundary
            Push("models/test_wavs/2.wav", 32000 * 5);
            stop();
        }
        public void StopRecording() => RecordingStopped?.Invoke(this, new StoppedEventArgs());
        public void Dispose() { }
    }

    private static void BufferedConsent()
    {
        using var end = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var events = new List<Transcript>();
        var sent = new List<VoxFloat.Rooms.RoomCaption>();
        var publisher = new VoxFloat.Rooms.RoomPublisher(sent.Add);
        var settings = new VoxFloat.Preferences();
        var words = new VoxFloat.Vocabulary.Lexicon(settings.Packs);
        void Emit(Transcript t)
        {
            events.Add(t);
            publisher.Offer(t, settings, true, events.Count);
        }
        var pending = new Lazy<ISpeechDecoder>(() => new SpeechDecoder(2, Emit,
            new SpeechOptions(Hotwords: words.Hotwords, Vocabulary: words)));
        var session = new LiveSession(new Source(false, ""), 2, Emit, _ => { });
        using var capture = new BufferedInput(() => publisher.SetSharing(true, session.BeginSharedSegment()), end.Cancel);
        session.Pump(capture, "cold", pending, end.Token, () => false);
        using var decoder = pending.Value;
        decoder.Finish();
        if (!events.Any(t => t.CaptureEpoch == 0 && t.Final) || !events.Any(t => t.CaptureEpoch == 1 && t.Final)
            || !sent.Any(t => t.Final) || !events.Where(t => t.CaptureEpoch == 1).Select(t => t.Text)
                .SequenceEqual(sent.Select(t => t.Text)))
            throw new Exception("Cold-start capture boundary failed");
        Console.WriteLine("PASS: bilingual hotwords across the stream reset, pre-consent backlog kept local");
    }

    internal static void Run()
    {
        var file = File.Exists(".work/voices/zh.wav") ? ".work/voices/zh.wav" : "models/test_wavs/2.wav";
        var sw = new Stopwatch();
        var events = new List<Transcript>();
        double first = 0, paused = 0, lastFinal = 0, peak = 0;
        SpeechLevel? meter = null;
        using var end = new CancellationTokenSource();
        void Publish(Transcript t)
        {
            peak = Math.Max(peak, meter?.Recent ?? 0);
            if (events.Count == 0) first = sw.Elapsed.TotalSeconds;
            events.Add(t);
            if (t.Final) lastFinal = sw.Elapsed.TotalSeconds;
        }
        var pending = new Lazy<ISpeechDecoder>(() => new SpeechDecoder(2, Publish));
        var session = new LiveSession(new Source(true, ""), 2, Publish, _ => sw.Start());
        if (session.Volume != null) throw new Exception("Volume animation must be opt-in");
        session.TrackVolume(true);
        meter = session.Volume ?? throw new Exception("Missing voice meter");
        session.TrackVolume(true);
        if (session.Volume != meter) throw new Exception("Repeated enable replaced the active meter");
        using var source = new SyntheticInput(file, () =>
        {
            paused = sw.Elapsed.TotalSeconds;
            end.CancelAfter(2500);
        });
        end.CancelAfter(TimeSpan.FromSeconds(20));
        session.Pump(source, "fixture", pending, end.Token, () => false);
        using var decoder = pending.Value;
        if (events.Count < 2 || !events.Last().Final || lastFinal <= 0 || session.Level <= 0)
            throw new Exception("Endpoint or meter failed");
        if (peak < .05 || meter is not { Value: 0, Recent: 0 })
            throw new Exception($"Missing speech response or loopback release: peak {peak}, tail {meter?.Recent}");
        session.TrackVolume(false);
        if (session.Volume != null) throw new Exception("Volume tracking did not stop");
        session.TrackVolume(true);
        if (session.Volume == meter || session.Volume is not { Value: 0, Recent: 0 })
            throw new Exception("Re-enabling must begin with a fresh, quiet meter");
        Console.WriteLine($"PASS: optional speech animation, peak {peak:F2}, paused loopback settled to zero");
        Console.WriteLine($"PASS: 48 kHz stereo through live queue, first text {first:f2}s, final {lastFinal:f2}s, sound ended at {paused:f2}s");
        Console.WriteLine(string.Join(" / ", events.Where(t => t.Final).Select(t => t.Text)));
        // An immediate stop with no trailing silence must still return the last phrase.
        events.Clear();
        using var reader = new WaveFileReader(file);
        float[] pcm = new float[reader.SampleCount];
        int read = reader.ToSampleProvider().Read(pcm, 0, pcm.Length);
        foreach(var part in pcm.Take(read).Chunk(1600)) decoder.Feed(part);
        decoder.Finish();
        if (events.Count == 0 || !events.Last().Final) throw new Exception("Tail lost at stop");
        Console.WriteLine("PASS: stop drains pending speech");
        BufferedConsent();
    }
}
