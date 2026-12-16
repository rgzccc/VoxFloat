using VoxFloat.Audio;

namespace VoxFloat.Views;

public partial class ModelPanel : UserControl
{
    private Preferences _prefs = new();
    private ModelPack? _pending;
    private CancellationTokenSource? _cancel;
    private Task? _operation;
    internal Task Pending => _operation ?? Task.CompletedTask;
    internal event Action? Edited, Done;
    internal Func<bool> Listening { get; set; } = () => false;
    internal bool Working => _pending != null || _testing != null || _transition;
    internal bool Switching => Working && _cancel == null;

    public ModelPanel()
    {
        InitializeComponent();
        Provider.ItemsSource = Audio.Cloud.CloudCatalog.Providers;
        IsVisibleChanged += (_, _) => { if (!IsVisible) ClearEntry(); };
    }

    internal void Open(Preferences prefs)
    {
        _prefs = prefs;
        if (_transition) return;
        Provider.SelectedItem = prefs.Cloud ?? Audio.Cloud.CloudCatalog.Providers[0];
        SendTerms.IsChecked = prefs.CloudTerms;
        Fallback.IsChecked = prefs.CloudFallback;
        (prefs.Cloud != null ? CloudTab : LocalTab).IsChecked = true;
        Render();
        if (!Working) ShowHint();
    }

    internal async Task Shutdown()
    {
        _cancel?.Cancel();
        ClearEntry();
        if (_operation != null) await _operation;
    }

    private void Close(object sender, RoutedEventArgs e) => Done?.Invoke();

    private void Message(string text, bool error = false)
    {
        Hint.Text = text;
        Hint.ToolTip = text;
        Hint.Foreground = error ? Captions.GlyphCache.ColorBrush("#B33836") : (Brush)FindResource("Muted");
    }

    internal void Render()
    {
        Models.Children.Clear();
        Extras.Children.Clear();
        foreach (var pack in ModelCatalog.Speech) Models.Children.Add(Row(pack, false));
        Extras.Children.Add(Row(ModelCatalog.Kws, true));
        Bar.Visibility = _pending != null ? Visibility.Visible : Visibility.Collapsed;
        RenderMode();
    }

    private Border Row(ModelPack pack, bool extra)
    {
        bool installed = pack.Installed;
        bool chosen = extra ? _prefs.KeywordDetection : _prefs.ModelId == pack.Id;
        bool active = chosen && installed;
        bool locked = Listening();
        var row = new Grid();
        var card = new Border
        {
            CornerRadius = new(12), BorderThickness = new(1), Height = 74, Margin = new(0, 0, 0, 7),
            Background = Captions.GlyphCache.ColorBrush(active ? "#F2F4FF" : "#FAFBFE"),
            BorderBrush = Captions.GlyphCache.ColorBrush(active ? "#BCC4FF" : "#E8EBF4"),
            Padding = new(16, 0, 12, 0), Child = row
        };
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 168, 0) };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = pack.Name, FontWeight = FontWeights.SemiBold, FontSize = 15 });
        string state = pack.BuiltIn ? "内置" : (installed ? "已安装" : "可下载") + $"  ·  {pack.DownloadBytes / 1048576d:0.#} MiB";
        title.Children.Add(new TextBlock { Text = state, VerticalAlignment = VerticalAlignment.Center,
            Margin = new(12, 1, 0, 0), FontSize = 12, Foreground = (Brush)FindResource(active ? "Accent" : "Muted") });
        labels.Children.Add(title);
        labels.Children.Add(new TextBlock { Text = pack.Description, FontSize = 12, Foreground = (Brush)FindResource("Muted"),
            Margin = new(0, 5, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = pack.Description });
        row.Children.Add(labels);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        void Add(string label, Action click, bool enabled = true, bool strong = false)
        {
            var button = new Button { Content = label, IsEnabled = enabled, Height = 34, Padding = new(13, 0, 13, 0) };
            if (strong) button.Style = (Style)FindResource("SoftButton");
            button.Click += (_, _) => click();
            System.Windows.Automation.AutomationProperties.SetName(button, label + " " + pack.Name);
            actions.Children.Add(button);
        }
        if (_pending == pack) Add(_cancel == null ? "校验中…" : "取消下载", () => _cancel?.Cancel(), _cancel != null);
        else if (!installed) Add(pack.BuiltIn ? "文件缺失" : "下载", () => _operation = Download(pack), !Working && !pack.BuiltIn && !(locked && chosen), true);
        else
        {
            bool enabled = !locked && !Working;
            if (!pack.BuiltIn && !active) Add("移除", () => Remove(pack), enabled);
            if (extra && active) Add("已开启 · 关闭", () => { _prefs.KeywordDetection = false; Changed("已关闭关键词检测。"); }, enabled, true);
            else if (active) actions.Children.Add(new TextBlock { Text = _prefs.Cloud == null ? "✓  使用中" : "✓  已选", FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("Accent"), Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
            else Add(extra ? "开启" : "切换", () => _operation = SelectPack(pack, extra), enabled, true);
        }
        row.Children.Add(actions);
        return card;
    }

    private void Changed(string text)
    {
        Edited?.Invoke();
        Render();
        Message(text);
    }

    private async Task SelectPack(ModelPack pack, bool extra)
    {
        _pending = pack;
        Bar.IsIndeterminate = true;
        Render();
        Message("正在校验本地模型…");
        try
        {
            await Task.Run(pack.Verify);
            if (Listening()) { Message("请先停止识别。"); return; }
            if (extra) _prefs.KeywordDetection = true;
            else
            {
                _prefs.ModelId = pack.Id;
                _prefs.CloudModelId = "";
            }
            Changed(extra ? "已开启本地关键词检测。" : $"已切换到本地模型「{pack.Name}」。");
        }
        catch (Exception ex) { Message("校验失败，请移除后重新下载。 " + ex.Message, true); }
        finally { _pending = null; Bar.IsIndeterminate = false; Render(); }
    }

    private async Task Download(ModelPack pack)
    {
        using var stop = new CancellationTokenSource();
        _pending = pack;
        _cancel = stop;
        Bar.Value = 0;
        Message("正在连接模型源…");
        Render();
        var progress = new Progress<double>(p =>
        {
            if (_cancel != stop) return;
            Bar.Value = p;
            Message(p >= .999 ? "下载完成，正在校验并安装…" : $"正在下载「{pack.Name}」  ·  {p:P0}");
        });
        try
        {
            await Task.Run(() => pack.DownloadAsync(progress, stop.Token));
            Message($"「{pack.Name}」已安装，点击{(pack == ModelCatalog.Kws ? "开启" : "切换")}即可使用。");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { Message("已取消下载。"); }
        catch (Exception ex) { Message("下载失败，请检查网络和磁盘后重试。 " + ex.Message, true); }
        finally { _pending = null; _cancel = null; Render(); }
    }

    private void Remove(ModelPack pack)
    {
        if (Listening() || Working || pack.BuiltIn || pack.Id == _prefs.ModelId ||
            pack == ModelCatalog.Kws && _prefs.KeywordDetection) return;
        if (MessageBox.Show(Window.GetWindow(this), $"移除「{pack.Name}」？以后可以重新下载。", "浮言 · 模型",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { pack.Delete(); Render(); Message("已移除本地模型。"); }
        catch (Exception ex) { Message("无法移除模型。 " + ex.Message, true); }
    }
}
