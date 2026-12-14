using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.Wave;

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

internal sealed class LiveSession(Source source, int threads, Action<Transcript> publish, Action<string> started, SpeechOptions? options = null)
{
    private float _peak;
    public float Level => Interlocked.Exchange(ref _peak, 0);
    public Task RunAsync(CancellationToken stop) =>
        Task.Factory.StartNew(() => Run(stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken stop)
    {
        using var devices = new MMDeviceEnumerator();
        var decoder = new Lazy<SpeechDecoder>(() => new SpeechDecoder(threads, publish, options));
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
            if (decoder.IsValueCreated) decoder.Value.Dispose();
        }
    }

    private void Capture(MMDeviceEnumerator devices, MMDevice device, Lazy<SpeechDecoder> decoder, CancellationToken stop)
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

    internal void Pump(IWaveIn capture, string label, Lazy<SpeechDecoder> pending, CancellationToken stop, Func<bool> deviceChanged)
    {
        // The capture callback only converts & queues. Bound latency if decoding falls behind.
        using var blocks = new BlockingCollection<float[]>(800);
        int bufferedSamples = 0;
        var converter = new MonoConverter(capture.WaveFormat);
        Exception? failure = null;
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        capture.DataAvailable += (_, args) =>
        {
            try
            {
                var mono = converter.ConvertBlock(args.Buffer, args.BytesRecorded);
                if (mono.Length == 0) return;
                float peak = 0;
                foreach (var f in mono) peak = Math.Max(peak, Math.Abs(f));
                _peak = Math.Max(_peak, peak);
                if (Interlocked.Add(ref bufferedSamples, mono.Length) > 16000 * 8 || !blocks.TryAdd(mono))
                    Interlocked.Exchange(ref failure, new InvalidOperationException("识别速度不足，请关闭高负载程序后重试。"));
            }
            catch (Exception e) { Interlocked.Exchange(ref failure, e); }
        };
        capture.RecordingStopped += (_, args) =>
        {
            if (args.Exception != null) Interlocked.Exchange(ref failure, args.Exception);
            ended.TrySetResult();
        };

        SpeechDecoder decoder;
        capture.StartRecording();
        // Start buffering immediately. Even on a cold model load the first words survive.
        // Cancellation stops the source without waiting for model initialization.
        using var registration = stop.Register(capture.StopRecording);
        try
        {
            started(label);
            decoder = pending.Value;
            var check = Stopwatch.StartNew();
            float[] silence = new float[1600];
            var waiting = false;
            while (!stop.IsCancellationRequested)
            {
                if (blocks.TryTake(out var samples, waiting ? 100 : 180))
                {
                    Interlocked.Add(ref bufferedSamples, -samples.Length);
                    decoder.Feed(samples);
                    waiting = false;
                }
                else
                {
                    // Loopback can emit no events after playback stops.
                    decoder.Feed(silence);
                    waiting = true;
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
        while (blocks.TryTake(out var last)) decoder.Feed(last);
        if (!stop.IsCancellationRequested) decoder.Feed(new float[32000]);
    }
}
