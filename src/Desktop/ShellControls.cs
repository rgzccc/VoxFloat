using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace VoxFloat.Desktop;

internal sealed class ShellControls : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripItem _toggle, _hide;
    private readonly Forms.ToolStripItem _sharing;
    internal event Action? StopSharing;
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private readonly System.Drawing.Icon _logo;
    private readonly Window _window;
    internal ShellControls(Window window, Action restore, Action toggle, Action hide, Action place, Action exit)
    {
        _window = window;
        _source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        _source.AddHook(Handle);
        _menu = new Forms.ContextMenuStrip();
        _menu.Items.Add("打开浮言", null, (_, _) => restore());
        _toggle = _menu.Items.Add("开始识别", null, (_, _) => toggle());
        _sharing = _menu.Items.Add("停止共享字幕", null, (_, _) => StopSharing?.Invoke());
        _sharing.Visible = false;
        _hide = _menu.Items.Add("隐藏桌面字幕", null, (_, _) => hide());
        _menu.Items.Add("调整位置", null, (_, _) => place());
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add("退出浮言", null, (_, _) => exit());
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/VoxFloat;component/Assets/VoxFloat.ico")).Stream;
        _logo = new System.Drawing.Icon(stream, 32, 32);
        _icon = new Forms.NotifyIcon { Icon = _logo, ContextMenuStrip = _menu, Text = "浮言 · 已就绪", Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) restore(); };
    }

    public void Update(bool running, bool visible, bool sharing = false, bool cloud = false)
    {
        _sharing.Visible = sharing;
        _toggle.Text = running ? "停止识别" : cloud ? "开始云端识别" : "开始识别";
        _hide.Text = visible ? "隐藏桌面字幕" : "显示桌面字幕";
        string state = running ? (cloud ? "云端识别 · 上传音频中" : "本地识别中") : (cloud ? "云端识别已选" : "已停止");
        _icon.Text = "浮言 · " + state + (sharing ? " · 已开启房间共享" : "");
    }

    public void Hint(string info)
    {
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized)
            _icon.ShowBalloonTip(2200, "浮言 VoxFloat", info, Forms.ToolTipIcon.Info);
    }

    public bool Bind(char key, Action action)
    {
        if (!RegisterHotKey(_source.Handle, key, 0x4003, key)) return false;
        _actions.Add(key, action);
        return true;
    }
    private nint Handle(nint hwnd, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg == 0x0312 && _actions.TryGetValue((int)wp, out var action))
        {
            handled = true;
            _window.Dispatcher.InvokeAsync(action);
        }
        return 0;
    }

    internal void UnbindAll()
    {
        foreach (var key in _actions.Keys) UnregisterHotKey(_source.Handle, key);
        _actions.Clear();
    }

    public void Dispose()
    {
        UnbindAll();
        _source.RemoveHook(Handle);
        _icon.Visible = false;
        _icon.Dispose();
        _logo.Dispose();
        _menu.Dispose();
    }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}
