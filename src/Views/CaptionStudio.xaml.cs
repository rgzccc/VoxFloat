using VoxFloat.Captions;

namespace VoxFloat.Views;

public partial class CaptionStudio : UserControl
{
    private Preferences _prefs = new();
    private bool _syncing = true, _busy;
    internal event Action? Edited, Done, PreviewExit, OpenWords, PageChanged;
    internal bool ColorPickerOpen => FirstColor.Picker.IsOpen || LastColor.Picker.IsOpen || Stroke.Picker.IsOpen;
    internal bool SpeechSelected => SpeechTab.IsChecked == true;

    public CaptionStudio()
    {
        InitializeComponent();
        FontsList.ItemsSource = new[] { "微软雅黑", "等线", "黑体" };
        foreach (var field in new[] { FirstColor, LastColor, Stroke })
            field.Edited += _ => Apply();
        AddPreset("霓虹", new());
        AddPreset("月白", new() { FillMode = "solid", PrimaryColor = "#FFFFFF", OutlineColor = "#23223E", OutlineWidth = 2, LightFace = false });
        AddPreset("晴空", new() { FillMode = "horizontal", PrimaryColor = "#80EEFE", SecondaryColor = "#AE9AFF", OutlineColor = "#222650", OutlineWidth = 2 });
        AddPreset("落日", new() { PrimaryColor = "#FFE58E", SecondaryColor = "#FF7588", Blend = .4, OutlineColor = "#402541", OutlineWidth = 1.6 });
    }

