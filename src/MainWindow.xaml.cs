using System.ComponentModel;
using VoxFloat.Views;
using VoxFloat.Audio;
using VoxFloat.Audio.Cloud;
using VoxFloat.Captions;
using VoxFloat.Desktop;
using VoxFloat.Vocabulary;

namespace VoxFloat;

public partial class MainWindow : Window
{
    private Transcript Sample(bool final)
    {
        if (Studio.Visibility == Visibility.Visible && Studio.SpeechSelected)
            return new("嗯——你听见了吗？星星在跟我们说话。", final);
        return _prefs.StyleId switch
        {
            "pulse" => new("心跳，再快一点！", final, [new(0, 2, WordEffect.Gold)]),
            "bubble" => new("今晚一起看流星吗？", final),
            "comic" => new("出发，去追那颗星星！", final, [new(0, 2, WordEffect.Punch)]),
            _ => new("听，星星在说话。", final)
        };
    }
    private ModelPack SelectedModel => ModelCatalog.Resolve(_prefs.ModelId);
    private string ReadyText => _prefs.Cloud is { } provider
        ? $"{provider.Name}   ·   开始后将{(_prefs.SystemAudio ? "系统声音" : "麦克风音频")}发送至{provider.Location}"
        : SelectedModel.Name + "   ·   本地离线识别";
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
    private readonly DispatcherTimer _pointer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private int _overlaySize;
    private readonly List<Func<bool>> _pendingKeys = [];
    private double _level = -75;
    private string _deviceName = "";
    private LiveSession? _session;
    private CancellationTokenSource? _stop;
    private Task? _running;
    private double Now => _clock.Elapsed.TotalSeconds;
    private bool Busy => _stop != null;

    public MainWindow() : this(false) { }

    internal MainWindow(bool snapshot, bool testDesktop = false)
    {
        _snapshot = snapshot;
        _prefs = snapshot ? new() : Preferences.Load();
        InitializeComponent();
        InitRoomControls();
        InitObsControls();
        var version = App.VersionLabel;
        Channel.Text = version.Contains("-beta.") ? "BETA  " + version.Split('.').Last() : "v" + version;
        AboutVersion.Text = $"浮言 VoxFloat  ·  {version}";
        Title += "  " + version;
        if (!snapshot || testDesktop)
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
        FontSlider.Value = _prefs.Size;
        HoldSlider.Value = _prefs.Hold;
        Saver.IsChecked = _prefs.Saver;
        ToTray.IsChecked = _prefs.TrayOnClose;
        GameMode.IsChecked = _prefs.GameMode;
        KeysEnabled.IsChecked = !_prefs.DisableKeys;
        _pointer.Tick += TrackDesktopPointer;
        Studio.Done += CloseStudio;
        Studio.Edited += () =>
        {
            _session?.SetMaxSeconds(_prefs.MaxSeconds);
            ApplyStyle();
            ScheduleSave();
        };
        Studio.PageChanged += RefreshSample;
        Studio.PreviewExit += TryExit;
        Studio.PreviewVolume += TryVolume;
        Studio.OpenWords += OpenWords;
        ModelsPanel.Done += HidePanel;
        ModelsPanel.Listening = () => Busy;
        ModelsPanel.StopForSwitch = async () =>
        {
            if (!Busy) return;
            if (_stop!.IsCancellationRequested) ModelsPanel.CancelResume();
            else StopListening();
            if (_running != null) await _running;
        };
        ModelsPanel.ResumeAfterSwitch = () =>
        {
            if (!_quitting && !Busy) _running = Listen();
        };
        ModelsPanel.Edited += () =>
        {
            ScheduleSave();
            Studio.SetBusy(Busy);
            UpdateRoomControls();
            if (!Busy) IdleStatus();
        };
        DictionaryPanel.Listening = () => Busy;
        DictionaryPanel.Done += HidePanel;
        DictionaryPanel.Edited += ScheduleSave;
        IdleStatus();
        ListDevices();
        _ready = true;
        ApplyStyle();
        ExampleStill(!snapshot);
        if (!snapshot || testDesktop)
        {
            SourceInitialized += InitShell;
            ContentRendered += (_, _) =>
            {
                if (!Busy && !_playing && _membership == null) ExampleStill(true);
            };
            Closing += OnClosing;
        }
    }

