using System.Globalization;
using VoxFloat.Vocabulary;

namespace VoxFloat.Captions;

/// <summary>Per-word color is cached. The confirmation gesture runs once, even when a partial is revised many times.</summary>
internal static class WordAccents
{
    internal static int Apply(Letter c, Phrase phrase, bool pulse, double em, double now, ref GlyphPose pose)
    {
        var effect = c.Effect;
        if (effect == WordEffect.None && pulse)
        {
            if (c.Text is "！" or "!") effect = WordEffect.Punch;
            else if (c.Text is "？" or "?" or "—") effect = WordEffect.Gold;
        }
        if (effect == WordEffect.None) return 0;
        if (phrase.Confirmed is double start && now >= start && now < phrase.EffectUntil)
        {
            double t = (now - start) / .38;
            if (effect == WordEffect.Punch)
            {
                double k = Math.Sin(t * Math.PI) * Math.Exp(-2.8 * t);
                pose = pose with { Scale = pose.Scale * (1 + k * .48), Y = pose.Y - em * .25 * k,
                    Roll = pose.Roll + k * c.Variation * .13 };
            }
            if (effect == WordEffect.Rainbow)
            {
                double wave = Math.Sin(t * Math.PI) * Math.Sin(t * Math.Tau - c.EffectIndex * .9);
                pose = pose with { Y = pose.Y - em * .13 * wave };
            }
        }
        return effect switch { WordEffect.Gold => 1, WordEffect.Punch => 2, _ => 3 + c.EffectIndex % 6 };
    }
}

/// <summary>Heavy extruded type with an oblique entry and a short diagonal release.</summary>
internal sealed class PulseStyle : CaptionStyle
{
    internal override string Id => "pulse";
    internal override bool HasDepth => true;
    internal override bool SupportsPointer => true;
    internal override double Entrance => .31;
    internal override double Lifetime(FallSettings motion) => .46;
    internal override Camera View(Vector tilt, double width, double em) => new(tilt * .62 + new Vector(.12, -.13), width, em);
    internal override GlyphPose Pose(Letter c, Phrase phrase, Point origin, double em, double now)
    {
        double t = Math.Clamp((now - c.Birth) / Entrance, 0, 1);
        double outT = Math.Clamp((now - phrase.FallAt - c.Stagger * .37) / .30, 0, 1);
        double enter = (1 - t) * (1 - t);
        double rebound = Math.Sin(t * Math.PI) * (1 - t);
        return new(origin.X - em * (.74 * enter - outT * outT * 1.6),
            origin.Y + em * (.45 * enter - .15 * rebound - outT * .6),
            Math.Min(1, t * 4) * (1 - outT), 1 + .30 * enter + .15 * rebound - outT * .27,
            enter * -.29, enter * -.40, -.023 + enter * .16 * c.Spin + .16 * outT * c.Variation);
    }
}

internal abstract class PanelStyle : CaptionStyle
{
    internal abstract void DrawFrame(DrawingContext dc, Rect area, double em, string name, Brush accent, double dpi);
    internal abstract Matrix Transform(Rect area, double em, double entering, double leaving);
    internal override GlyphPose Pose(Letter c, Phrase p, Point at, double em, double now)
    {
        var t = Math.Clamp((now - c.Birth) / .18, 0, 1);
        return new(at.X, at.Y + em * .2 * (1 - t) * (1 - t), Math.Min(1, t * 2.6));
    }

    protected static StreamGeometry Polygon(params Point[] points)
    {
        var shape = new StreamGeometry();
        using (var ctx = shape.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            for (int i = 1; i < points.Length; ++i) ctx.LineTo(points[i], true, false);
        }
        shape.Freeze();
        return shape;
    }

    protected static readonly Brush Shadow = GlyphCache.ColorBrush("#60101933");
    protected static readonly Brush Slate = GlyphCache.ColorBrush("#F3131423");
    protected static readonly Brush Snow = GlyphCache.ColorBrush("#FFFFFF");
}

internal sealed class BubbleStyle : PanelStyle
{
    internal override string Id => "bubble";
    internal override double Entrance => .36;
    internal override double Lifetime(FallSettings motion) => .36;
    private static readonly Brush Lagoon = GlyphCache.CreateFill("vertical", "#EE154D5A", "#F3162B46", 1);
    private static readonly Pen Tint = new(GlyphCache.ColorBrush("#887CFCED"), 1.3);

