using System.Net;
using VoxFloat.Rooms;
using VoxFloat.Vocabulary;

namespace VoxFloat.Views;

public partial class RoomPanel : UserControl
{
    internal event Action? Done, Leave, Trial, Sample, LayoutEdited;
    internal event Action<string, IPAddress?, string>? Enter;
    internal event Action<bool>? Sharing;
    internal event Action<int>? HideSpeaker, RemoveSpeaker;

    private Preferences? _preferences;
    private string? _code;
    private bool _syncing, _active, _pending;
    private int _size;

    public RoomPanel()
    {
        InitializeComponent();
        CreateTab.IsChecked = true;
    }

    internal void Prepare(Preferences preferences, bool snapshot)
    {
        _preferences = preferences;
        if (NameField.Text == "") NameField.Text = preferences.Nickname;
        var previous = (Network.SelectedItem as LocalAddress)?.Address;
        List<LocalAddress> networks = snapshot ? [new("192.168.1.6  ·  示例网络", IPAddress.Loopback)] : LocalAddress.Available();
        Network.ItemsSource = networks;
        Network.SelectedItem = networks.FirstOrDefault(a => a.Address.Equals(previous)) ?? networks[0];
    }

    internal void Update(Preferences preferences, RoomMessage? roster, string? invitation, ISet<int> hidden,
                         bool sharing, bool pending, bool busy)
    {
        _preferences = preferences;
        _syncing = true;
        _code = invitation;
        _active = roster != null;
        _pending = pending;
        _size = roster?.People?.Length ?? 0;
        Lobby.Visibility = _active ? Visibility.Collapsed : Visibility.Visible;
        Inside.Visibility = _active ? Visibility.Visible : Visibility.Collapsed;
        Lobby.IsEnabled = !_pending;
        TrialButton.Visibility = _active || pending ? Visibility.Collapsed : Visibility.Visible;
        TrialButton.IsEnabled = !busy;
        SampleButton.IsEnabled = !busy && _active && !pending;
        ActionButton.Content = pending ? "取消连接" : _active ? _code != null ? "解散房间" : "离开房间" :
            CreateTab.IsChecked == true ? "创建房间" : "加入房间";
        ActionButton.Background = (Brush)FindResource(_active ? "Ink" : "Indigo");
        Badge.Text = pending ? "连接中" : _active ? $"已连接  ·  {_size} / 4" : "局域网  ·  4 人";
        Notice.Margin = new Thickness(0, 0, _active || pending ? 125 : 222, 0);
        Share.IsChecked = sharing;
        Share.IsEnabled = !preferences.SystemAudio && !pending;
        ConsentNote.Text = preferences.SystemAudio ? "系统声音始终留在本机，切到麦克风后可开启共享。" :
            !sharing ? "目前只接收。开启后，成员可看到实时文字和样式。" :
            busy ? "正在共享。隐藏浮窗或收起到托盘不会停止发送。" : "等待开始麦克风识别，停止识别会自动关掉共享。";
        ConsentNote.Foreground = (Brush)FindResource(sharing ? "Accent" : "Muted");
        Simple.IsChecked = preferences.SimplePeers;
        (preferences.RoomRows ? Rows : Tiles).IsChecked = true;
        RosterList.Children.Clear();
        if (_active)
        {
            InviteField.Clear();
            RoomLabel.Text = _code != null ? "你的私人房间" : $"房主  ·  {roster!.People![0].Name}";
            CopyButton.Visibility = _code != null ? Visibility.Visible : Visibility.Collapsed;
            foreach (var user in roster!.People!) AddMember(user, roster.Sender, hidden.Contains(user.Id));
        }
        Note(pending ? "正在连接，请稍候…" : _active ? "房间不保留历史，退出即停止共享。" : "邀请仅在房间存续期间有效。");
        _syncing = false;
    }

