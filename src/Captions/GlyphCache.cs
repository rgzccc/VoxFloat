using System.Globalization;
using System.Windows.Media.Imaging;

namespace VoxFloat.Captions;

/// <summary>The material depends on the chosen colors, font and screen DPI.
/// Pointer position, light, projected depth and motion never rebuild the glyphs.</summary>
internal sealed class GlyphCache
{
    private readonly record struct Material(double Size, double Dpi, int Typeface, bool LightFace, bool HasDepth,
        string FillMode, string Primary, string Secondary, double Blend, string Outline, double Stroke);
    private readonly record struct Face(Rect Bounds, BitmapSource? Image, BitmapSource? Edge);
    private readonly Dictionary<(string Text, int Ink), Face> _faces = [];
    private readonly Dictionary<string, double> _advances = [];
    private Material _key;
    private long _pixels;
    internal static readonly string[] Fonts = ["Microsoft YaHei UI", "DengXian", "SimHei"];
    private Typeface _font = null!;
    private Brush _paint = null!;
    private Pen? _rim;
    private Pen? _side;
    private static readonly Brush EdgePaint = CreateFill("vertical", "#604074", "#1C173D", 1);
    private static readonly Brush[] Accents = [
        CreateFill("vertical", "#FFF493", "#FFAD30", .6), ColorBrush("#FF5F74"),
        ColorBrush("#FF89C3"), ColorBrush("#FFAE62"), ColorBrush("#FFF281"),
        ColorBrush("#79F4BD"), ColorBrush("#67E7FF"), ColorBrush("#BBA4FF")
    ];
    private static readonly Pen AccentEdge = new(ColorBrush("#AC271D41"), 1.8) { LineJoin = PenLineJoin.Round };

