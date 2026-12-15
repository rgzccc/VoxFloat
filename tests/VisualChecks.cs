using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VoxFloat;
using VoxFloat.Views;
using VoxFloat.Captions;
using VoxFloat.Rooms;

internal static class VisualChecks
{
    internal static Application CreateTestApplication() => new()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown,
        Resources = new ResourceDictionary { Source = new Uri("/VoxFloat;component/Views/Theme.xaml", UriKind.Relative) }
    };

    public static void Run()
    {
        var app = CreateTestApplication();
        BoardClockChecks();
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
        foreach (var button in new[] { main.Pulse, main.Bubble, main.Comic, main.Floating })
        {
            button.IsChecked = true;
            surface.Frame(surface.Scene.LastUpdate + 1);
            Save(root, (string)button.Tag);
        }
        RoomScreens(main, root);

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

    private static void BoardClockChecks()
    {
        var local = new CaptionSurface();
        var board = new CaptionBoard();
        board.Children.Add(local);
        var prefs = new Preferences();
        prefs.SelectStyle("bubble");
        board.SetPeople([new(1, "我"), new(2, "星")], 1, new HashSet<int>(), prefs, 0);
        local.Feed(new("第一句", true), 0);
        local.Feed(new("第二句", false), .1);
        if (local.Scene.Phrases.Single().Text != "第二句" || !local.AdvanceIfDue(1) || local.AdvanceIfDue(1.1))
            throw new Exception("A resting bubble should draw once after a delayed frame");
        var look = RoomLook.From(prefs);
        board.Receive(2, RoomCaption.Create(1, 1, new("临时文字", false), look), 1.2);
        board.Frame(2);
        if (Math.Abs(board.NextFrameAt(2) - 19.2) > 1e-4 || local.AdvanceIfDue(2.1))
            throw new Exception("Resting speakers are still repainting");
        board.Frame(19.3);
        var remote = (CaptionSurface)board.Children[1];
        if (remote.HasText || !local.HasText || !double.IsPositiveInfinity(board.NextFrameAt(19.3)))
            throw new Exception("Stalled peer did not expire independently");
        Console.WriteLine("PASS: independent drawing clocks, late landing, idle suspension and partial expiry");
    }

    private static void RoomScreens(MainWindow main, FrameworkElement root)
    {
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Click(main.RoomButton);
        var panel = main.RoomView;
        Save(root, "room");
        panel.JoinTab.IsChecked = true;
        panel.NameField.Text = "小夏";
        panel.InviteField.Text = "bad code";
        Click(panel.ActionButton);
        if (!panel.Notice.Text.Contains("邀请")) throw new Exception("Invalid invite not rejected");
        Save(root, "join");
        panel.Update(new(), new("roster", 1, [new(1, "小夏"), new(2, "NOVA"), new(3, "夜航星"), new(4, "Mira")]),
            "preview", new HashSet<int> { 4 }, true, false, true);
        Save(root, "members");
        panel.Update(new(), null, null, new HashSet<int>(), false, false, false);
        Click(panel.TrialButton);
        double now = main.Preview.Scene.LastUpdate;
        main.PreviewBoard.Frame(now + .9);
        if (main.PreviewBoard.Lanes != 4) throw new Exception("Missing participant");
        if (!main.PreviewBoard.Children.OfType<CaptionSurface>().All(s => s.HasText)) throw new Exception("Empty lane");
        Save(root, "four");
        File.Copy(".work/screens/four.png", "docs/four.png", true);
        DemoGif.ExportRoom(main.Stage, main.PreviewBoard, main.Preview, () => Click(main.ReplayButton));
        main.Classic.IsChecked = true;
        main.Floating.IsChecked = true;
        if (main.PreviewBoard.Lanes != 1) throw new Exception("Participants still visible");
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
        studio.StyleMenu.SelectedIndex = 0;
        Require(main.Classic.IsChecked == true && studio.Forces.Visibility == Visibility.Collapsed && !studio.Follow.IsEnabled, "classic controls");
        studio.StyleMenu.SelectedIndex = 3;
        surface.Frame(surface.Scene.LastUpdate + 1);
        Save(root, "bubble-motion");
        studio.StyleMenu.SelectedIndex = 1;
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
        var library = main.DictionaryPanel;
        Save(root, "words");
        Click(library.NewEntry);
        Click(library.SaveButton);
        Require(library.Message.Text.Contains("显示词") && main.Curtain.Visibility == Visibility.Visible, "validation");
        library.Display.Text = "Nova";
        library.Aliases.Text = "no va | 诺瓦";
        library.TermEffect.SelectedIndex = 2;
        Click(library.ReplayTerm);
        library.TermPreview.Frame(.85);
        Require(library.TermPreview.Scene.Phrases.Single().Letters.All(l => l.Effect == VoxFloat.Vocabulary.WordEffect.Rainbow),
            "effect preview");
        Save(root, "term");
        File.Copy(".work/screens/term.png", "docs/term.png", true);
        Click(library.SaveButton);
        Require(library.Rows.Items.Count == 8, "save term");
        Click(library.FinishButton);
        Require(main.Curtain.Visibility == Visibility.Collapsed, "close library");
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
