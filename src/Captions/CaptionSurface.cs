using VoxFloat.Audio;

namespace VoxFloat.Captions;

public sealed class CaptionSurface : FrameworkElement
{
    internal readonly CaptionScene Scene = new();
    private readonly GlyphCache _cache = new();
    private Preferences _style = new();
    private double _now;
    private int _revision = -1;
    private Size _area;
    private double _dpi;
    internal bool Preview { get; set; }
    internal bool HasText => Scene.Phrases.Count != 0;
    private static readonly Brush Plate = GlyphCache.ColorBrush("#AE111526");

    internal void Configure(Preferences style, double now)
    {
        _style = style;
        Scene.Restyle(style, now);
        Frame(now);
    }

    internal void Feed(Transcript text, double now)
    {
        Scene.Feed(text, now, _style);
        Frame(now);
    }

    internal void Clear()
    {
        Scene.Clear();
        InvalidateVisual();
    }

    internal void Frame(double now)
    {
        _now = now;
        Scene.Prune(now, _style.Animated);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!HasText || ActualWidth < 60 || ActualHeight < 50) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double em = Preview ? Math.Min(ActualHeight / 4.5, _style.Size * .96) : _style.Size;
        if (_revision != Scene.Revision || _area != RenderSize || _dpi != dpi)
        {
            _cache.SetStyle(_style, em, dpi);
            Scene.Layout(ActualWidth - em * 1.7, em, _cache.Measure, _now,
                _style.Animated && _area == RenderSize);
            _area = RenderSize;
            _revision = Scene.Revision;
            _dpi = dpi;
        }

        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.PushTransform(new TranslateTransform(ActualWidth / 2, ActualHeight * (Preview ? .48 : .43)));
        foreach (var phrase in Scene.Phrases)
        {
            if (_style.Backplate) DrawPlate(dc, phrase, em);
            foreach (var c in phrase.Letters)
            {
                if (!c.Visible || string.IsNullOrWhiteSpace(c.Text)) continue;
                var point = c.Position(_now);
                double age = _now - c.Birth, exit = _now - phrase.FallAt;
                if (_style.Animated)
                {
                    if (age < 0) continue;
                    DrawAnimated(dc, c, phrase.Raised, point, em, age, exit - c.Stagger);
                }
                else
                {
                    double alpha = 1 - Math.Clamp(exit / .26, 0, 1);
                    if (alpha < 1) dc.PushOpacity(alpha);
                    dc.PushTransform(new TranslateTransform(point.X, point.Y));
                    _cache.Draw(dc, c.Text);
                    dc.Pop();
                    if (alpha < 1) dc.Pop();
                }
            }
        }
        dc.Pop();
        dc.Pop();
    }

    private void DrawPlate(DrawingContext dc, Phrase phrase, double em)
    {
        var area = Rect.Empty;
        foreach (var c in phrase.Letters)
        {
            if (!c.Visible) continue;
            var pos = c.Position(_now);
            area.Union(new Rect(pos.X - c.Width / 2, pos.Y - .6 * em, c.Width, em * 1.3));
        }
        if (area.IsEmpty) return;
        area.Inflate(em * .36, em * .08);
        dc.PushOpacity(Math.Clamp(1 - (_now - phrase.FallAt) / .24, 0, 1));
        dc.DrawRoundedRectangle(Plate, null, area, em * .25, em * .25);
        dc.Pop();
    }

    private void DrawAnimated(DrawingContext dc, Letter c, bool raised, Point p, double em,
                              double age, double fall)
    {
        // Rotate each glyph on three local axes, then project its basis onto the screen.
        // Positive Z comes towards the viewer. A little overshoot settles into a flat reading plane.
        double u = Math.Clamp(age / .395, 0, 1);
        double a = 1 - u;
        double arrive = a * a * (2.28 * a - 1.28);
        double pitch = (.46 + c.Spin * .12) * arrive;
        double yaw = (-.72 + c.Depth * .19) * arrive;
        double roll = c.Variation * .27 * arrive;
        double z = (.375 + c.Depth * .04) * arrive;
        double alpha = Math.Min(1, u * 3.5);
        double x = p.X + (.70 + c.Spin * .23) * em * arrive;
        double y = p.Y - (.88 + c.Depth * .18) * em * arrive;
        double shrink = 1;

        if (fall > 0)
        {
            double t = fall / (1.02 + c.Depth * .09);
            if (t >= 1) return;
            // Initial upward impulse, then gravity. Dim outgoing lines before they
            // descend through later speech so a busy exchange stays readable.
            x += em * (-.56 + c.Variation * 1.52) * t;
            y += em * (6.8 * t * t - (2.82 + c.Spin * .52) * t);
            z += c.Depth * .19 * t;
            pitch += c.Depth * 1.28 * t;
            yaw += c.Spin * 1.04 * t;
            roll += (c.Variation * 2.92 - .22) * t;
            shrink = (1 + .12 * Math.Sin(Math.Min(1, t * 3) * Math.PI)) * (1 - Smooth((t - .52) / .48));
            alpha *= 1 - Smooth(raised ? (t - .19) / .36 : (t - .54) / .45);
        }

        if (alpha <= .01) return;
        var perspective = shrink / (1 - z);
        var (sx, cx) = Math.SinCos(pitch);
        var (sy, cy) = Math.SinCos(yaw);
        var (sz, cz) = Math.SinCos(roll);
        var basis = new Matrix(cz * cy, sz * cy, cz * sy * sx - sz * cx, sz * sy * sx + cz * cx, 0, 0);
        basis.Scale(perspective, perspective);
        basis.Translate(x, y);
        if (alpha < 1) dc.PushOpacity(alpha);
        dc.PushTransform(new MatrixTransform(basis));
        _cache.Draw(dc, c.Text);
        dc.Pop();
        if (alpha < 1) dc.Pop();
    }

    private static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
