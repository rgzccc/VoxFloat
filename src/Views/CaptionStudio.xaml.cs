using VoxFloat.Captions;

namespace VoxFloat.Views;

public partial class CaptionStudio : UserControl
{
    private Preferences _prefs = new();
    private bool _syncing = true, _busy;
    internal event Action? Edited, Done, PreviewExit, OpenWords, PageChanged;
    internal event Action<bool>? PreviewVolume;
    internal bool ColorPickerOpen => FirstColor.Picker.IsOpen || LastColor.Picker.IsOpen || Stroke.Picker.IsOpen;
    internal bool SpeechSelected => SpeechTab.IsChecked == true;
    private static readonly string[] StyleIds = ["classic", "floating", "pulse", "bubble", "comic"];

    public CaptionStudio()
    {
        InitializeComponent();
        StyleMenu.ItemsSource = new[] { "经典", "灵动 3D", "重音", "气泡", "漫画" };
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
        StyleMenu.SelectedIndex = Array.IndexOf(StyleIds, p.StyleId);
        Effects.IsChecked = p.WordEffects;
        Spread.Value = p.Spread * 100;
        Burst.Value = p.BurstSpeed * 100;
        Gravity.Value = p.Gravity * 100;
        Follow.IsChecked = p.FollowMouse;
        VoiceSize.IsChecked = p.VoiceSize;
        Growth.Value = p.VoiceGrowth * 100;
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
        _prefs.WordEffects = Effects.IsChecked == true;
        _prefs.Spread = Spread.Value / 100;
        _prefs.BurstSpeed = Burst.Value / 100;
        _prefs.Gravity = Gravity.Value / 100;
        _prefs.FollowMouse = Follow.IsChecked == true;
        _prefs.VoiceSize = VoiceSize.IsChecked == true;
        _prefs.VoiceGrowth = Growth.Value / 100;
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
        var style = CaptionStyle.From(_prefs);
        Backplate.IsEnabled = style is not PanelStyle;
        Backplate.Content = Backplate.IsEnabled ? "深色半透明底板" : "当前样式自带底板";
        Forces.Visibility = _prefs.Animated ? Visibility.Visible : Visibility.Collapsed;
        MotionInfo.Visibility = _prefs.Animated ? Visibility.Collapsed : Visibility.Visible;
        (MotionTitle.Text, MotionDescription.Text) = _prefs.StyleId switch
        {
            "pulse" => ("斜向入场 · 快速散开", "加重立体字和句尾语气。词库中的高亮词会保留专属颜色，确认后再做短促的重音动作。"),
            "bubble" => ("弹性展开 · 向上飘散", "气泡随文字宽度伸展，确认后的整句一起上浮。在多人房间中，每个人有独立的气泡。"),
            "comic" => ("切角对白 · 横向滑出", "名牌和文字同步进入。在房间中，名牌会换成说话人的昵称。"),
            _ => ("直接出现 · 轻柔淡出", "适合长时间阅读。关闭词条与重音效果后，所有文字使用相同的配色。")
        };
        Follow.IsEnabled = style.SupportsPointer && !_prefs.GameMode;
        TestExit.IsEnabled = !_busy;
        TestExit.Content = _prefs.Animated ? "试播散落" : "试播退场";
        TestVolume.IsEnabled = !_busy && _prefs.VoiceSize;
        GrowthRow.IsEnabled = _prefs.VoiceSize;
        GrowthRow.Opacity = _prefs.VoiceSize ? 1 : .48;
        GrowthValue.Text = $"+{_prefs.VoiceGrowth * 100:0}%";
        if (!_prefs.VoiceSize) VoiceMeter.Set(-60);
        VoiceMeter.Visibility = _prefs.VoiceSize ? Visibility.Visible : Visibility.Hidden;
        Follow.ToolTip = _prefs.GameMode ? "游戏兼容模式已暂停指针跟随。" : !style.SupportsPointer ?
            "灵动 3D 和重音支持指针跟随。" : "移动鼠标，预览和桌面字幕会向指针轻轻倾斜。";
        LineLimitValue.Text = $"{_prefs.MaxChars} 字";
        PauseValue.Text = $"{_prefs.PauseSeconds:0.00} s";
        DurationValue.Text = $"{_prefs.MaxSeconds:0.0} s";
        bool local = _prefs.Cloud == null;
        Beam.IsEnabled = Fast.IsEnabled = Intonation.IsEnabled = local;
        IntonationNote.Text = local ? "结合音高、音量、时长和用词判断语气。\n例如「嗯——」「真的吗？！」。"
            : "云端自动预测标点。识别模式和语气标点仅用于本地模型。";
        TimingHint.Text = _busy ? "连续时长和每行上限实时生效。其他识别设置下次开始时生效。" :
            !local ? (_prefs.CloudTerms ? "云端热词已开启，录音模板留在本机。" : "云端热词已关闭，仍在本机纠正文字。") :
            _prefs.Accurate && Audio.ModelCatalog.Resolve(_prefs.ModelId).BuiltIn
                ? "热词增强可提高专名的识别机会。" : "可用拼音、个人录音和关键词检测。";
    }

    private void SelectMotion(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || StyleMenu.SelectedIndex < 0) return;
        _syncing = true;
        _prefs.SelectStyle(StyleIds[StyleMenu.SelectedIndex]);
        LoadPaint(_prefs);
        _syncing = false;
        Apply();
        PageChanged?.Invoke();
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
        else if (MotionTab.IsChecked == true) LoadMotion(new() { StyleId = _prefs.StyleId });
        else
        {
            var reset = new Preferences();
            CaptionPaint.Default(_prefs.StyleId).Apply(reset);
            LoadPaint(reset);
        }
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

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        Apply();
        if (!_busy && _prefs.VoiceSize && (sender == VoiceSize || sender == Growth))
            PreviewVolume?.Invoke(sender == VoiceSize);
    }

    private void TryVolume(object sender, RoutedEventArgs e) => PreviewVolume?.Invoke(true);
    private void Finish(object sender, RoutedEventArgs e) => Done?.Invoke();
    private void TryExit(object sender, RoutedEventArgs e) => PreviewExit?.Invoke();
    private void EditWords(object sender, RoutedEventArgs e) => OpenWords?.Invoke();
}
