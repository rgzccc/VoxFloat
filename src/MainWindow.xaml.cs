using System.ComponentModel;
using System.Windows.Shapes;
using VoxFloat.Audio;
using VoxFloat.Captions;
using VoxFloat.Desktop;

namespace VoxFloat;

public partial class MainWindow : Window
{
    private const string Example = "听，星星在说话。";
    private const string ReadyText = "中文 / English   ·   本地离线识别";
    private readonly Preferences _prefs;
    private readonly OverlayWindow? _overlay;
    private ShellControls? _shell;
    private readonly Queue<string> _lines = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _frames = new(DispatcherPriority.Render);
    private readonly DispatcherTimer _levels = new() { Interval = TimeSpan.FromMilliseconds(95) };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly bool _snapshot;
    private bool _ready, _syncDevice, _quitting, _allowClose, _trayHinted, _playing;
    private double _stillAfter;
    private double _level = -75;
    private string _deviceName = "";
    private LiveSession? _session;
    private CancellationTokenSource? _stop;
    private Task? _running;
    private double Now => _clock.Elapsed.TotalSeconds;
    private bool Busy => _stop != null;

    public MainWindow() : this(false) { }

    internal MainWindow(bool snapshot)
    {
        _snapshot = snapshot;
        _prefs = snapshot ? new() : Preferences.Load();
        InitializeComponent();
        if (!snapshot)
        {
            var work = SystemParameters.WorkArea;
            if (work.Width < Width + 20 || work.Height < Height + 20)
            {
                var scale = Math.Min((work.Width - 16) / Width, (work.Height - 16) / Height);
                Width *= scale;
                Height *= scale;
                Root.LayoutTransform = new ScaleTransform(scale, scale);
            }
            _overlay = new OverlayWindow(_prefs);
            _overlay.Positioned += ScheduleSave;
        }
        Preview.Preview = true;
        _frames.Tick += Frame;
        _levels.Tick += Measure;
        _save.Tick += (_, _) => { _save.Stop(); Save(); };
        SystemSound.IsChecked = _prefs.SystemAudio;
        Microphone.IsChecked = !_prefs.SystemAudio;
        Classic.IsChecked = !_prefs.Animated;
        Floating.IsChecked = _prefs.Animated;
        FontSlider.Value = _prefs.Size;
        HoldSlider.Value = _prefs.Hold;
        FontsList.ItemsSource = new[] { "微软雅黑", "等线", "黑体" };
        FontsList.SelectedIndex = _prefs.Typeface;
        Saver.IsChecked = _prefs.Saver;
        Backplate.IsChecked = _prefs.Backplate;
        ToTray.IsChecked = _prefs.TrayOnClose;
        BuildSwatches();
        IdleStatus();
        ListDevices();
        _ready = true;
        ApplyStyle();
        ExampleStill(!snapshot);
        if (!snapshot)
        {
            SourceInitialized += InitShell;
            ContentRendered += (_, _) =>
            {
                if (!Busy && !_playing) ExampleStill(true);
            };
            Closing += OnClosing;
        }
    }

    private void InitShell(object? sender, EventArgs args)
    {
        _shell = new(this, RestoreWindow, Toggle, ToggleVisible, Placement, Quit);
        Bind('S', "开始 / 停止识别", Toggle);
        Bind('H', "显示 / 隐藏桌面字幕", ToggleVisible);
        Bind('L', "调整 / 锁定位置", Placement);
        Bind('C', "清除屏幕字幕", ClearAll);
    }