    private void InitShell(object? sender, EventArgs args)
    {
        _shell = new(this, RestoreWindow, Toggle, ToggleVisible, Placement, Quit);
        _shell.StopSharing += () => SetSharing(false);
        UpdateHotkeys();
        Activated += (_, _) => _pendingKeys.RemoveAll(retry => retry());
    }

    private void UpdateHotkeys()
    {
        _shell?.UnbindAll();
        _pendingKeys.Clear();
        Shortcuts.Children.Clear();
        KeysEnabled.IsEnabled = !_prefs.GameMode;
        bool active = !_prefs.GameMode && !_prefs.DisableKeys;
        LaunchKeys.Visibility = Shortcuts.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (!active || _shell == null) return;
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
        var description = new TextBlock {
            Text = (registered ? "" : "已占用   ") + $"Ctrl + Alt + {key}",
            FontSize = 13, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource(registered ? "Muted" : "Accent")
        };
        line.Children.Add(description);
        Shortcuts.Children.Add(line);
        if (registered) return;
        if (key == 'S') LaunchKeys.Visibility = Visibility.Collapsed;
        _pendingKeys.Add(() =>
        {
            if (!_shell.Bind(key, action)) return false;
            description.Text = $"Ctrl + Alt + {key}";
            description.Foreground = (Brush)FindResource("Muted");
            if (key == 'S') LaunchKeys.Visibility = Visibility.Visible;
            return true;
        });
    }

    private void EditSpeech(object sender, RoutedEventArgs e) => OpenStudio(true);
    private void EditStyle(object sender, RoutedEventArgs e) => OpenStudio(false);

    private void OpenStudio(bool speech)
    {
        ConsolePanel.Visibility = Footer.Visibility = Visibility.Collapsed;
        Studio.Open(_prefs, speech, Busy);
        Studio.Visibility = Visibility.Visible;
        StudioStop.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshSample();
    }

    private void CloseStudio()
    {
        Studio.Visibility = StudioStop.Visibility = Visibility.Collapsed;
        ConsolePanel.Visibility = Footer.Visibility = Visibility.Visible;
        RefreshSample();
    }

    private void RefreshSample()
    {
        if (!Busy && !_playing && _membership == null) ExampleStill(false);
    }

    private void TryVolume(bool restart)
    {
        if (Busy || !_prefs.VoiceSize || !restart && Preview.Scene.Phrases.LastOrDefault()?.Voice?.Demo == true) return;
        ExampleStill(false);
        Preview.PlayVolume(Now);
        Wake();
    }

    private void TryExit()
    {
        if (Busy) return;
        EndTrial();
        var now = Now;
        Preview.Clear();
        _playing = true;
        Preview.Feed(Sample(false), now - _prefs.Hold - 1);
        Preview.Feed(Sample(true), now - _prefs.Hold);
        Preview.Frame(now);
        Wake();
    }

    private void ApplyStyle()
    {
        var choice = StyleChoices.Children.OfType<RadioButton>().First(b => (string)b.Tag == _prefs.StyleId);
        if (choice.IsChecked != true)
        {
            _ready = false;
            choice.IsChecked = true;
            _ready = true;
        }
        SizeLabel.Text = $"{_prefs.Size} px";
        DelayLabel.Text = $"{_prefs.Hold:0.0} s";
        ColorChip.Fill = CaptionStudio.Swatch(_prefs);
        double now = Now;
        _session?.TrackVolume(_prefs.VoiceSize);
        Preview.Configure(_prefs, now);
        _overlay?.Live.Configure(_prefs, now);
        Obs?.Configure(_prefs);
        if (_membership != null) ArrangeMembers();
        _overlay?.UpdateVisibility();
        if (_overlaySize != _prefs.Size)
        {
            _overlay?.Align();
            _overlaySize = _prefs.Size;
        }
        UpdatePointerTimer();
        if (_playing || Busy || _overlay?.Live.HasText == true) Wake();
    }

    private void ChangeStyle(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _prefs.SelectStyle((string)((RadioButton)sender).Tag);
        ApplyStyle();
        ScheduleSave();
        if (!Busy && _membership == null) ExampleStill(true);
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
        if (!_ready) return;
        _prefs.TrayOnClose = ToTray.IsChecked == true;
        _prefs.Saver = Saver.IsChecked == true;
        _prefs.GameMode = GameMode.IsChecked == true;
        _prefs.DisableKeys = KeysEnabled.IsChecked != true;
        if (sender == GameMode || sender == KeysEnabled) UpdateHotkeys();
        if (Studio.Visibility == Visibility.Visible) Studio.SetBusy(Busy);
        ApplyStyle();
        ScheduleSave();
    }

