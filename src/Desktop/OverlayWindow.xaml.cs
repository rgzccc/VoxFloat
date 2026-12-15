using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace VoxFloat.Desktop;

public partial class OverlayWindow : Window
{
    private readonly Preferences _prefs;
    private readonly nint _hwnd;
    private bool _enabled = true;
    internal bool Positioning { get; private set; }
    internal bool Enabled => _enabled;
    internal event Action? Positioned;
    private const int ExStyle = -20, ToolWindow = 0x80, NoActivate = 0x08000000, ClickThrough = 0x20;

    internal OverlayWindow(Preferences prefs)
    {
        _prefs = prefs;
        InitializeComponent();
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        ApplyStyle();
        Align();
    }

    private void ApplyStyle()
    {
        int bits = GetWindowLong(_hwnd, ExStyle) | ToolWindow | NoActivate;
        SetWindowLong(_hwnd, ExStyle, Positioning ? bits & ~ClickThrough : bits | ClickThrough);
    }

    internal void Align()
    {
        var screen = Forms.Screen.AllScreens.FirstOrDefault(m => m.DeviceName == _prefs.Monitor) ?? Forms.Screen.PrimaryScreen!;
        var area = screen.WorkingArea;
        // Native monitor bounds are physical pixels. Compute the target monitor's own DPI.
        var monitor = MonitorFromPoint(new System.Drawing.Point(area.Left + 1, area.Top + 1), 2);
        if (GetDpiForMonitor(monitor, 0, out uint dpi, out _) != 0) dpi = 96;
        double scale = dpi / 96d;
        int w = Math.Min((int)(1120 * scale), (int)(area.Width * .965));
        double height = Board.Lanes == 1 ? Math.Max(210, _prefs.Size * 5.78) :
            Board.Rows * Math.Max(136, _prefs.Size * 3.72);
        int h = Math.Min((int)(height * scale), area.Height);
        int x = (int)Math.Clamp(area.Width * _prefs.X - w * .5, 0, area.Width - w);
        int y = (int)Math.Clamp(area.Height * _prefs.Y - h * .43, 0, area.Height - h);
        SetWindowPos(_hwnd, -1, area.Left + x, area.Top + y, w, h, 0x0010);
    }

    internal void SetVisibility(bool enabled)
    {
        _enabled = enabled;
        UpdateVisibility();
    }

    internal void UpdateVisibility()
    {
        if (Positioning || (Board.HasText && _enabled))
        {
            if (!IsVisible) { Show(); Align(); }
        }
        else if (IsVisible) Hide();
    }

    internal void TogglePlacement()
    {
        Positioning = !Positioning;
        Handle.Visibility = Positioning ? Visibility.Visible : Visibility.Collapsed;
        ApplyStyle();
        if (!Positioning) { Remember(); Positioned?.Invoke(); }
        Align();
        UpdateVisibility();
    }

    private void Remember()
    {
        var display = Forms.Screen.FromHandle(_hwnd);
        var bounds = display.WorkingArea;
        GetWindowRect(_hwnd, out var rect);
        _prefs.Monitor = display.DeviceName;
        _prefs.X = ((rect.Left + rect.Right) * .5 - bounds.Left) / bounds.Width;
        _prefs.Y = (rect.Top + (rect.Bottom - rect.Top) * .43 - bounds.Top) / bounds.Height;
    }

    private void Drag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        Remember();
        Align();
    }
    private void Restore(object sender, RoutedEventArgs e)
    {
        _prefs.X = .5; _prefs.Y = .78; _prefs.Monitor = "";
        Align();
    }
    private void Done(object sender, RoutedEventArgs e) => TogglePlacement();

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(System.Drawing.Point point, uint fallback);
    [DllImport("Shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
}