    private void Bind(char key, string label, Action action)
    {
        var registered = _shell!.Bind(key, action);
        var line = new Grid { Height = 29 };
        line.Children.Add(new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(new TextBlock {
            Text = (registered ? "" : "已占用   ") + $"Ctrl + Alt + {key}",
            FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource(registered ? "Muted" : "Accent")
        });
        Shortcuts.Children.Add(line);
        if (key == 'S' && !registered) LaunchKeys.Visibility = Visibility.Collapsed;
    }

    private void BuildSwatches()
    {
        string[] names = ["月白", "杏黄", "樱粉", "冰蓝", "丁香"];
        for (int i = 0; i < names.Length; i++)
        {
            int color = i;
            var button = new Button { Width = 26, Height = 26, Padding = new Thickness(0), ToolTip = names[i] };
            System.Windows.Automation.AutomationProperties.SetName(button, names[i]);
            var ring = new Border { CornerRadius = new CornerRadius(16), Width = 22, Height = 22,
                BorderThickness = new Thickness(1.6), Padding = new Thickness(1.3) };
            ring.Child = new Ellipse { Fill = GlyphCache.ColorBrush(GlyphCache.Palette[i]), StrokeThickness = .8,
                Stroke = GlyphCache.ColorBrush(i == 0 ? "#BBC3D6" : "#20121B52") };
            button.Content = ring;
            button.Click += (_, _) => { _prefs.Ink = color; ApplyStyle(); ScheduleSave(); };
            ColorsRow.Children.Add(button);
        }
    }

    private void ApplyStyle()
    {
        SizeLabel.Text = $"{_prefs.Size} px";
        DelayLabel.Text = $"{_prefs.Hold:0.0} s";
        for (int i = 0; i < ColorsRow.Children.Count; i++)
        {
            var ring = (Border)((Button)ColorsRow.Children[i]).Content;
            ring.BorderBrush = i == _prefs.Ink ? (Brush)FindResource("Accent") : Brushes.Transparent;
        }
        double now = Now;
        Preview.Configure(_prefs, now);
        _overlay?.Live.Configure(_prefs, now);
        _overlay?.Align();
        if (_playing || Busy || _overlay?.Live.HasText == true) Wake();
    }

    private void ChangeStyle(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _prefs.Animated = Floating.IsChecked == true;
        ApplyStyle();
        ScheduleSave();
        if (!Busy) ExampleStill(true);
    }

    private void Tune(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        _prefs.Size = (int)FontSlider.Value;
        _prefs.Hold = Math.Round(HoldSlider.Value, 1);
        ApplyStyle();
        ScheduleSave();
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        _prefs.TrayOnClose = ToTray.IsChecked == true;
        _prefs.Saver = Saver.IsChecked == true;
        _prefs.Backplate = Backplate.IsChecked == true;
        ApplyStyle();
        ScheduleSave();
    }

    private void FontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _prefs.Typeface = FontsList.SelectedIndex;
        ApplyStyle();
        ScheduleSave();
    }

    private void ChangeSource(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _prefs.SystemAudio = SystemSound.IsChecked == true;
        IdleStatus();
        ListDevices();
        ScheduleSave();
    }

    private void ListDevices()
    {
        _syncDevice = true;
        try
        {
            var devices = _snapshot ? [new DeviceEntry("", "跟随系统默认设备")] : DeviceEntry.Get(_prefs.SystemAudio);
            if (!devices.Any(d => d.Id == _prefs.ActiveDevice))
            {
                devices.Add(new(_prefs.ActiveDevice, "原设备已断开，请重新选择"));
                Status("设备未连接", "请连接原设备或选择其他设备。", true);
            }
            Device.ItemsSource = devices;
            Device.SelectedValue = _prefs.ActiveDevice;
            Device.ToolTip = (Device.SelectedItem as DeviceEntry)?.Name;
        }
        catch (Exception ex) { Status("无法获取设备", ex.Message, true); }
        finally { _syncDevice = false; }
    }