    private void ChangeSource(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _prefs.SystemAudio = SystemSound.IsChecked == true;
        if (_prefs.SystemAudio) SetSharing(false);
        else UpdateRoomControls();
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
        EndTrial();
        Preview.Clear();
        _playing = false;
        var t = Now;
        Preview.Feed(Sample(false), animate ? t : t - 2);
        Preview.Frame(t);
        if (animate) Wake();
    }

    private void Demo(bool desktop)
    {
        if (Busy || desktop && ObsOnly) return;
        if (_trial) { PlayTrial(desktop); return; }
        ClearLocal();
        _playing = true;
        if (desktop)
        {
            if (_overlay!.Positioning) _overlay.TogglePlacement();
            _overlay.SetVisibility(true);
            SyncButtons();
        }

        void ShowSample(Transcript text)
        {
            double at = Now;
            Preview.Feed(text, at);
            if (desktop)
            {
                _overlay!.Live.Feed(text, at);
                _overlay.UpdateVisibility();
            }
            Wake();
        }

        if (Studio.Visibility != Visibility.Visible || !Studio.SpeechSelected)
        {
            ShowSample(Sample(true));
            double at = Now;
            Preview.PlayVolume(at);
            if (desktop) _overlay!.Live.PlayVolume(at);
            return;
        }
        // Exercise the same handoff as live recognition without sending these
        // samples to history or to a room. A replay or new session supersedes us.
        var demo = new SpeechSegmenter(new(Intonation: _prefs.Intonation), ShowSample);
        const string first = "你准备好了吗";
        demo.Update(first, [], [], false);
        void After(int delay, Action play)
        {
            var phrase = Preview.Scene.Phrases[^1];
            var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(delay) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!_quitting && !Busy && _playing && Preview.Scene.Phrases.LastOrDefault() == phrase) play();
            };
            timer.Start();
        }
        After(1050, () =>
        {
            demo.Update(first + "我们现在", [], [], false);
            After(540, () => demo.Update(first + "我们现在出发", [], [], true));
        });
    }

    private void Replay(object sender, RoutedEventArgs e) => Demo(false);
    private void DesktopDemo(object sender, RoutedEventArgs e) => Demo(true);

    private void ClearLocal()
    {
        // Replaying a sample or restarting recognition must not clear the other speakers.
        EndTrial();
        _playing = false;
        Preview.Clear();
        _overlay?.Live.Clear();
        _overlay?.UpdateVisibility();
    }

    private void ClearAll()
    {
        EndTrial();
        _playing = false;
        PreviewBoard.Clear();
        _overlay?.Board.Clear();
        Obs?.Clear();
        _overlay?.UpdateVisibility();
        _frames.Stop();
        _pointer.Stop();
    }

    private void PreviewPointer(object sender, MouseEventArgs e)
    {
        if (!_prefs.GameMode && _prefs.FollowMouse && CaptionStyle.From(_prefs).SupportsPointer) Aim(Preview, e.GetPosition(Preview));
    }

    private void LeavePreview(object sender, MouseEventArgs e)
    {
        Preview.SetPointer(default);
        if (Preview.PointerMoving) Wake();
    }

    private void Aim(CaptionSurface surface, Point position)
    {
        double w = surface.ActualWidth, h = surface.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var x = (position.X / w - .5) * 2.2;
        var y = (position.Y / h - (surface.Preview ? .48 : .43)) * (surface.Preview ? 2 : 1.2);
        // Gradually face forward again when the pointer moves far away or to another screen.
        var distance = (position - new Point(w * .5, h * .43)).Length / w;
        var weight = surface.Preview ? 1 : Math.Clamp(2.2 - distance * 1.7, 0, 1);
        surface.SetPointer(new Vector(Math.Clamp(x, -1, 1), Math.Clamp(y, -1, 1)) * weight);
        if (surface.PointerMoving && (!_frames.IsEnabled || _frames.Interval.TotalMilliseconds > 34)) Wake();
    }

    // The overlay is click-through, so it cannot use WPF MouseMove.
    private void UpdatePointerTimer() => _pointer.IsEnabled = !_prefs.GameMode && _prefs.FollowMouse && CaptionStyle.From(_prefs).SupportsPointer &&
        _overlay is { IsVisible: true, Enabled: true, Live.HasText: true };

    private void TrackDesktopPointer(object? sender, EventArgs e)
    {
        UpdatePointerTimer();
        if (!_pointer.IsEnabled) return;
        var cursor = System.Windows.Forms.Cursor.Position;
        var live = _overlay!.Live;
        Aim(live, live.PointFromScreen(new Point(cursor.X, cursor.Y)));
    }

    private void Wake()
    {
        _frames.Interval = TimeSpan.FromMilliseconds(_prefs.Saver ? 33 : 16);
        _frames.Start();
    }

    private bool DriveVoice()
    {
        if (_session?.Volume is not { } volume) return false;
        double level = volume.Value;
        bool changed = Preview.SetVoice(level);
        if (_overlay != null) changed |= _overlay.Live.SetVoice(level);
        return changed;
    }

    private void Frame(object? sender, EventArgs args)
    {
        double now = Now;
        DriveVoice();
        PreviewBoard.Frame(now);
        if (_prefs.VoiceSize && !Busy) Studio.VoiceMeter.Set(60 * Preview.VoicePower - 60);
        if (_overlay is { Board.HasText: true })
        {
            _overlay.Board.Frame(now);
            _overlay.UpdateVisibility();
        }
        if (_trial && !PreviewBoard.HasText) EndTrial();
        if (_playing && !_trial && !Preview.HasText) _playing = false;
        if (!_playing && !Busy && _membership == null && !PreviewBoard.HasText && _overlay?.Board.HasText != true)
            ExampleStill(false);

        // Sleep between landing and release. A recognition update wakes us immediately.
        UpdatePointerTimer();
        var next = Math.Min(PreviewBoard.NextFrameAt(now), _overlay?.Board.NextFrameAt(now) ?? double.PositiveInfinity);
        if (double.IsPositiveInfinity(next)) _frames.Stop();
        else
        {
            double milliseconds = Math.Max(_prefs.Saver ? 33 : 16, (next - now) * 1000);
            if (Math.Abs(_frames.Interval.TotalMilliseconds - milliseconds) > 1)
                _frames.Interval = TimeSpan.FromMilliseconds(milliseconds);
        }
    }

    private void StartStop(object sender, RoutedEventArgs e) => Toggle();
    private void StopListening()
    {
        _stop!.Cancel();
        StudioStop.IsEnabled = Launch.IsEnabled = false;
        Status("正在收尾", "处理最后一句字幕…");
    }

    private void Toggle()
    {
        ModelsPanel.CancelResume();
        if (_quitting || DictionaryPanel.Probing || (!Busy && (ModelsPanel.Switching || ModelsPanel.IsVisible))) return;
        if (Busy)
        {
            StopListening();
        }
        else if (_prefs.Cloud == null && !SpeechDecoder.Installed && !SelectedModel.Installed)
        {
            Status("缺少识别模型", "请将完整的 models 文件夹放到 VoxFloat.exe 旁。", true);
        }
        else _running = Listen();
    }

    private async Task Listen()
    {
        ClearLocal();
        Obs?.Clear();
        _obsEpoch = 0;
        if (_overlay!.Positioning) _overlay.TogglePlacement();
        _stop = new CancellationTokenSource();
        SyncButtons();
        var cloud = _prefs.Cloud is { } provider
            ? new CloudSelection(provider, _prefs.CloudTerms, _prefs.CloudFallback) : null;
        Status(cloud == null ? "正在连接音频设备" : "正在连接云端识别", ReadyText);
        string? error = null;
        try
        {
            var words = new Lexicon(_prefs.Packs, _prefs.Accurate && SelectedModel.BuiltIn && SelectedModel.Installed);
            bool microphone = !_prefs.SystemAudio;
            _session = new LiveSession(new(!microphone, _prefs.ActiveDevice), _prefs.Saver ? 1 : 2,
                t => Dispatcher.InvokeAsync(() => Receive(t, microphone)),
                name => Dispatcher.InvokeAsync(() =>
                {
                    if (_stop is not { IsCancellationRequested: false }) return;
                    _deviceName = name;
                    _levels.Start();
                    LiveStatus();
                    UpdateRoomControls();
                    _shell?.Hint(_session?.Warning ?? (cloud == null ? "识别已开始 · " + name : $"云端识别 · {cloud.Provider.Name} · {name}"));
                }), new SpeechOptions(_prefs.PauseSeconds, _prefs.MaxSeconds, _prefs.Intonation, _prefs.Accurate,
                    words.Hotwords, _prefs.ModelId, _prefs.KeywordDetection, words,
                    microphone ? LocalVoices.Active(_prefs.Packs, _prefs.Voices).ToArray() : null), cloud);
            _session.TrackVolume(_prefs.VoiceSize);
            await _session.RunAsync(_stop.Token);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            _levels.Stop();
            if (_publisher.Sharing && error != null) _room?.Clear();
            _publisher.SetSharing(false);
            _publisher.StopUtterance();
            _sendTimer.Stop();
            if (cloud != null && _session is { Usage.Samples: > 0 })
                ModelsPanel.LastUsage = (cloud.Provider.Id, _session.Usage);
            _session = null;
            Obs?.Clear();
            Preview.SetVoice(0);
            _overlay.Live.SetVoice(0);
            Studio.VoiceMeter.Set(-60);
            _stop.Dispose();
            _stop = null;
            _level = -75;
            Meter.Set(_level);
            Decibels.Text = "−∞ dB";
            SyncButtons();
            if (ModelsPanel.IsVisible) ModelsPanel.Open(_prefs);
            if (error != null)
            {
                ClearLocal();
                Status("无法继续识别", error, true);
                _shell?.Hint(error);
            }
            else IdleStatus();
            if (!Preview.HasText && _membership == null) ExampleStill(false);
            Wake();
        }
    }

    internal void Receive(Transcript result, bool microphone)
    {
        if (_quitting) return;
        var t = Now;
        if (result.Withdrawn)
        {
            if (_publisher.SharedDraft) _room?.Clear();
            _publisher.StopUtterance();
        }
        else _publisher.Offer(result, _prefs, microphone, t);
        _sendTimer.IsEnabled = _publisher.Pending;
        double recent = _session?.Volume?.Recent ?? 0;
        Preview.Feed(result, t, recent);
        _overlay!.Live.Feed(result, t, recent);
        if (result.CaptureEpoch >= _obsEpoch) Obs?.Feed(result, t, recent);
        _overlay.UpdateVisibility();
        Wake();
        if (!result.Final || result.Withdrawn) return;
        _lines.Enqueue(result.Text);
        if (_lines.Count > 100) _lines.Dequeue();
        if (HistoryPanel.IsVisible && LogText.SelectionLength == 0) FillHistory();
    }

    private void Measure(object? sender, EventArgs e)
    {
        if (_session == null) return;
        if (_session.Volume is { } volume)
        {
            Studio.VoiceMeter.Set(60 * volume.Value - 60);
            Obs?.CheckVolume();
            if (DriveVoice() && (!_frames.IsEnabled || _frames.Interval.TotalMilliseconds > 34)) Wake();
        }
        _level = Math.Max(_level - 5.5, 20 * Math.Log10(Math.Max(.0001, _session.Level)));
        _level = Math.Max(-75, _level);
        Meter.Set(_level);
        Decibels.Text = _level <= -60 ? "−∞ dB" : $"{_level:0} dB";
    }

    private void IdleStatus()
    {
        if (_prefs.Cloud != null) Status(_overlay?.Enabled == false ? "云端就绪 · 桌面字幕已隐藏" : "云端识别已选", ReadyText);
        else if (!SelectedModel.Installed && !SpeechDecoder.Installed) Status("缺少识别模型", "请检查应用旁的 models 文件夹。", true);
        else if (!SelectedModel.Installed) Status("所选模型缺失", "将使用内置模型，请前往「模型」重新下载。", true);
        else Status(_overlay?.Enabled == false ? "准备就绪 · 桌面字幕已隐藏" : "准备就绪", ReadyText);
    }
    private void LiveStatus()
    {
        bool uploading = _prefs.Cloud != null && _session?.Warning == null;
        string title = uploading ? "正在云端识别 · 音频上传中" : "正在识别";
        if (!_overlay!.Enabled) title += " · 桌面字幕已隐藏";
        Status(title, _session?.Warning ?? ((_prefs.Cloud?.Name ?? SelectedModel.Name) + "   ·   " + _deviceName));
    }
    private void Status(string title, string detail, bool error = false)
    {
        StateLabel.Text = title;
        Detail.Text = detail;
        Detail.ToolTip = detail;
        StatusDot.Fill = GlyphCache.ColorBrush(error ? "#EF6249" : Busy ? "#5359FF" : "#18AF82");
    }

    private void SyncButtons()
    {
        StudioStop.IsEnabled = Launch.IsEnabled = _stop?.IsCancellationRequested != true;
        StudioStop.Visibility = Busy && Studio.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        Studio.SetBusy(Busy);
        UpdatePointerTimer();
        LaunchLabel.Text = Busy ? "停止识别" : "开始识别";
        LaunchIcon.Data = Geometry.Parse(Busy ? "M0 0 H12 V12 H0 Z" : "M1 1 L13 8 L1 15 Z");
        Launch.Background = Busy ? GlyphCache.ColorBrush("#363C58") : (Brush)FindResource("Indigo");
        Device.IsEnabled = Sources.IsEnabled = RefreshButton.IsEnabled = !Busy;
        ReplayButton.Visibility = Busy ? Visibility.Collapsed : Visibility.Visible;
        DemoButton.Visibility = Busy || ObsOnly ? Visibility.Collapsed : Visibility.Visible;
        UpdateObs();
        ToggleVisibility.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        VisibleLabel.Text = _overlay!.Enabled ? "隐藏桌面字幕" : "显示桌面字幕";
        UpdateRoomControls();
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
        try { Clipboard.SetText(string.Join(Environment.NewLine, _lines)); CopyLog.Content = "已复制"; }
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
    private void OpenChangelog(object sender, RoutedEventArgs e)
    {
        var file = System.IO.Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
        try
        {
            if (!File.Exists(file)) throw new FileNotFoundException();
            Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = false, ArgumentList = { file } });
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            MessageBox.Show(this, $"请在程序目录中查看 CHANGELOG.md。\n{file}", "更新日志");
        }
    }

    private void OpenSettings(object sender, RoutedEventArgs e) => ShowPanel(true);
    private void ShowPanel(bool settings)
    {
        ObsView.Visibility = RoomView.Visibility = ModelsPanel.Visibility = Visibility.Collapsed;
        DictionaryPanel.Visibility = Visibility.Collapsed;
        InfoCard.Visibility = Visibility.Visible;
        PanelTitle.Text = settings ? "偏好设置" : "本次记录";
        Options.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        HistoryPanel.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        Workspace.IsEnabled = false;
        Curtain.Visibility = Visibility.Visible;
    }
    private void ManageModels(object sender, RoutedEventArgs e)
    {
        ShowPanel(true);
        InfoCard.Visibility = Visibility.Collapsed;
        ModelsPanel.Visibility = Visibility.Visible;
        ModelsPanel.Open(_prefs);
    }

    private void ManageWords(object sender, RoutedEventArgs e) => OpenWords();
    private void OpenWords() => OpenDictionary(null);
    private void HistorySelection(object sender, RoutedEventArgs e) =>
        CollectWord.IsEnabled = _lines.Count > 0 && WordPack.Plain(LogText.SelectedText.Trim(), 48);
    private void CorrectSelection(object sender, RoutedEventArgs e) => OpenDictionary(LogText.SelectedText.Trim());
    private void OpenDictionary(string? alias)
    {
        ShowPanel(true);
        InfoCard.Visibility = Visibility.Collapsed;
        DictionaryPanel.Visibility = Visibility.Visible;
        DictionaryPanel.Open(_prefs, alias);
    }

    private void Dismiss(object sender, MouseButtonEventArgs e) => HidePanel();
    private void BlockDismiss(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private void ClosePanel(object sender, RoutedEventArgs e) => HidePanel();
    private void HidePanel()
    {
        if (DictionaryPanel.Visibility == Visibility.Visible && DictionaryPanel.GoBack()) return;
        ObsView.Visibility = RoomView.Visibility = ModelsPanel.Visibility = DictionaryPanel.Visibility = Visibility.Collapsed;
        Curtain.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = true;
    }
    private void OnKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (Curtain.Visibility == Visibility.Visible) HidePanel();
        else if (Studio.ColorPickerOpen) return; // The picker restores its original color on Escape.
        else if (_overlay?.Positioning == true) Placement();
        else if (Studio.Visibility == Visibility.Visible) CloseStudio();
    }

    private void ScheduleSave()
    {
        if (_snapshot) return;
        _save.Stop();
        _save.Start();
    }
    private void Save()
    {
        if (_snapshot) return;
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
        DictionaryPanel.CancelProbe();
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
        DictionaryPanel.CancelProbe();
        _stop?.Cancel();
        await StopObs();
        await ModelsPanel.Shutdown();
        await LeaveRoom();
        if (_running != null) await _running;
        _frames.Stop();
        _pointer.Stop();
        _save.Stop();
        Save();
        _shell?.Dispose();
        _overlay?.Close();
        _allowClose = true;
        Application.Current.Shutdown();
    }
}