    internal override Matrix Transform(Rect area, double em, double entering, double leaving)
    {
        var transform = Matrix.Identity;
        var scale = 1 - .22 * Math.Pow(1 - entering, 3) + .038 * Math.Sin(Math.PI * entering) - .08 * leaving;
        transform.ScaleAt(scale, scale, area.X + area.Width * .5, area.Bottom);
        transform.Translate(0, em * (.24 * (1 - entering) - .52 * leaving * leaving));
        return transform;
    }

    internal override void DrawFrame(DrawingContext dc, Rect area, double em, string name, Brush accent, double dpi)
    {
        area.Inflate(em * .25, em * .065);
        double r = Math.Min(em * .63, area.Width * .4);
        var shadow = area;
        shadow.Offset(0, em * .11);
        dc.DrawRoundedRectangle(Shadow, null, shadow, r, r);
        dc.DrawRoundedRectangle(Lagoon, Tint, area, r, r);
        // A hand-cut tail and a tiny satellite dot keep the bubble legible even for one syllable.
        double x = area.Left + Math.Min(area.Width * .36, em * 1.45), y = area.Bottom;
        var tail = new StreamGeometry();
        using (var g = tail.Open())
        {
            g.BeginFigure(new(x - .24 * em, y - .04 * em), true, true);
            g.QuadraticBezierTo(new(x - .20 * em, y + .22 * em), new(x - .31 * em, y + .37 * em), true, true);
            g.QuadraticBezierTo(new(x + .12 * em, y + .28 * em), new(x + .28 * em, y - .04 * em), true, true);
        }
        dc.DrawGeometry(GlyphCache.ColorBrush("#162B46"), null, tail);
        dc.DrawEllipse(accent, null, new(x - .49 * em, y + .46 * em), em * .068, em * .068);
        dc.DrawRoundedRectangle(accent, null, new Rect(area.Left + r * .74, area.Top - .035 * em,
            Math.Min(area.Width * .26, 1.04 * em), .075 * em), .04 * em, .04 * em);
    }
}

internal sealed class ComicStyle : PanelStyle
{
    internal override string Id => "comic";
    internal override double Entrance => .27;
    internal override double Lifetime(FallSettings motion) => .25;
    private static readonly Brush Coral = GlyphCache.ColorBrush("#FF4268");

    internal override Matrix Transform(Rect area, double em, double entering, double leaving)
    {
        var transform = Matrix.Identity;
        double t = Math.Pow(1 - entering, 3);
        transform.Translate(em * (-1.1 * t + .14 * Math.Sin(entering * Math.PI) + 1.4 * leaving * leaving), 0);
        return transform;
    }

    internal override void DrawFrame(DrawingContext dc, Rect area, double em, string name, Brush accent, double dpi)
    {
        area.Inflate(.20 * em, .045 * em);
        double l = area.Left, r = area.Right, t = area.Top, b = area.Bottom;
        var edge = Polygon(new(l, t + .07 * em), new(r + .11 * em, t - .10 * em),
            new(r - .05 * em, b - .22 * em), new(r + .23 * em, b),
            new(r - .62 * em, b + .025 * em), new(l + .36 * em, b + .10 * em),
            new(l - .19 * em, b + .35 * em), new(l + .04 * em, b - .2 * em));
        dc.PushTransform(new TranslateTransform(.13 * em, .13 * em));
        dc.DrawGeometry(Coral, null, edge);
        dc.Pop();
        dc.DrawGeometry(Slate, new Pen(Slate, em * .16) { LineJoin = PenLineJoin.Round }, edge);
        dc.DrawGeometry(Slate, new Pen(Snow, Math.Max(1.5, em * .067)) { LineJoin = PenLineJoin.Round }, edge);
        var label = new FormattedText(name.Length > 0 ? name : "VOX", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), Math.Max(em * .36, 10), Snow, dpi);
        label.MaxTextWidth = Math.Max(em * 1.6, Math.Min(em * 5, area.Width - .5 * em));
        label.MaxLineCount = 1;
        label.Trimming = TextTrimming.CharacterEllipsis;
        double x = l + .14 * em, y = t - label.Height + .03 * em;
        dc.PushTransform(new RotateTransform(-4, x, t));
        dc.DrawGeometry(Coral, null, Polygon(new(x - .07 * em, y), new(x + label.Width + .48 * em, y),
            new(x + label.Width + .3 * em, t + .12 * em), new(x - .2 * em, t + .12 * em)));
        dc.DrawText(label, new(x + .11 * em, y));
        dc.Pop();
    }
}
