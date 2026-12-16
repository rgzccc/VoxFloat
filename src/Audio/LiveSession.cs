using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VoxFloat.Audio.Cloud;

namespace VoxFloat.Audio;

internal record Source(bool Loopback, string DeviceId)
{
    internal DataFlow Flow => Loopback ? DataFlow.Render : DataFlow.Capture;
    public MMDevice Open(MMDeviceEnumerator e) => DeviceId.Length == 0
        ? e.GetDefaultAudioEndpoint(Flow, Role.Multimedia) : e.GetDevice(DeviceId);
}

internal record DeviceEntry(string Id, string Name)
{
    public override string ToString() => Name;

    public static List<DeviceEntry> Get(bool loopback)
    {
        var entries = new List<DeviceEntry> { new("", "跟随系统默认设备") };
        using var e = new MMDeviceEnumerator();
        foreach (var device in e.EnumerateAudioEndPoints(loopback ? DataFlow.Render : DataFlow.Capture, DeviceState.Active))
        {
            using (device) entries.Add(new(device.ID, device.FriendlyName));
        }
        return entries;
    }
}

internal sealed class LiveSession(Source source, int threads, Action<Transcript> publish, Action<string> started,
    SpeechOptions? options = null, CloudSelection? cloud = null)
{
    internal string? Warning { get; private set; }
    internal CloudUsage Usage { get; private set; }
    private float _peak;
    private volatile SpeechLevel? _volume;
    private int _requestedEpoch;
    private double _nextMaxSeconds;
    internal SpeechLevel? Volume => _volume;

    // UI toggles replace the reference. Only the decoder thread writes its envelope.
    internal void TrackVolume(bool enable)
    {
        if (enable) _volume ??= new SpeechLevel();
        else _volume = null;
    }

    private void FeedCaptured(ISpeechDecoder decoder, (float[] Samples, int Epoch) block)
    {
        _volume?.Observe(block.Samples);
        decoder.FeedCaptured(block.Samples, block.Epoch);
    }

    // Apply the latest slider value on the decoder thread without resetting the stream.
    internal void SetMaxSeconds(double seconds) => Interlocked.Exchange(ref _nextMaxSeconds, seconds);

    internal int BeginSharedSegment() => Interlocked.Increment(ref _requestedEpoch);
    public float Level => Interlocked.Exchange(ref _peak, 0);
    public Task RunAsync(CancellationToken stop) =>
        Task.Factory.StartNew(() => Run(stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken stop)
    {
        using var devices = new MMDeviceEnumerator();
        var decoder = new Lazy<ISpeechDecoder>(() => cloud == null
            ? new SpeechDecoder(threads, publish, options)
            : new CloudDecoder(cloud, options ?? new(), !source.Loopback, publish, stop,
                () => CloudCredentials.Read(cloud.Provider.CredentialId),
                () => new SpeechDecoder(threads, publish, options)));
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var device = source.Open(devices);
                if (device.State != DeviceState.Active || device.DataFlow != source.Flow)
                    throw new InvalidOperationException("设备不可用，请重新选择音频设备。");
                Capture(devices, device, decoder, stop);
            }
            if (decoder.IsValueCreated) decoder.Value.Finish();
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            throw new InvalidOperationException($"设备不可用，请检查连接或访问权限。({ex.HResult:X8})", ex);
        }
        finally
        {
            if (decoder.IsValueCreated)
            {
                decoder.Value.Dispose();
                if (decoder.Value is CloudDecoder online) Usage = online.Usage;
            }
        }
    }

    private void Capture(MMDeviceEnumerator devices, MMDevice device, Lazy<ISpeechDecoder> decoder, CancellationToken stop)
    {
        using WasapiCapture capture = source.Loopback
            ? new WasapiLoopbackCapture(device) : new WasapiCapture(device, false, 60);
        bool HasChanged()
        {
            if (source.DeviceId.Length != 0) return false;
            using var current = source.Open(devices);
            return current.ID != device.ID;
        }
        Pump(capture, device.FriendlyName, decoder, stop, HasChanged);
    }

    internal void Pump(IWaveIn capture, string label, Lazy<ISpeechDecoder> pending, CancellationToken stop, Func<bool> deviceChanged)
    {
        // The capture callback only converts & queues. Bound latency if decoding falls behind.
        using var blocks = new BlockingCollection<(float[] Samples, int Epoch)>(800);
        int captureEpoch = Volatile.Read(ref _requestedEpoch);
        int bufferedSamples = 0;
        var converter = new MonoConverter(capture.WaveFormat);
        Exception? failure = null;
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, args) =>
        {
            try
            {
                // A callback can straddle the instant the switch was pressed. Keep
                // that block private too, and tag subsequent blocks at capture time.
                int epoch = captureEpoch;
                captureEpoch = Volatile.Read(ref _requestedEpoch);
                var mono = converter.ConvertBlock(args.Buffer, args.BytesRecorded);
                if (mono.Length == 0) return;
                float peak = 0;
                foreach (var f in mono) peak = Math.Max(peak, Math.Abs(f));
                _peak = Math.Max(_peak, peak);
                if (Interlocked.Add(ref bufferedSamples, mono.Length) > 16000 * 8 || !blocks.TryAdd((mono, epoch)))
                    Interlocked.Exchange(ref failure, new InvalidOperationException("识别速度不足，请关闭高负载程序后重试。"));
            }
            catch (Exception e) { Interlocked.Exchange(ref failure, e); }
        };
        capture.RecordingStopped += (_, args) =>
        {
            if (args.Exception != null) Interlocked.Exchange(ref failure, args.Exception);
            ended.TrySetResult();
        };

        ISpeechDecoder decoder;
        capture.StartRecording();
        // Start buffering immediately. Even on a cold model load the first words survive.
        // Cancellation stops the source without waiting for model initialization.
        using var registration = stop.Register(capture.StopRecording);
        try
        {
            decoder = pending.Value;
            Warning = decoder.Warning;
            started(label);
            var check = Stopwatch.StartNew();
            float[] silence = new float[1600];
            var waiting = false;
            while (!stop.IsCancellationRequested)
            {
                if (blocks.TryTake(out var block, waiting ? 100 : 180))
                {
                    Interlocked.Add(ref bufferedSamples, -block.Samples.Length);
                    double limit = Interlocked.Exchange(ref _nextMaxSeconds, 0);
                    if (limit > 0) decoder.SetMaxSeconds(limit);
                    FeedCaptured(decoder, block);
                    waiting = false;
                }
                else
                {
                    // Loopback can emit no events after playback stops.
                    _volume?.Observe(silence);
                    decoder.Feed(silence);
                    waiting = true;
                }
                if (decoder.Warning != Warning)
                {
                    Warning = decoder.Warning;
                    started(label);
                }
                if (stop.IsCancellationRequested) break;
                if (Volatile.Read(ref failure) is { } error)
                {
                    if (error is System.Runtime.InteropServices.COMException && deviceChanged()) break;
                    throw error;
                }
                if (ended.Task.IsCompleted)
                {
                    if (deviceChanged()) break;
                    throw new InvalidOperationException("设备已停止，请检查连接后重试。");
                }
                if (source.DeviceId.Length == 0 && check.ElapsedMilliseconds > 1500)
                {
                    check.Restart();
                    if (deviceChanged()) break;
                }
            }
        }
        finally
        {
            if (!stop.IsCancellationRequested) capture.StopRecording();
            ended.Task.Wait(TimeSpan.FromSeconds(2));
        }
        while (blocks.TryTake(out var last)) FeedCaptured(decoder, last);
        if (!stop.IsCancellationRequested)
        {
            // A default device change starts a new source with no inherited accent.
            decoder.Feed(new float[32000]);
            _volume?.Reset();
        }
    }
}
