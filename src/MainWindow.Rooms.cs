using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using VoxFloat.Audio;
using VoxFloat.Rooms;
using VoxFloat.Vocabulary;

namespace VoxFloat;

public partial class MainWindow
{
    private RoomSession? _room;
    private RoomMessage? _membership;
    private CancellationTokenSource? _joining;
    private RoomPublisher _publisher = null!;
    private readonly HashSet<int> _hidden = [];
    private readonly DispatcherTimer _sendTimer = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private bool _trial, _trialDesktop;
    private string? _roomNotice;
    private bool _reconnecting;

    private void InitRoomControls()
    {
        _publisher = new(packet =>
        {
            if (_membership != null) _room?.Send(packet, _membership.Sender);
        });
        _sendTimer.Tick += (_, _) =>
        {
            _publisher.Flush(Now);
            if (!_publisher.Pending) _sendTimer.Stop();
        };
        RoomView.Done += HidePanel;
        RoomView.Enter += EnterRoom;
        RoomView.Leave += () => _ = LeaveRoom();
        RoomView.Trial += OfflineTrial;
        RoomView.Sample += SendSample;
        RoomView.Sharing += SetSharing;
        RoomView.LayoutEdited += () => { ArrangeMembers(); ScheduleSave(); };
        RoomView.HideSpeaker += id =>
        {
            if (!_hidden.Add(id)) _hidden.Remove(id);
            ArrangeMembers();
            UpdateRoomControls();
        };
        RoomView.RemoveSpeaker += id =>
        {
            _room?.Remove(id);
            UpdateRoomControls();
            RoomView.Note("旧邀请已失效，请重新复制邀请。");
        };
    }

    private void OpenRoom(object sender, RoutedEventArgs e)
    {
        ShowPanel(true);
        InfoCard.Visibility = Visibility.Collapsed;
        RoomView.Visibility = Visibility.Visible;
        RoomView.Prepare(_prefs, _snapshot);
        UpdateRoomControls();
        if (_roomNotice != null)
        {
            RoomView.Note(_roomNotice, _membership == null);
            _roomNotice = null;
            UpdateRoomTitle();
        }
    }

    private bool Joining => _joining != null || _room != null && _membership == null;

    private void UpdateRoomTitle()
    {
        RoomTitle.Text = _reconnecting ? "重连中" : Joining ? "连接中" :
            _membership?.People is { } members ? $"房间 · {members.Length}" :
            _roomNotice != null ? "连接已断开" : "房间";
        RoomButton.ToolTip = _roomNotice ?? "创建、加入或试播多人字幕";
        RoomButton.Foreground = _roomNotice != null && _membership == null ?
            Captions.GlyphCache.ColorBrush("#B54156") : (Brush)FindResource("Accent");
    }

    private void UpdateRoomControls()
    {
        var sharing = _publisher.Sharing;
        UpdateRoomTitle();
        PauseSharing.Visibility = sharing ? Visibility.Visible : Visibility.Collapsed;
        SharingLabel.Text = Busy ? "停止共享" : "取消共享";
        _shell?.Update(Busy, _overlay?.Enabled ?? true, sharing, _prefs.Cloud != null && _session?.Warning == null);
        if (RoomView.Visibility == Visibility.Visible)
            RoomView.Update(_prefs, _membership, _room?.Invitation, _hidden, sharing, Joining, Busy);
    }

    private async void EnterRoom(string name, IPAddress? address, string code)
    {
        if (_room != null || _joining != null || _quitting || _overlay == null) return;
        using var join = new CancellationTokenSource();
        _roomNotice = null;
        _joining = join;
        UpdateRoomControls();
        try
        {
            var room = await Task.Run(() => RoomSession.Open(name, address, code, join.Token));
            if (join.IsCancellationRequested || _quitting || _joining != join)
            {
                await room.DisposeAsync();
                return;
            }
            _joining = null;
            _room = room;
            _prefs.Nickname = name;
            ScheduleSave();
            if (!Busy)
            {
                EndTrial();
                _playing = false;
                Preview.Clear();
            }
            // The generation check also discards callbacks already posted when a user leaves.
            room.Start(message => Dispatcher.InvokeAsync(() =>
            {
                if (_room == room && !_quitting) OnRoomEvent(message);
            }));
        }
        catch (Exception ex) when (RoomWire.IsNetworkError(ex) || ex is RoomRejected or CryptographicException)
        {
            if (_joining != join || join.IsCancellationRequested) return;
            _joining = null;
            UpdateRoomControls();
            string note = ex switch
            {
                RoomRejected or InvalidDataException => ex.Message,
                AuthenticationException or CryptographicException => "无法验证房间证书，请重新获取邀请。",
                _ => "未能连接，请检查所选网卡、房主在线状态及双方的网络连通性。"
            };
            ReportRoom(note, true);
        }
    }

    private void ReportRoom(string message, bool error)
    {
        if (RoomView.IsVisible) RoomView.Note(message, error);
        else
        {
            _roomNotice = message;
            UpdateRoomTitle();
            _shell?.Hint(message);
        }
    }