    private void AddPreset(string name, Preferences colors)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock {
            Text = "Aa", FontSize = 23, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI"),
            TextAlignment = TextAlignment.Center, Foreground = Swatch(colors)
        });
        content.Children.Add(new TextBlock {
            Text = name, FontSize = 12, TextAlignment = TextAlignment.Center, Foreground = Brushes.White,
            Margin = new Thickness(0, 2, 0, 0)
        });
        var button = new Button {
            Content = content, Background = new SolidColorBrush(Color.FromRgb(52, 57, 89)),
            Margin = new Thickness(4, 3, 4, 4), Padding = new Thickness(0), ToolTip = "应用" + name + "配色和字重"
        };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => SetPaint(colors);
        Presets.Children.Add(button);
    }

    internal static Brush Swatch(Preferences p) =>
        GlyphCache.CreateFill(p.FillMode, p.PrimaryColor, p.SecondaryColor, p.Blend);

    internal void Open(Preferences prefs, bool speech, bool busy)
    {
        _prefs = prefs;
        _busy = busy;
        _syncing = true;
        LoadPaint(prefs);
        LoadMotion(prefs);
        LoadSpeech(prefs);
        (speech ? SpeechTab : PaintTab).IsChecked = true;
        _syncing = false;
        UpdateLabels();
    }

    internal void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateLabels();
    }

    private void LoadPaint(Preferences p)
    {
        (p.FillMode switch { "solid" => Solid, "horizontal" => Horizontal, _ => Vertical }).IsChecked = true;
        FirstColor.Value = p.PrimaryColor;
        LastColor.Value = p.SecondaryColor;
        Stroke.Value = p.OutlineColor;
        Blend.Value = p.Blend * 100;
        Outline.Value = p.OutlineWidth;
        (p.LightFace ? Regular : BoldFace).IsChecked = true;
        FontsList.SelectedIndex = p.Typeface;
        Backplate.IsChecked = p.Backplate;
    }

    private void LoadMotion(Preferences p)
    {
        Enable3D.IsChecked = p.Animated;
        Spread.Value = p.Spread * 100;
        Burst.Value = p.BurstSpeed * 100;
        Gravity.Value = p.Gravity * 100;
        Follow.IsChecked = p.FollowMouse;
    }

    private void LoadSpeech(Preferences p)
    {
        LineLimit.Value = p.MaxChars;
        Pause.Value = p.PauseSeconds;
        Duration.Value = p.MaxSeconds;
        (p.Accurate ? Beam : Fast).IsChecked = true;
        Intonation.IsChecked = p.Intonation;
    }

    private void Apply()
    {
        if (_syncing) return;
        _prefs.FillMode = Solid.IsChecked == true ? "solid" : Horizontal.IsChecked == true ? "horizontal" : "vertical";
        _prefs.PrimaryColor = FirstColor.Value;
        _prefs.SecondaryColor = LastColor.Value;
        _prefs.OutlineColor = Stroke.Value;
        _prefs.Blend = Math.Round(Blend.Value / 100, 2);
        _prefs.OutlineWidth = Math.Round(Outline.Value, 1);
        _prefs.LightFace = Regular.IsChecked == true;
        _prefs.Typeface = FontsList.SelectedIndex;
        _prefs.Backplate = Backplate.IsChecked == true;
        if (_prefs.Animated != Enable3D.IsChecked) _prefs.Animated = Enable3D.IsChecked == true;
        _prefs.Spread = Spread.Value / 100;
        _prefs.BurstSpeed = Burst.Value / 100;
        _prefs.Gravity = Gravity.Value / 100;
        _prefs.FollowMouse = Follow.IsChecked == true;
        _prefs.MaxChars = (int)LineLimit.Value;
        _prefs.PauseSeconds = Math.Round(Pause.Value, 2);
        _prefs.MaxSeconds = Duration.Value;
        _prefs.Accurate = Beam.IsChecked == true;
        _prefs.Intonation = Intonation.IsChecked == true;
        UpdateLabels();
        Edited?.Invoke();
    }

    private void UpdateLabels()
    {
        bool single = _prefs.FillMode == "solid";
        ColorLabel.Text = _prefs.FillMode switch { "solid" => "字色", "horizontal" => "左 / 右", _ => "上 / 下" };
        Swap.Visibility = LastColor.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumnSpan(FirstColor, single ? 3 : 1);
        BlendRow.IsEnabled = !single;
        BlendRow.Opacity = single ? .45 : 1;
        BlendValue.Text = single ? "—" : $"{_prefs.Blend * 100:0}%";
        OutlineValue.Text = _prefs.OutlineWidth == 0 ? "无" : $"{_prefs.OutlineWidth:0.0} px";
        SpreadValue.Text = $"{_prefs.Spread:0.00}×";
        BurstValue.Text = $"{_prefs.BurstSpeed:0.00}×";
        GravityValue.Text = $"{_prefs.Gravity:0.00}×";
        Forces.IsEnabled = Follow.IsEnabled = _prefs.Animated;
        Forces.Opacity = _prefs.Animated ? 1 : .45;
        TestExit.IsEnabled = _prefs.Animated && !_busy;
        TiltHint.Text = !_prefs.Animated ? "开启灵动 3D 后，可以调整散落和倾斜效果。" :
            "在预览区移动鼠标，字幕会轻轻向指针倾斜。桌面字幕也会跟随，仍可点击下方窗口。";
        LineLimitValue.Text = $"{_prefs.MaxChars} 字";
        PauseValue.Text = $"{_prefs.PauseSeconds:0.00} s";
        DurationValue.Text = $"{_prefs.MaxSeconds:0} s";
        TimingHint.Text = _busy ? "排版实时更新，识别设置与纠正词在下次开始时生效。" :
            "给人名、术语等常见误听添加替换规则。";
    }

    private void SetPaint(Preferences preset)
    {
        _syncing = true;
        preset.Typeface = _prefs.Typeface;
        preset.Backplate = _prefs.Backplate;
        LoadPaint(preset);
        _syncing = false;
        Apply();
    }

    private void SwapColors(object sender, RoutedEventArgs e)
    {
        (FirstColor.Value, LastColor.Value) = (LastColor.Value, FirstColor.Value);
        Apply();
    }

    private void ResetPage(object sender, RoutedEventArgs e)
    {
        _syncing = true;
        if (SpeechSelected) LoadSpeech(new());
        else if (MotionTab.IsChecked == true) LoadMotion(new());
        else LoadPaint(new());
        _syncing = false;
        Apply();
    }

    private void TabChanged(object sender, RoutedEventArgs e)
    {
        PaintPage.Visibility = sender == PaintTab ? Visibility.Visible : Visibility.Collapsed;
        MotionPage.Visibility = sender == MotionTab ? Visibility.Visible : Visibility.Collapsed;
        SpeechPage.Visibility = sender == SpeechTab ? Visibility.Visible : Visibility.Collapsed;
        if (!_syncing) PageChanged?.Invoke();
    }

    private void Changed(object sender, RoutedEventArgs e) => Apply();
    private void Finish(object sender, RoutedEventArgs e) => Done?.Invoke();
    private void TryExit(object sender, RoutedEventArgs e) => PreviewExit?.Invoke();
    private void EditWords(object sender, RoutedEventArgs e) => OpenWords?.Invoke();
}