    private void AddMember(Member member, int self, bool muted)
    {
        var row = new Grid { Height = 45 };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new Border
        {
            Background = Captions.GlyphCache.ColorBrush(muted ? "#E5E8F0" : "#E4E9FC"),
            Width = 31, Height = 31, CornerRadius = new CornerRadius(12),
            Child = new TextBlock { Text = System.Globalization.StringInfo.GetNextTextElement(member.Name), FontSize = 14,
                FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource(muted ? "Muted" : "Accent"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        left.Children.Add(new TextBlock { Text = member.Name, MaxWidth = 206, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = member.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(11, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center, Opacity = muted ? .54 : 1 });
        left.Children.Add(new TextBlock { Text = member.Id == self ? "我" : member.Id == 1 ? "房主" : muted ? "已隐藏" : "",
            FontSize = 12, Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(left);
        if (self != member.Id)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var hide = new Button { Content = muted ? "恢复字幕" : "隐藏字幕", ToolTip = "仅影响本机" };
            hide.Click += (_, _) => HideSpeaker?.Invoke(member.Id);
            actions.Children.Add(hide);
            if (_code != null)
            {
                var remove = new Button { Content = "移出", Foreground = Captions.GlyphCache.ColorBrush("#B44746") };
                remove.Click += (_, _) =>
                {
                    if (Confirm($"将「{member.Name}」移出房间？旧邀请会立即失效。")) RemoveSpeaker?.Invoke(member.Id);
                };
                actions.Children.Add(remove);
            }
            row.Children.Add(actions);
        }
        RosterList.Children.Add(row);
    }

    private bool Confirm(string prompt) => MessageBox.Show(Window.GetWindow(this), prompt, "浮言 · 房间",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    internal void Note(string message, bool warning = false)
    {
        Notice.Text = message;
        Notice.ToolTip = message;
        Notice.Foreground = warning ? Captions.GlyphCache.ColorBrush("#B33836") : (Brush)FindResource("Muted");
    }

    private void Act(object sender, RoutedEventArgs e)
    {
        if (_active || _pending)
        {
            if (_pending || _code == null || _size <= 1 || Confirm("解散房间并断开所有成员的连接？")) Leave?.Invoke();
            return;
        }
        var nickname = NameField.Text.Trim();
        if (!WordPack.Plain(nickname, 16)) { Note("请先输入昵称。", true); NameField.Focus(); return; }
        bool create = CreateTab.IsChecked == true;
        if (create && Network.SelectedItem == null) { Note("请选择房间所在的网络。", true); return; }
        var code = InviteField.Text.Trim();
        if (!create)
        {
            try { RoomInvite.Decode(code); }
            catch (InvalidDataException ex) { Note(ex.Message, true); return; }
        }
        Enter?.Invoke(nickname, create ? ((LocalAddress)Network.SelectedItem).Address : null, code);
    }

    private void TabChanged(object sender, RoutedEventArgs e)
    {
        bool create = sender == CreateTab;
        AddressForm.Visibility = create ? Visibility.Visible : Visibility.Collapsed;
        InviteForm.Visibility = create ? Visibility.Collapsed : Visibility.Visible;
        ActionButton.Content = create ? "创建房间" : "加入房间";
        Note(create ? "邀请仅在房间存续期间有效。" : "只加入你信任的房间。");
    }

    private void ChangeLayout(object sender, RoutedEventArgs e)
    {
        if (_syncing || _preferences == null) return;
        _preferences.SimplePeers = Simple.IsChecked == true;
        _preferences.RoomRows = Rows.IsChecked == true;
        LayoutEdited?.Invoke();
    }

    private void CopyCode(object sender, RoutedEventArgs e)
    {
        if (_code == null) return;
        try { Clipboard.SetText(_code); Note("邀请已复制，仅发给信任的好友。"); }
        catch (System.Runtime.InteropServices.COMException) { Note("剪贴板正忙，请重试。", true); }
    }

    private void ToggleSharing(object sender, RoutedEventArgs e) => Sharing?.Invoke(Share.IsChecked == true);
    private void OfflineTrial(object sender, RoutedEventArgs e) => Trial?.Invoke();
    private void SendSample(object sender, RoutedEventArgs e) => Sample?.Invoke();
    private void ClosePanel(object sender, RoutedEventArgs e) => Done?.Invoke();
}
