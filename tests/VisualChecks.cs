using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VoxFloat;
using VoxFloat.Views;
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
        StudioChecks(main, root, surface);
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

    private static void StudioChecks(MainWindow main, FrameworkElement root, CaptionSurface surface)
    {
        static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("Studio: " + message);
        }
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var studio = main.Studio;
        Click(main.StyleButton);
        root.UpdateLayout();
        Require(studio.PaintPage.Visibility == Visibility.Visible && studio.Visibility == Visibility.Visible && main.Footer.Visibility == Visibility.Collapsed, "appearance page");
        Save(root, "studio");
        File.Copy(".work/screens/studio.png", "docs/studio.png", true);
        Require(studio.FirstColor.Value == new Preferences().PrimaryColor && !studio.ColorPickerOpen, "default palette");
        studio.Solid.IsChecked = true;
        Require(!studio.BlendRow.IsEnabled && studio.LastColor.Visibility == Visibility.Collapsed, "solid fill");
        studio.FirstColor.Hex.Text = "#57CAFF";
        Require(main.ColorChip.Fill is SolidColorBrush solid && solid.Color == Color.FromRgb(87,202,255), "live input");
        studio.FirstColor.Hex.Text = "#x";
        Require(studio.FirstColor.Value == "#57CAFF", "invalid input");
        studio.FirstColor.Hex.Text = "#57CAFF";
        studio.Horizontal.IsChecked = true;
        Click(studio.Swap);
        studio.Outline.Value = 2;
        studio.Blend.Value = 0;
        Require(studio.LastColor.Value == "#57CAFF" && main.ColorChip.Fill is LinearGradientBrush
            { EndPoint.X: 1, EndPoint.Y: 0 } brush && brush.GradientStops.All(stop => stop.Offset == .5), "horizontal split");
        Click((Button)studio.Presets.Children[0]);
        studio.MotionTab.IsChecked = true;
        studio.Follow.IsChecked = true;
        Click(studio.Follow);
        studio.Spread.Value = 145;
        studio.Burst.Value = 120;
        studio.Gravity.Value = 75;
        Require(studio.MotionPage.Visibility == Visibility.Visible && studio.TestExit.IsEnabled, "animated controls");
        surface.SetPointer(new Vector(-.85, .72));
        Require(surface.PointerMoving, "mouse following");
        for (int i = 0; i < 40; ++i) surface.Frame(10 + i / 60.0);
        Require(!surface.PointerMoving, "idle");
        Save(root, "motion");
        Click(studio.TestExit);
        var phrase = surface.Scene.Phrases.Single();
        Require(phrase.Confirmed != null && phrase.Motion == new FallSettings(1.45, 1.2, .75), "motion settings");
        studio.Enable3D.IsChecked = false;
        Click(studio.Enable3D);
        Require(main.Classic.IsChecked == true && !studio.Forces.IsEnabled && !studio.Follow.IsEnabled, "classic controls");
        studio.Enable3D.IsChecked = true;
        Click(studio.Enable3D);
        Click(studio.DoneButton);
        Require(main.Footer.Visibility == Visibility.Visible && studio.Visibility == Visibility.Collapsed, "exit studio");
        Click(main.SpeechButton);
        studio.LineLimit.Value = 10;
        Require(studio.Beam.IsChecked == true, "multi-candidate default");
        studio.Fast.IsChecked = true;
        studio.Pause.Value = .45;
        studio.Duration.Value = 4;
        studio.SetBusy(true);
        Require(studio.SpeechPage.Visibility == Visibility.Visible && !studio.TestExit.IsEnabled, "session mode");
        studio.SetBusy(false);
        surface.Clear();
        surface.Feed(new("嗯——你听见了吗？星星在跟我们说话。", false), 0);
        surface.Frame(1);
        Save(root, "speech");
        Click(studio.Corrections);
        main.WordList.Text = "格式错误";
        Click(main.SaveWords);
        Require(main.WordError.Text.Length > 0 && main.Curtain.Visibility == Visibility.Visible, "validation");
        main.WordList.Text = "浮岩=浮言";
        Click(main.SaveWords);
        Require(main.Curtain.Visibility == Visibility.Collapsed, "save rules");
        Click(studio.DoneButton);
        Click(main.SpeechButton);
        Require(studio.Fast.IsChecked == true && studio.LineLimit.Value == 10 && studio.Duration.Value == 4
            && Math.Abs(studio.Pause.Value - .45) < 1e-5, "retain recognition settings");
        studio.LineLimit.Value = 18;
        Click(studio.DoneButton);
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
