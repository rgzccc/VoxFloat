using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using VoxFloat.Captions;
using VoxFloat.Streaming;

namespace VoxFloat;

public partial class MainWindow
{
    internal ObsOutput? Obs { get; private set; }
    private bool _desktopBeforeObs;
    private int _obsEpoch;
    private bool ObsOnly => Obs != null && _overlay?.Enabled == false;

    private void InitObsControls()
    {
        ObsView.CloseButton.Click += ClosePanel;
        ObsView.Enable.Click += async (_, _) =>
        {
            if (Obs != null) await StopObs();
            else StartObs();
        };
        ObsView.OnlyObs.Click += (_, _) => SetObsDesktop(ObsView.OnlyObs.IsChecked != true);
        ObsView.Sample.Click += (_, _) =>
        {
            if (Busy || Obs is not { Viewers: > 0 }) return;
            Obs.Sample(Sample(true));
            ObsView.Note("已发送试播字幕，请查看 OBS 预览画面。");
        };
        ObsView.Copy.Click += (_, _) =>
        {
            if (Obs == null) return;
            try
            {
                Clipboard.SetText(Obs.Url);
                ObsView.Note("已复制完整地址。请粘贴到浏览器源的「URL」栏，不要公开此地址。");
            }
            catch (ExternalException) { ObsView.Note("剪贴板正忙，请稍后重试。", true); }
        };
    }

    private void OpenObs(object sender, RoutedEventArgs args)
    {
        ShowPanel(true);
        InfoCard.Visibility = Visibility.Collapsed;
        ObsView.Visibility = Visibility.Visible;
        UpdateObs();
    }

    private void StartObs()
    {
        if (_quitting || Obs != null) return;
        int port = _prefs.ObsPort;
        try
        {
            Obs = new ObsOutput(_prefs, () => Now, () => _session?.Volume?.Value ?? 0);
        }
        catch (Exception ex) when (ex is SocketException or CryptographicException or InvalidOperationException or IOException)
        {
            UpdateObs();
            ObsView.Note("无法开启本机字幕源，请检查端口或账户权限后重试。", true);
            return;
        }
        // Joining an active recognition must not forward earlier buffered speech.
        _obsEpoch = _session?.BeginSharedSegment() ?? 0;
        Obs.Changed += UpdateObs;
        Obs.Failed += ObsFailed;
        _desktopBeforeObs = _overlay?.Enabled == true;
        SetObsDesktop(false);
        if (!_snapshot && !_prefs.Save())
            ObsView.Note("本次可以使用，但地址未能保存。重启后请重新复制。", true);
        else if (port != 0 && port != _prefs.ObsPort)
            ObsView.Note("原端口已被占用，请重新复制地址并更新 OBS 来源。", true);
    }

    private async void ObsFailed()
    {
        await StopObs();
        const string error = "字幕源渲染失败，已停止 OBS 输出。";
        ObsView.Note(error, true);
        _shell?.Hint(error);
    }

    private async Task StopObs()
    {
        if (Obs == null) return;
        var old = Obs;
        Obs = null;
        old.Changed -= UpdateObs;
        old.Failed -= ObsFailed;
        ObsView.Enable.IsEnabled = false;
        if (!_quitting) SetObsDesktop(_desktopBeforeObs);
        try { await old.DisposeAsync(); }
        finally { ObsView.Enable.IsEnabled = true; }
    }

    private void SetObsDesktop(bool enabled)
    {
        if (_overlay != null)
        {
            if (!enabled && _overlay.Positioning) _overlay.TogglePlacement();
            _overlay.SetVisibility(enabled);
            SyncButtons();
            if (Busy) LiveStatus(); else IdleStatus();
        }
        else UpdateObs();
    }

    private void UpdateObs()
    {
        if (_quitting) return;
        int viewers = Obs?.Viewers ?? 0;
        ObsLabel.Text = Obs == null ? "OBS 输出" : viewers == 0 ? "OBS 待连接" : "OBS 已连接";
        ObsIcon.Stroke = Obs == null ? Brushes.White : GlyphCache.ColorBrush(viewers == 0 ? "#FFDB92" : "#6AF1D2");
        if (ObsView.Visibility == Visibility.Visible)
            ObsView.Refresh(Obs, Busy, _overlay?.Enabled == true);
    }
}
