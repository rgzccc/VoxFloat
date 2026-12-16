using System.Windows.Media.Imaging;
using VoxFloat.Audio;
using VoxFloat.Captions;

namespace VoxFloat.Streaming;

/// <summary>Independent, transparent local captions. No screen capture, hidden window or audio source.</summary>
internal sealed class ObsOutput : IAsyncDisposable
{
    internal const int Width = 1280, Height = 320;
    private readonly CaptionSurface _surface = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
    private readonly ObsServer _server;
    private readonly Func<double> _now;
    private readonly Func<double> _level;
    private RenderTargetBitmap? _target;
    private byte[]? _pixels;
    private bool _disposed, _encoding, _redraw;
    private int _generation;
    private double _earliest;
    private bool _saver;
    internal int Viewers => _server.Viewers;
    internal string Url => _server.Url;
    internal event Action? Changed, Failed;

    internal ObsOutput(Preferences settings, Func<double> clock, Func<double> level)
    {
        _now = clock;
        _level = level;
        _timer.Tick += Render;
        var ui = _surface.Dispatcher;
        string key = settings.ObsKey();
        void DemandChanged() => ui.InvokeAsync(OnDemand);
        try { _server = new ObsServer(settings.ObsPort, key, DemandChanged); }
        catch (System.Net.Sockets.SocketException) when (settings.ObsPort != 0)
        {
            _server = new ObsServer(0, key, DemandChanged);
        }
        settings.ObsPort = new Uri(_server.Url).Port;
        Configure(settings);
    }

    internal void Configure(Preferences settings)
    {
        _saver = settings.Saver;
        _surface.Configure(settings, _now());
        Schedule();
    }

    private void OnDemand()
    {
        if (_disposed) return;
        if (Viewers == 0)
        {
            Invalidate();
            _target = null;
            _pixels = null;
        }
        else Schedule();
        Changed?.Invoke();
    }

    internal void Feed(Transcript text, double now, double recent)
    {
        _surface.Feed(text, now, recent);
        if (text.Withdrawn) Invalidate();
        Schedule();
    }

    internal void Sample(Transcript text)
    {
        Clear();
        double now = _now();
        _surface.Feed(text, now);
        _surface.PlayVolume(now);
        Schedule();
    }

    internal void CheckVolume()
    {
        if (Viewers > 0 && _surface.SetVoice(_level())) Schedule();
    }

    internal void Clear()
    {
        _surface.Clear();
        Invalidate();
    }

    private void Invalidate()
    {
        _generation++;
        _timer.Stop();
        _server.Clear();
    }

    // No viewer or static text means no render loop. Limit work to a single frame in flight.
    private void Schedule(double due = 0)
    {
        if (_disposed || Viewers == 0 || !_surface.HasText || double.IsInfinity(due)) return;
        if (_encoding) { _redraw = true; return; }
        double delay = Math.Max(1, (Math.Max(due, _earliest) - _now()) * 1000);
        _timer.Interval = TimeSpan.FromMilliseconds(delay);
        _timer.Start();
    }

    private async void Render(object? sender, EventArgs args)
    {
        _timer.Stop();
        if (_disposed || Viewers == 0) return;
        if (_encoding) { _redraw = true; return; }
        _redraw = false;
        double now = _now();
        _earliest = now + 1d / (_saver ? 20 : 30);
        int generation = _generation;
        try
        {
            _surface.SetVoice(_level());
            _surface.Frame(now);
            if (!_surface.HasText) { Invalidate(); return; }
            _surface.Measure(new Size(Width, Height));
            _surface.Arrange(new Rect(0, 0, Width, Height));
            _surface.UpdateLayout();
            _target ??= new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
            _target.Clear();
            _target.Render(_surface);
            var pixels = _pixels ??= new byte[Width * Height * 4];
            _target.CopyPixels(pixels, Width * 4, 0);
            _encoding = true;
            byte[] frame = await Task.Run(() => Encode(pixels));
            _encoding = false;
            if (_disposed || Viewers == 0) return;
            if (generation == _generation) _server.Publish(frame);
            Schedule(generation == _generation && !_redraw ? _surface.NextFrameAt(now) : 0);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException
            or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            _encoding = false;
            if (!_disposed) Failed?.Invoke();
        }
    }

    private static byte[] Encode(byte[] pixels)
    {
        var bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, pixels, Width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Render;
        Clear();
        return _server.DisposeAsync();
    }
}
