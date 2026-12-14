using System.Globalization;
using System.Windows.Media.Imaging;

namespace VoxFloat.Captions;

/// <summary>Cache outlined faces as small premultiplied sprites, including the extrusion rim.</summary>
internal sealed class GlyphCache
{
    private readonly Dictionary<string, Face> _faces = [];
    private (double Size, int Font, int Ink, bool Animated, double Dpi) _key;
    private readonly record struct Face(double Advance, Rect Bounds, BitmapSource? Image);
    internal static readonly string[] Palette = ["#FFFFFF", "#FFE4A3", "#FFBFD9", "#A3F1FF", "#D8C4FF"];
    internal static readonly string[] Fonts = ["Microsoft YaHei UI", "DengXian", "SimHei"];
    private Typeface _font = null!;
    private Brush _paint = null!;
    private Pen _rim = null!, _depth = null!;
    private static readonly Brush Shadow = ColorBrush("#77111A37");

    public static SolidColorBrush ColorBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public void SetStyle(Preferences p, double size, double dpi)
    {
        var key = (size, p.Typeface, p.Ink, p.Animated, dpi);
        if (key == _key) return;
        _faces.Clear();
        _key = key;
        _font = new Typeface(new FontFamily(Fonts[p.Typeface]), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        _paint = ColorBrush(Palette[p.Ink]);
        _rim = new Pen(ColorBrush(p.Animated ? "#222139" : "#141622"), size * (p.Animated ? .097 : .084))
            { LineJoin = PenLineJoin.Round };
        _depth = new Pen(ColorBrush("#131326"), size * .104) { LineJoin = PenLineJoin.Round };
        _depth.Freeze();
        _rim.Freeze();
    }

    public double Measure(string text) => Get(text).Advance;

    public void Draw(DrawingContext context, string text)
    {
        var face = Get(text);
        if (face.Image != null) context.DrawImage(face.Image, face.Bounds);
    }

    private Face Get(string text)
    {
        if (_faces.TryGetValue(text, out var face)) return face;
        var (size, _, _, animated, dpi) = _key;
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            _font, size, _paint, dpi);
        double w = ft.WidthIncludingTrailingWhitespace;
        double spacing = size * (animated ? .079 : .025);
        if (string.IsNullOrWhiteSpace(text)) return new(w, Rect.Empty, null);

        var path = ft.BuildGeometry(new Point(-w * .5, -ft.Height * .5));
        if (path.Bounds.IsEmpty) return new(w, Rect.Empty, null);
        var area = path.Bounds;
        area.Inflate(.23 * size, .24 * size);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-area.X, -area.Y));
            if (animated)
            {
                dc.PushTransform(new TranslateTransform(size * .045, size * .133));
                dc.DrawGeometry(Shadow, _depth, path);
                dc.Pop();
                dc.PushTransform(new TranslateTransform(size * .03, size * .081));
                dc.DrawGeometry(_depth.Brush, _depth, path);
                dc.Pop();
                dc.PushTransform(new TranslateTransform(size * .014, size * .045));
                dc.DrawGeometry(_rim.Brush, _rim, path);
                dc.Pop();
            }
            // Stroke underneath opaque fill to retain narrow counters in Chinese glyphs.
            dc.DrawGeometry(_rim.Brush, _rim, path);
            dc.DrawGeometry(_paint, null, path);
            dc.Pop();
        }
        double scale = Math.Clamp(dpi * 1.28, 1.55, 2.5);
        int px = (int)Math.Ceiling(area.Width * scale), py = (int)Math.Ceiling(area.Height * scale);
        var image = new RenderTargetBitmap(px, py, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        area.Size = new Size(px / scale, py / scale);
        if (_faces.Count >= 320) _faces.Clear();
        return _faces[text] = new(w + spacing, area, image);
    }
}
