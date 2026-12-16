using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VoxFloat;
using VoxFloat.Desktop;

internal static class ObsChecks
{
    public static int Run(bool demo)
    {
        var app = VisualChecks.CreateTestApplication();
        var window = new MainWindow(snapshot: true, testDesktop: true)
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false
        };
        window.Show();
        window.UpdateLayout();
        var desktop = app.Windows.OfType<OverlayWindow>().Single();
        var pump = new DispatcherFrame();
        int result = 0;
        window.Dispatcher.InvokeAsync(async () =>
        {
            try { await Check(window, desktop, demo).WaitAsync(TimeSpan.FromSeconds(demo ? 95 : 30)); }
            catch (Exception e) { Console.Error.WriteLine(e); result = 1; }
            finally
            {
                if (window.Obs != null) await window.Obs.DisposeAsync();
                pump.Continue = false;
            }
        });
        Dispatcher.PushFrame(pump);
        app.Shutdown();
        return result;
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("OBS: " + message);
    }

    private static async Task Check(MainWindow window, OverlayWindow desktop, bool demo)
    {
        var panel = window.ObsView;
        Check(window.Obs == null && desktop.Enabled, "output must be opt-in");
        Click(window.ObsButton);
        if (!demo) VisualChecks.Save(window.Root, "obs-off");
        Click(panel.Enable);
        var output = window.Obs ?? throw new Exception("Could not enable output");
        Check(!desktop.Enabled && !desktop.IsVisible && panel.OnlyObs.IsChecked == true && output.Viewers == 0,
            "desktop hidden, waiting for connection");
        if (demo)
        {
            // Disposable endpoint for testing with a real OBS browser source, never a user's address.
            window.Receive(new("听，星星在说话。", false), true);
            Directory.CreateDirectory(".work");
            File.WriteAllText(".work/obs-demo.url", output.Url);
            await WaitFor(() => output.Viewers > 0, 65000);
            await Task.Delay(2850);
            window.Receive(new("听，星星在说话。", true), true);
            await WaitFor(() => output.Viewers == 0, 30000);
            Check(!desktop.IsVisible, "OBS source should not display a desktop window");
            Console.WriteLine("PASS: external browser connected, desktop stayed hidden");
            return;
        }
        VisualChecks.Save(window.Root, "obs-waiting");
        var address = new Uri(output.Url);
        using var ws = new ClientWebSocket();
        ws.Options.Proxy = null;
        ws.Options.SetRequestHeader("Origin", address.GetLeftPart(UriPartial.Authority));
        await ws.ConnectAsync(new Uri($"ws://{address.Authority}/frames/{address.Fragment[1..]}"), default);
        await WaitFor(() => panel.Sample.IsEnabled);
        VisualChecks.Save(window.Root, "obs-ready");
        Check(!panel.Address.Text.Contains(address.Fragment[1..]), "key visible");
        Click(panel.Sample);
        int frames = 0, largest = 0;
        var animation = Stopwatch.StartNew();
        while (true)
        {
            var data = await Receive(ws);
            if (data.Length == 0)
            {
                if (frames != 0) break;
                continue;
            }
            if (data.Length > largest)
            {
                largest = data.Length;
                File.WriteAllBytes(".work/screens/obs-caption.png", data);
            }
            frames++;
        }
        Check(frames >= 6 && largest > 4000 && !desktop.IsVisible && !desktop.Live.HasText, "isolated animation");
        Inspect(File.ReadAllBytes(".work/screens/obs-caption.png"));
        Console.WriteLine($"PASS: isolated source animation, {frames} frames including exit in {animation.Elapsed.TotalSeconds:F2}s, then clear");

        foreach (var id in new[] { "classic", "pulse", "bubble", "comic", "floating" })
        {
            var style = new Preferences { VoiceSize = true, VoiceGrowth = .45 };
            style.SelectStyle(id);
            output.Configure(style);
            output.Sample(new("音量动效", true));
            byte[] sample;
            do { sample = await Receive(ws); } while (sample.Length < 4000);
            int width = Inspect(sample);
            if (id == "classic")
            {
                int peak = width;
                var elapsed = Stopwatch.StartNew();
                while (elapsed.ElapsedMilliseconds < 880)
                {
                    var next = await Receive(ws);
                    if (next.Length == 0) break;
                    peak = Math.Max(peak, Inspect(next));
                }
                Check(peak > width * 1.12, "voice response missing on browser source");
            }
            output.Clear();
            while ((await Receive(ws)).Length != 0) { }
        }
        output.Configure(new Preferences());
        Console.WriteLine("PASS: five styles and volume response on the browser source");

        Click(panel.CloseButton);
        VisualChecks.Save(window.Root, "obs-active");
        window.Hide();
        window.Receive(new("字幕单独输出", false), true);
        byte[] live;
        do { live = await Receive(ws); } while (live.Length < 4000);
        Inspect(live);
        Check(!desktop.IsVisible && !window.IsVisible && desktop.Live.HasText, "hidden live source");
        window.Show();
        Click(window.ObsButton);
        panel.OnlyObs.IsChecked = false;
        Click(panel.OnlyObs);
        Check(desktop.IsVisible && desktop.Enabled && output.Viewers > 0, "simultaneous desktop");
        panel.OnlyObs.IsChecked = true;
        Click(panel.OnlyObs);
        Check(!desktop.IsVisible && !desktop.Enabled && output.Viewers == 1, "toggle independent");
        output.Clear();
        while ((await Receive(ws)).Length != 0) { }
        Check(desktop.Live.HasText, "OBS clear touched desktop");
        Click(panel.Enable);
        await WaitFor(() => panel.Enable.IsEnabled);
        Check(window.Obs == null && desktop.Enabled && desktop.Live.HasText, "restore desktop");
        Click(panel.Enable);
        Check(window.Obs?.Url == output.Url, "address changed on restart");
        Click(panel.Enable);
        await WaitFor(() => panel.Enable.IsEnabled);
        Console.WriteLine("PASS: hidden app, independent live captions, shared desktop, restore state and stable URL");
    }

    private static async Task WaitFor(Func<bool> ready, int ms = 4500)
    {
        var sw = Stopwatch.StartNew();
        while (!ready())
        {
            if (sw.ElapsedMilliseconds > ms) throw new TimeoutException("Waiting for browser output state");
            await Task.Delay(20);
        }
    }

    private static async Task<byte[]> Receive(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(7000);
        byte[] bytes = new byte[256 * 1024];
        while (true)
        {
            int size = 0;
            ValueWebSocketReceiveResult part;
            do
            {
                part = await socket.ReceiveAsync(bytes.AsMemory(size), timeout.Token);
                size += part.Count;
            } while (!part.EndOfMessage);
            if (part.MessageType == WebSocketMessageType.Text) continue;
            Check(part.MessageType == WebSocketMessageType.Binary, "closed early");
            return bytes[..size];
        }
    }

    private static int Inspect(byte[] data)
    {
        using var file = new MemoryStream(data);
        var png = new PngBitmapDecoder(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Check(png.PixelWidth == 1280 && png.PixelHeight == 320, "unexpected dimensions");
        var rgba = new FormatConvertedBitmap(png, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[1280 * 320 * 4];
        rgba.CopyPixels(pixels, 1280 * 4, 0);
        int count = 0, left = 1280, right = 0;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] == 0) continue;
            count++;
            int x = i / 4 % 1280;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        Check(count is > 300 and < 100000 && pixels[3] == 0 && pixels[^1] == 0, "missing alpha channel or empty image");
        return right - left + 1;
    }
}