    private void DeviceChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncDevice || Device.SelectedItem is not DeviceEntry device) return;
        _prefs.ActiveDevice = device.Id;
        Device.ToolTip = device.Name;
        ScheduleSave();
        IdleStatus();
    }
    private void RefreshDevices(object sender, RoutedEventArgs e) { IdleStatus(); ListDevices(); }

    private void StageResize(object sender, SizeChangedEventArgs e) =>
        Stage.Clip = new RectangleGeometry(new Rect(e.NewSize), 16, 16);

    // The preview holds a static sample until the user requests a full playback.
    private void ExampleStill(bool animate)
    {
        Preview.Clear();
        _playing = false;
        var t = Now;
        Preview.Feed(new(Example, false), animate ? t : t - 2);
        Preview.Frame(t);
        _stillAfter = animate ? t + .85 : t;
        if (animate) Wake();
    }

    private void Demo(bool desktop)
    {
        if (Busy) return;
        ClearAll();
        _playing = true;
        double now = Now;
        Preview.Feed(new(Example, true), now);
        if (desktop)
        {
            if (_overlay!.Positioning) _overlay.TogglePlacement();
            _overlay.SetVisibility(true);
            _overlay.Live.Feed(new(Example, true), now);
            _overlay.UpdateVisibility();
            SyncButtons();
        }
        Wake();
    }

    private void Replay(object sender, RoutedEventArgs e) => Demo(false);
    private void DesktopDemo(object sender, RoutedEventArgs e) => Demo(true);

    private void ClearAll()
    {
        _playing = false;
        Preview.Clear();
        _overlay?.Live.Clear();
        _overlay?.UpdateVisibility();
        _frames.Stop();
    }

    private void Wake()
    {
        _frames.Interval = TimeSpan.FromMilliseconds(_prefs.Saver ? 33 : 16);
        _frames.Start();
    }

    private void Frame(object? sender, EventArgs args)
    {
        double now = Now;
        Preview.Frame(now);
        if (_overlay is { Live.HasText: true })
        {
            _overlay.Live.Frame(now);
            _overlay.UpdateVisibility();
        }
        if (_playing && !Preview.HasText) ExampleStill(false);
        if (!_playing && !Busy && !Preview.HasText && _overlay?.Live.HasText != true) ExampleStill(false);

        // Sleep between landing and release. A recognition update wakes us immediately.
        double next = double.PositiveInfinity;
        if (!Busy && !_playing && now < _stillAfter) next = now;
        foreach (var canvas in new[] { Preview, _overlay?.Live })
        {
            if (canvas == null) continue;
            if (_prefs.Animated && now - canvas.Scene.LastUpdate < .24) next = now;
            foreach (var phrase in canvas.Scene.Phrases)
            {
                if (_prefs.Animated && (phrase.Letters.Any(c => now < c.Birth + .41) ||
                    (phrase.Confirmed is double at && now < at + .2))) next = now;
                next = Math.Min(next, phrase.FallAt);
            }
        }
        if (double.IsPositiveInfinity(next)) _frames.Stop();
        else
        {
            double milliseconds = Math.Max(_prefs.Saver ? 33 : 16, (next - now) * 1000);
            if (Math.Abs(_frames.Interval.TotalMilliseconds - milliseconds) > 1)
                _frames.Interval = TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    private void StartStop(object sender, RoutedEventArgs e) => Toggle();
    private void Toggle()
    {
        if (_quitting) return;
        if (Busy)
        {
            _stop!.Cancel();
            Launch.IsEnabled = false;
            Status("正在收尾", "处理最后一句字幕…");
        }
        else if (!SpeechDecoder.Installed)
        {
            Status("缺少识别模型", "请将完整的 models 文件夹放到 VoxFloat.exe 旁。", true);
        }
        else _running = Listen();
    }

    private async Task Listen()
    {
        ClearAll();
        if (_overlay!.Positioning) _overlay.TogglePlacement();
        _stop = new CancellationTokenSource();
        SyncButtons();
        Status("正在连接音频设备", "中英双语   ·   本地处理，请稍候");
        string? error = null;
        var session = new LiveSession(new(_prefs.SystemAudio, _prefs.ActiveDevice), _prefs.Saver ? 1 : 2,
            t => Dispatcher.InvokeAsync(() => Receive(t)),
            name => Dispatcher.InvokeAsync(() =>
            {
                if (_stop is not { IsCancellationRequested: false }) return;
                _deviceName = name;
                _levels.Start();
                LiveStatus();
                _shell?.Hint("识别已开始 · " + name);
            }));
        _session = session;
        try { await session.RunAsync(_stop.Token); }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            _levels.Stop();
            _session = null;
            _stop.Dispose();
            _stop = null;
            _level = -75;
            Meter.Set(_level);
            Decibels.Text = "−∞ dB";
            SyncButtons();
            if (error != null)
            {
                ClearAll();
                Status("无法继续识别", error, true);
                _shell?.Hint(error);
            }
            else IdleStatus();
            if (!Preview.HasText) ExampleStill(false);
            Wake();
        }
    }

    private void Receive(Transcript result)
    {
        if (_quitting) return;
        var t = Now;
        Preview.Feed(result, t);
        _overlay!.Live.Feed(result, t);
        _overlay.UpdateVisibility();
        Wake();
        if (!result.Final) return;
        _lines.Enqueue(result.Text);
        if (_lines.Count > 100) _lines.Dequeue();
        if (HistoryPanel.IsVisible) FillHistory();
    }

    private void Measure(object? sender, EventArgs e)
    {
        if (_session == null) return;
        _level = Math.Max(_level - 5.5, 20 * Math.Log10(Math.Max(.0001, _session.Level)));
        _level = Math.Max(-75, _level);
        Meter.Set(_level);
        Decibels.Text = _level <= -60 ? "−∞ dB" : $"{_level:0} dB";
    }

    private void IdleStatus()
    {
        if (!SpeechDecoder.Installed) Status("缺少识别模型", "请检查应用旁的 models 文件夹。", true);
        else Status(_overlay?.Enabled == false ? "准备就绪 · 桌面字幕已隐藏" : "准备就绪", ReadyText);
    }
    private void LiveStatus() => Status(_overlay!.Enabled ? "正在识别" : "正在识别 · 桌面字幕已隐藏",
        (_prefs.SystemAudio ? "系统声音" : "麦克风") + "   ·   " + _deviceName);
    private void Status(string title, string detail, bool error = false)
    {
        StateLabel.Text = title;
        Detail.Text = detail;
        Detail.ToolTip = detail;
        StatusDot.Fill = GlyphCache.ColorBrush(error ? "#EF6249" : Busy ? "#5359FF" : "#18AF82");
    }

    private void SyncButtons()
    {
        Launch.IsEnabled = true;
        LaunchLabel.Text = Busy ? "停止识别" : "开始识别";
        LaunchIcon.Data = Geometry.Parse(Busy ? "M0 0 H12 V12 H0 Z" : "M1 1 L13 8 L1 15 Z");
        Launch.Background = Busy ? GlyphCache.ColorBrush("#363C58") : (Brush)FindResource("Indigo");
        Device.IsEnabled = Sources.IsEnabled = RefreshButton.IsEnabled = !Busy;
        ReplayButton.Visibility = DemoButton.Visibility = Busy ? Visibility.Collapsed : Visibility.Visible;
        ToggleVisibility.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        VisibleLabel.Text = _overlay!.Enabled ? "隐藏桌面字幕" : "显示桌面字幕";
        _shell?.Update(Busy, _overlay.Enabled);
    }

    private void HideCaptions(object sender, RoutedEventArgs e) => ToggleVisible();
    private void ToggleVisible()
    {
        _overlay!.SetVisibility(!_overlay.Enabled);
        SyncButtons();
        if (Busy) LiveStatus(); else IdleStatus();
        _shell?.Hint(_overlay.Enabled ? "桌面字幕已显示" : "桌面字幕已隐藏");
    }
    private void PlaceCaptions(object sender, RoutedEventArgs e) => Placement();
    private void Placement() => _overlay!.TogglePlacement();

    private void EmptyLog(object sender, RoutedEventArgs e) { _lines.Clear(); FillHistory(); }
    private void CopyHistory(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(LogText.Text); CopyLog.Content = "已复制"; }
        catch (System.Runtime.InteropServices.COMException) { CopyLog.Content = "请重试"; }
    }
    private void FillHistory()
    {
        bool has = _lines.Count > 0;
        CopyLog.Content = "复制全部";
        LogText.Text = has ? string.Join(Environment.NewLine, _lines) : "识别完成的句子会出现在这里。";
        ClearLog.IsEnabled = CopyLog.IsEnabled = has;
        LogText.ScrollToEnd();
    }
    private void OpenHistory(object sender, RoutedEventArgs e) { FillHistory(); ShowPanel(false); }
    private void OpenSettings(object sender, RoutedEventArgs e) => ShowPanel(true);
    private void ShowPanel(bool settings)
    {
        PanelTitle.Text = settings ? "偏好设置" : "本次记录";
        Options.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        HistoryPanel.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        Workspace.IsEnabled = false;
        Curtain.Visibility = Visibility.Visible;
    }
    private void Dismiss(object sender, MouseButtonEventArgs e) => HidePanel();
    private void BlockDismiss(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private void ClosePanel(object sender, RoutedEventArgs e) => HidePanel();
    private void HidePanel()
    {
        Curtain.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = true;
    }
    private void OnKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (Curtain.IsVisible) HidePanel();
        else if (_overlay?.Positioning == true) Placement();
    }

    private void ScheduleSave()
    {
        if (_snapshot) return;
        _save.Stop();
        _save.Start();
    }
    private void Save()
    {
        if (!_prefs.Save()) Status("偏好设置无法保存", "请检查本地应用数据目录是否可写。", true);
    }

    private void MoveWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource == sender) DragMove();
    }
    private void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();
    internal void RestoreWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        if (_prefs.TrayOnClose)
        {
            Hide();
            if (!_trayHinted) _shell?.Hint("已收到托盘，单击图标可恢复，右键可退出。");
            _trayHinted = true;
        }
        else Dispatcher.InvokeAsync(Quit);
    }

    private async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _stop?.Cancel();
        if (_running != null) await _running;
        _frames.Stop();
        _save.Stop();
        Save();
        _shell?.Dispose();
        _overlay?.Close();
        _allowClose = true;
        Application.Current.Shutdown();
    }
}