    public static SolidColorBrush ColorBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    internal static Brush CreateFill(string mode, string primary, string secondary, double blend)
    {
        var start = ColorBrush(primary);
        if (mode == "solid" || primary == secondary) return start;
        var end = ColorBrush(secondary);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = mode == "horizontal" ? new Point(1, 0) : new Point(0, 1),
            SpreadMethod = GradientSpreadMethod.Pad
        };
        // Coincident stops give a crisp split. Increasing their distance softens it.
        double half = Math.Clamp(blend, 0, 1) * .5;
        brush.GradientStops.Add(new GradientStop(start.Color, .5 - half));
        brush.GradientStops.Add(new GradientStop(end.Color, .5 + half));
        brush.Freeze();
        return brush;
    }

    public void SetStyle(Preferences p, double size, double dpi)
    {
        var style = CaptionStyle.From(p);
        var key = new Material(size, dpi, p.Typeface, p.LightFace, style.HasDepth, p.FillMode,
            p.PrimaryColor, p.SecondaryColor, p.Blend, p.OutlineColor, p.OutlineWidth);
        if (key == _key) return;
        _faces.Clear();
        _advances.Clear();
        _pixels = 0;
        _key = key;
        _font = new Typeface(new FontFamily(Fonts[p.Typeface]), FontStyles.Normal,
            p.LightFace ? FontWeights.Normal : FontWeights.Bold, FontStretches.Normal);
        _paint = CreateFill(p.FillMode, p.PrimaryColor, p.SecondaryColor, p.Blend);
        _rim = p.OutlineWidth > 0 ? new Pen(ColorBrush(p.OutlineColor), p.OutlineWidth * 2)
            { LineJoin = PenLineJoin.Round } : null;
        _side = new Pen(EdgePaint, p.OutlineWidth * 2 + size * .014) { LineJoin = PenLineJoin.Round };
        _rim?.Freeze();
        _side.Freeze();
    }

    private FormattedText Format(string text) => new(text, CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight, _font, _key.Size, _paint, _key.Dpi);

    // Layout can visit hundreds of graphemes on each partial update. Only
    // rasterize the ones a frame actually paints, never the scrolled-out rows.
    public double Measure(string text)
    {
        if (_advances.TryGetValue(text, out var width)) return width;
        if (_advances.Count >= 1024) _advances.Clear();
        double spacing = Math.Max(_key.Size * (_key.HasDepth ? .062 : .024), _key.Stroke * 1.65);
        return _advances[text] = Format(text).WidthIncludingTrailingWhitespace +
            (string.IsNullOrWhiteSpace(text) ? 0 : spacing);
    }

    public void Trim(IEnumerable<Phrase> phrases)
    {
        // Keep the active set intact on high-DPI screens, even when several
        // phrases overlap. Evict only on re-layout, never during flight.
        if (_faces.Count < 320 && _pixels < 5_000_000) return;
        var active = phrases.SelectMany(p => p.Letters).Where(c => c.Visible).Select(c => c.Text).ToHashSet();
        foreach (var (text, face) in _faces)
        {
            if (active.Contains(text.Text)) continue;
            if (face.Image is { } image)
                _pixels -= (long)image.PixelWidth * image.PixelHeight * (_key.HasDepth ? 2 : 1);
            _faces.Remove(text);
        }
    }

    public void Draw(DrawingContext dc, string text, ProjectedGlyph projected, int ink = 0)
    {
        var face = Get(text, ink);
        var basis = projected.Basis;
        if (face.Image == null || Math.Abs(basis.Determinant) < .001) return;
        dc.PushTransform(new MatrixTransform(basis));
        if (face.Edge != null)
        {
            // Stack the sides along the projected normal. Only offsets change as
            // the viewer moves, so both sprites are shared by every frame.
            var inverse = basis;
            inverse.Invert();
            Vector offset = inverse.Transform(projected.Depth * _key.Size);
            var bounds = face.Bounds;
            var shadow = bounds;
            shadow.Offset(offset * 1.42);
            dc.PushOpacity(.38);
            dc.DrawImage(face.Edge, shadow);
            dc.Pop();

            int steps = Math.Clamp((int)Math.Ceiling(offset.Length / 1.15), 2, 7);
            for (int i = steps; i >= 0; i--)
            {
                var layer = bounds;
                layer.Offset(offset * ((double)i / steps));
                dc.DrawImage(face.Edge, layer);
            }

            // A narrow reflection of the face on the bevel responds to the
            // plane's orientation relative to the upper-left key light.
            var bevel = bounds;
            bevel.Offset(offset * .34);
            dc.PushOpacity(projected.Light);
            dc.DrawImage(face.Image, bevel);
            dc.Pop();
        }
        dc.DrawImage(face.Image, face.Bounds);
        dc.Pop();
    }

    private Face Get(string text, int ink)
    {
        if (_faces.TryGetValue((text, ink), out var face)) return face;
        double size = _key.Size;
        var ft = Format(text);
        double w = ft.WidthIncludingTrailingWhitespace;

        var path = ft.BuildGeometry(new Point(-w * .5, -ft.Height * .5));
        if (path.Bounds.IsEmpty) return _faces[(text, ink)] = default;
        var area = path.Bounds;
        double pad = _key.Stroke + size * .035 + 1;
        area.Inflate(pad, pad);
        double scale = Math.Clamp(_key.Dpi * 1.32, 1.75, 2.5);
        int px = (int)Math.Ceiling(area.Width * scale), py = (int)Math.Ceiling(area.Height * scale);
        area.Size = new Size(px / scale, py / scale);

        BitmapSource Rasterize(bool side)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-area.X, -area.Y));
                if (side) dc.DrawGeometry(EdgePaint, _side, path);
                else
                {
                    // Keep the fill intact even with large outlines on complex CJK letters.
                    var rim = ink != 0 && _key.Stroke < 1 ? AccentEdge : _rim;
                    if (rim != null) dc.DrawGeometry(rim.Brush, rim, path);
                    dc.DrawGeometry(ink == 0 ? _paint : Accents[ink - 1], null, path);
                }
                dc.Pop();
            }
            var image = new RenderTargetBitmap(px, py, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return image;
        }

        _pixels += (long)px * py * (_key.HasDepth ? 2 : 1);
        return _faces[(text, ink)] = new(area, Rasterize(false), _key.HasDepth ? Rasterize(true) : null);
    }
}
