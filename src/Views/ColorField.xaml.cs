namespace VoxFloat.Views;

public partial class ColorField : UserControl
{
    private string _value = "#FFFFFF", _original = "";
    private double _h, _s, _v;
    private bool _writing;
    internal event Action<string>? Edited;

    public ColorField() { InitializeComponent(); Refresh(true); }

    internal string Value
    {
        get => _value;
        set
        {
            if (!Preferences.ValidHex(value)) return;
            _value = value.ToUpperInvariant();
            Refresh(true);
        }
    }

    internal static Color FromHsv(double h, double s, double v)
    {
        double n = h * 6;
        double f = n - Math.Floor(n);
        double p = v * (1 - s), q = v * (1 - s*f), t = v * (1 - s*(1-f));
        var (r,g,b) = ((int)n % 6) switch
        {
            0 => (v,t,p), 1 => (q,v,p), 2 => (p,v,t), 3 => (p,q,v), 4 => (t,p,v), _ => (v,p,q)
        };
        static byte Byte(double x) => (byte)Math.Round(Math.Clamp(x, 0, 1) * 255);
        return Color.FromRgb(Byte(r), Byte(g), Byte(b));
    }

    private void Decode()
    {
        var color = (Color)ColorConverter.ConvertFromString(_value);
        double r = color.R, g = color.G, b = color.B;
        double max = Math.Max(r, Math.Max(g,b));
        double delta = max - Math.Min(r, Math.Min(g,b));
        _v = max / 255;
        _s = max == 0 ? 0 : delta / max;
        if (delta > 0)
        {
            double h = max == r ? (g-b)/delta : max == g ? (b-r)/delta + 2 : (r-g)/delta + 4;
            _h = (h + 6) % 6 / 6;
        }
    }

    private void Refresh(bool decode, bool updateInput = true)
    {
        if (decode) Decode();
        Label.Text = _value;
        Swatch.Background = Sample.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_value));
        HueDot.Fill = BaseHue.Background = new SolidColorBrush(FromHsv(_h, 1, 1));
        Canvas.SetLeft(Dot, _s * Plane.ActualWidth - 6.5);
        Canvas.SetTop(Dot, (1 - _v) * Plane.ActualHeight - 6.5);
        Canvas.SetLeft(HueDot, _h * Spectrum.ActualWidth - 8);
        if (updateInput)
        {
            _writing = true;
            Hex.Text = _value;
            _writing = false;
        }
        InputFrame.BorderBrush = (Brush)FindResource("Line");
    }

    private void Open(object sender, RoutedEventArgs e)
    {
        _original = _value;
        Picker.IsOpen = true;
    }
    private void OnOpened(object? sender, EventArgs e)
    {
        Plane.UpdateLayout();
        Refresh(true);
        Hex.Focus();
        Hex.SelectAll();
    }
    private void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Value = _original;
            Edited?.Invoke(_value);
            Picker.IsOpen = false;
            e.Handled = true;
        }
        if (e.Key == Key.Enter) { Finish(sender, e); e.Handled = true; }
    }
    private void Finish(object sender, RoutedEventArgs e)
    {
        if (Preferences.ValidHex(Normalized)) Picker.IsOpen = false;
        else { Hex.Focus(); Hex.SelectAll(); }
    }
    private string Normalized => Hex.Text.StartsWith('#') ? Hex.Text : "#" + Hex.Text;
    private void Typed(object sender, TextChangedEventArgs e)
    {
        if (_writing) return;
        if (!Preferences.ValidHex(Normalized)) { InputFrame.BorderBrush = Brushes.IndianRed; return; }
        _value = Normalized;
        Refresh(true, false);
        Edited?.Invoke(_value);
    }

    private void StartDrag(object sender, MouseButtonEventArgs e)
    {
        ((Grid)sender).CaptureMouse();
        Drag(sender, e);
    }
    private void Drag(object sender, MouseEventArgs e)
    {
        var region = (Grid)sender;
        if (!region.IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed) { region.ReleaseMouseCapture(); return; }
        var p = e.GetPosition(region);
        double x = Math.Clamp(p.X / region.ActualWidth, 0, 1);
        if (region == Spectrum) _h = x;
        else { _s = x; _v = 1 - Math.Clamp(p.Y / region.ActualHeight, 0, 1); }
        var c = FromHsv(_h, _s, _v);
        string next = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        bool changed = next != _value;
        _value = next;
        Refresh(false);
        if (changed) Edited?.Invoke(next);
    }
    private void EndDrag(object sender, MouseButtonEventArgs e) => ((Grid)sender).ReleaseMouseCapture();
}
