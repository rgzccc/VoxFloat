using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VoxFloat;
using VoxFloat.Audio;
using VoxFloat.Captions;

internal static class VisualChecks
{
    public static void Run()
    {
        var app = new App();
        app.InitializeComponent();
        var main = new MainWindow(snapshot: true)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false
        };
        main.Show();
        main.UpdateLayout();
        Directory.CreateDirectory(".work/screens");
        var root = (FrameworkElement)main.FindName("Root");
        var surface = (CaptionSurface)main.FindName("Preview");
        Save(root, "main");
        DemoGif.Export((FrameworkElement)main.FindName("Stage"), surface);
        File.Copy(".work/screens/main.png", "docs/main.png", true);

        surface.Clear();
        surface.Feed(new("听，星星在说话。", true), 0);
        var at = surface.Scene.Phrases[0].FallAt;
        surface.Frame(.31);
        Save(root, "arrival");
        surface.Frame(at + .47);
        Save(root, "fall");
        surface.Frame(at + .68);
        Save(root, "scatter");
        ((RadioButton)main.FindName("Classic")).IsChecked = true;
        ((RadioButton)main.FindName("SystemSound")).IsChecked = true;
        ((Slider)main.FindName("FontSlider")).Value = 54;
        surface.Clear();
        surface.Feed(new("这是一条普通字幕  Hello world",false), 0);
        Save(root, "classic");
        ((Button)main.FindName("SettingsButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Save(root, "settings");
        main.Close();
        Console.WriteLine("UI renders complete.");
        app.Shutdown();
    }

    public static void Save(FrameworkElement root, string name)
    {
        Directory.CreateDirectory(".work/screens");
        root.UpdateLayout();
        int w = (int)root.ActualWidth, h = (int)root.ActualHeight;
        Console.WriteLine($"{name} {w} x {h}");
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var writer = new PngBitmapEncoder();
        writer.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create($".work/screens/{name}.png");
        writer.Save(output);
    }
}