    private void OnRoomEvent(RoomMessage message)
    {
        switch (message.Kind)
        {
            case "roster":
                _membership = message;
                bool resumed = _reconnecting;
                _reconnecting = false;
                _hidden.RemoveWhere(id => !message.People!.Any(m => m.Id == id));
                ArrangeMembers();
                UpdateRoomControls();
                if (resumed) ReportRoom("已重新连接。当前只接收，请按需重新开启共享。", false);
                break;
            case "caption" when message.Caption != null:
                if (_hidden.Contains(message.Sender)) return;
                double now = Now;
                PreviewBoard.Receive(message.Sender, message.Caption, now);
                _overlay!.Board.Receive(message.Sender, message.Caption, now);
                _overlay.UpdateVisibility();
                Wake();
                break;
            case "clear":
                PreviewBoard.ClearPeer(message.Sender);
                _overlay!.Board.ClearPeer(message.Sender);
                _overlay.UpdateVisibility();
                break;
            case "reconnecting":
                _reconnecting = true;
                _membership = null;
                SetSharing(false);
                ArrangeMembers();
                ReportRoom("连接中断，正在重连。恢复后需重新开启共享。", true);
                break;
            default:
                _ = LeaveRoom(message.Kind switch
                {
                    "removed" => "房主已将你移出房间。",
                    "closed" => "房主已解散房间。",
                    "invalid" => "邀请已失效，请向房主获取新邀请。",
                    _ => "房间连接已中断。本机识别不受影响。"
                });
                break;
        }
    }

    private void ArrangeMembers()
    {
        var members = _membership?.People ?? [];
        int self = _membership?.Sender ?? 0;
        double now = Now;
        PreviewBoard.SetPeople(members, self, _hidden, _prefs, now);
        if (_overlay != null)
        {
            _overlay.Board.SetPeople(members, self, _hidden, _prefs, now);
            _overlay.Align();
            _overlay.UpdateVisibility();
        }
        Wake();
    }

    private void SetSharing(bool enabled)
    {
        enabled &= !_prefs.SystemAudio && _room?.Connected == true && _membership != null;
        bool wasSharing = _publisher.Sharing;
        int epoch = enabled && !wasSharing ? _session?.BeginSharedSegment() ?? 0 : 0;
        _publisher.SetSharing(enabled, epoch);
        if (!enabled)
        {
            _sendTimer.Stop();
            if (wasSharing) _room?.Clear();
        }
        UpdateRoomControls();
    }

    private void StopSharing(object sender, RoutedEventArgs e) => SetSharing(false);

    private async Task LeaveRoom(string? note = null)
    {
        _joining?.Cancel();
        _joining = null;
        var room = _room;
        _room = null;
        _membership = null;
        _roomNotice = null;
        _reconnecting = false;
        _hidden.Clear();
        SetSharing(false);
        if (!_quitting)
        {
            ArrangeMembers();
            if (!Busy) ExampleStill(false);
            if (note != null) ReportRoom(note, true);
        }
        if (room != null) await room.DisposeAsync();
    }

    private void SendSample()
    {
        if (Busy || _room == null || !_room.Connected || _membership == null) return;
        var caption = _publisher.Sample(_prefs);
        if (!_room.Send(caption, _membership.Sender)) { RoomView.Note("连接暂不可用。", true); return; }
        var t = new Transcript(caption.Text, true);
        Preview.Clear();
        Preview.Feed(t, Now);
        _overlay!.Live.Feed(t, Now);
        _overlay.UpdateVisibility();
        RoomView.Note("已发送固定问候语与当前样式。");
        Wake();
    }

    private void OfflineTrial()
    {
        if (Busy || _room != null || _joining != null) return;
        HidePanel();
        PlayTrial(false);
    }

    private void PlayTrial(bool desktop)
    {
        EndTrial();
        Preview.Clear();
        _trialDesktop = desktop && _overlay != null;
        _trial = true;
        ReplayLabel.Text = "重播四人";
        DemoLabel.Text = "四人桌面试播";
        _playing = true;
        var now = Now;
        Member[] members = [new(1, "我"), new(2, "小夏"), new(3, "NOVA"), new(4, "阿星")];
        Transcript local = new("我在这里，听见了吗？", true);
        PreviewBoard.SetPeople(members, 1, _hidden, _prefs, now);
        Preview.Feed(local, now);
        if (_trialDesktop)
        {
            if (_overlay!.Positioning) _overlay.TogglePlacement();
            _overlay.Board.Clear();
            _overlay.Board.SetPeople(members, 1, _hidden, _prefs, now);
            _overlay.Live.Feed(local, now);
            _overlay.Align();
            _overlay.SetVisibility(true);
            SyncButtons();
        }
        void Simulate(int id, string style, string text, WordMark[]? marks = null)
        {
            var example = new Preferences { Hold = 3.3 + (id - 2) * .45 };
            example.SelectStyle(style);
            var sample = RoomCaption.Create(1, 1, new(text, true, marks), RoomLook.From(example));
            PreviewBoard.Receive(id, sample, now);
            if (_trialDesktop) _overlay!.Board.Receive(id, sample, now);
        }
        Simulate(2, "bubble", "Ciallo～  晚上好", [new(0, 7, WordEffect.Rainbow)]);
        Simulate(3, "pulse", "看，是流星！", [new(3, 2, WordEffect.Gold)]);
        Simulate(4, "comic", "快许个愿吧！");
        Wake();
    }

    private void EndTrial()
    {
        if (!_trial) return;
        _trial = false;
        _playing = false;
        ReplayLabel.Text = "重播动画";
        DemoLabel.Text = "桌面试播";
        PreviewBoard.Clear();
        PreviewBoard.SetPeople([], 0, _hidden, _prefs, Now);
        if (_trialDesktop)
        {
            _trialDesktop = false;
            _overlay!.Board.Clear();
            _overlay.Board.SetPeople([], 0, _hidden, _prefs, Now);
            _overlay.Align();
            _overlay.UpdateVisibility();
        }
    }
}
