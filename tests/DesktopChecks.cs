using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using VoxFloat;
using VoxFloat.Audio;
using VoxFloat.Desktop;
using NAudio.CoreAudioApi;
using NAudio.Wave;

internal static class DesktopChecks
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint hwnd, int index);
    static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
    }
    public static void Run()
    {
        // No StartRecording here. Only query the available endpoint formats.
        foreach (bool loopback in new[] { false, true })
        {
            var sources = DeviceEntry.Get(loopback);
            Console.WriteLine($"{(loopback ? "Render" : "Capture")} endpoints: {sources.Count - 1}");
            if (sources.Count == 1) continue;
            using var devices = new MMDeviceEnumerator();
            using var device = new Source(loopback,"").Open(devices);
            using WasapiCapture recorder = loopback ? new WasapiLoopbackCapture(device) : new WasapiCapture(device, false, 60);
            Console.WriteLine($"Mix format: {recorder.WaveFormat}");
            _ = new MonoConverter(recorder.WaveFormat);
        }

        var app = VisualChecks.CreateTestApplication();
        var main = new MainWindow(snapshot: true, testDesktop: true) { Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        main.Show();
        main.UpdateLayout();
        var root = (FrameworkElement)main.FindName("Root");
        var overlay = app.Windows.OfType<OverlayWindow>().Single();
        var handle = new WindowInteropHelper(overlay).Handle;
        bool PassThrough() => (GetWindowLong(handle, -20) & 0x08000020) == 0x08000020;
        var demo = (Button)main.FindName("DemoButton");
        demo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        overlay.UpdateLayout();
        Check(overlay.IsVisible && PassThrough() && overlay.Topmost, "overlay topmost, non-activating and click-through");
        Check(overlay.Live.HasText, "no desktop preview");
        double birth = overlay.Live.Scene.Phrases.Single().Letters[0].Birth;
        Console.WriteLine($"First letter {birth:0.00}s");
        overlay.Live.Frame(birth + 1.2);
        VisualChecks.Save(overlay.Live, "overlay");
        Check(new System.IO.FileInfo(".work/screens/overlay.png").Length > 3000, "empty desktop render");
        main.StyleButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        main.Studio.MotionTab.IsChecked = true;
        main.Studio.VoiceSize.IsChecked = true;
        main.Studio.VoiceSize.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        main.Studio.Growth.Value = 40;
        demo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        double start = overlay.Live.Scene.LastUpdate;
        for (int i = 1; i <= 44; ++i)
        {
            main.PreviewBoard.Frame(start + i / 60d);
            overlay.Board.Frame(start + i / 60d);
        }
        VisualChecks.Save(overlay.Live, "overlay-volume");
        Check(PassThrough() && overlay.Live.Scene.Phrases.Single().PaintedScale.M11 > 1.34 &&
            Math.Abs(main.Preview.VoicePower - overlay.Live.VoicePower) < .01, "volume on both surfaces");
        main.Studio.VoiceSize.IsChecked = false;
        main.Studio.VoiceSize.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(overlay.Live.VoicePower == 0 && main.Preview.VoicePower == 0, "live toggle clears both surfaces");
        main.Studio.DoneButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Console.WriteLine("PASS: synced desktop and preview volume motion, live toggle and click-through");
        overlay.SetVisibility(false);
        Check(!overlay.IsVisible, "hide without stopping");
        overlay.SetVisibility(true);
        overlay.TogglePlacement();
        Check(!PassThrough() && overlay.IsVisible, "interactive placement");
        overlay.TogglePlacement();
        Check(PassThrough(), "lock placement");
        overlay.Live.Clear();
        overlay.UpdateVisibility();
        Check(!overlay.IsVisible, "empty overlay visible");
        main.RoomButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        main.RoomView.TrialButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(main.PreviewBoard.Lanes == 4 && !overlay.IsVisible, "offline room preview");
        demo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        overlay.UpdateLayout();
        overlay.Board.Frame(overlay.Live.Scene.LastUpdate + 1);
        VisualChecks.Save(overlay.Board, "trial-overlay");
        Check(overlay.Board.Lanes == 4 && overlay.Board.Rows == 2 && overlay.IsVisible && PassThrough(), "four speakers on desktop");
        main.Classic.IsChecked = true;
        Check(overlay.Board.Lanes == 1 && !overlay.IsVisible, "offline trial cleanup");
        ((Button)main.FindName("SettingsButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(((StackPanel)main.FindName("Shortcuts")).Children.Count == 4, "hotkeys not constructed");
        VisualChecks.Save(root, "native-options");
        main.GameMode.IsChecked = true;
        main.GameMode.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(main.Shortcuts.Children.Count == 0 && main.LaunchKeys.Visibility == Visibility.Collapsed && !main.KeysEnabled.IsEnabled, "compatibility mode");
        main.GameMode.IsChecked = false;
        main.GameMode.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(main.Shortcuts.Children.Count == 4 && main.KeysEnabled.IsEnabled, "re-register shortcuts");
        Console.WriteLine("PASS: native window lifecycle, topmost, visibility, placement, click-through, tray and hotkey setup");
        app.Shutdown();
    }
}
