using VoxFloat.Audio;
using System.Globalization;

namespace VoxFloat.Captions;

public sealed class CaptionSurface : FrameworkElement
{
    internal readonly CaptionScene Scene = new();
    private readonly GlyphCache _cache = new();
    private readonly TiltSpring _tilt = new();
    private Preferences _settings = new();
    private CaptionStyle _style;
    public CaptionSurface() => _style = CaptionStyle.From(_settings);

    private double _now;
    private int _revision = -1;
    private Size _area;
    private double _dpi;
    private bool _snapLayout;
    internal bool Preview { get; set; }
    internal string Speaker { get; set; } = "";
    internal Brush Accent { get; set; } = GlyphCache.ColorBrush("#8DFFEE");
    internal bool Compact { get; set; }
    internal bool HasText => Scene.Phrases.Count != 0;
    internal bool PointerMoving => HasText && _tilt.Moving;
    private static readonly Brush Plate = GlyphCache.ColorBrush("#AE111526");
    private static readonly Brush NamePlate = GlyphCache.ColorBrush("#DC17213A");
    private FormattedText? _name;
    private (string, double, double) _nameKey;

    internal void Configure(Preferences style, double now)
    {
        _settings = style;
        _style = CaptionStyle.From(style);
        if (!style.FollowMouse || style.GameMode || !_style.SupportsPointer) _tilt.Reset();
        _snapLayout = true;
        Scene.Restyle(style, now);
        Frame(now);
    }

    internal void SetPointer(Vector normalized)
    {
        if (_settings.FollowMouse && !_settings.GameMode && _style.SupportsPointer && HasText) _tilt.Aim(normalized);
        else _tilt.Reset();
    }

    internal double NextFrameAt(double now) => PointerMoving ? now : Scene.NextFrameAt(now, _style);

    internal void Feed(Transcript text, double now)
    {
        // A card or bubble shows a single phrase. Once replaced it should never
        // shift the nameplate or resurface after a shorter following sentence.
        if (_style is PanelStyle && Scene.Phrases.LastOrDefault()?.Confirmed != null) Scene.Clear();
        Scene.Feed(text, now, _settings);
        Frame(now);
    }

    internal void Clear()
    {
        Scene.Clear();
        _tilt.Reset();
        InvalidateVisual();
    }

    internal bool AdvanceIfDue(double now)
    {
        // Check the last painted time. Checking only "now" would skip the
        // final resting pose if a busy dispatcher missed the whole entrance.
        if (!HasText || now >= _now && NextFrameAt(_now) > now) return false;
        Frame(now);
        return true;
    }

    internal void Frame(double now)
    {
        _tilt.Advance(now - _now);
        _now = now;
        Scene.Prune(now, _style);
        if (!HasText) _tilt.Reset();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!HasText || ActualWidth < 60 || ActualHeight < 50) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double em = Preview ? Math.Min(ActualHeight / 4.5, _settings.Size * .96) : _settings.Size;
        if (Compact) em = Math.Min(ActualHeight / 4.15, _settings.Size * .80);
        var panel = _style as PanelStyle;
        if (_revision != Scene.Revision || _area != RenderSize || _dpi != dpi)
        {
            _cache.SetStyle(_settings, em, dpi);
            double width = Math.Max(em, ActualWidth - em * (panel == null ? 1.7 : 2.35));
            if (_style.SupportsPointer && _settings.FollowMouse) width = Math.Min(width, ActualWidth * .9);
            Scene.Layout(width, em, _cache.Measure, _now, !_snapLayout && _style.InterpolatesLayout && _area == RenderSize,
                _settings.MaxChars);
            _cache.Trim(Scene.Phrases);
            _snapLayout = false;
            _area = RenderSize;
            _revision = Scene.Revision;
            _dpi = dpi;
        }

        var view = _style.View(_tilt.Position, ActualWidth, em);
        // Keep two lines inside a shallow preview, even at the nearest corner
        // of a tilted plane. Flying glyphs never move this resting baseline.
        double baseline = ActualHeight * (Compact ? .58 : Preview ? .48 : .43);
        Span<Rect> plates = stackalloc Rect[Scene.Phrases.Count];
        bool name = Compact && _style is not ComicStyle && Speaker.Length > 0;
        if (name || panel != null || _settings.Backplate || _tilt.Position != default)
        {
            for (int i = 0; i < plates.Length; i++)
            {
                plates[i] = RestBounds(Scene.Phrases[i], em, view);
                if (!plates[i].IsEmpty)
                    baseline = Math.Max(baseline, 1 - plates[i].Top + (_style is ComicStyle ? em * .83 : name ? Math.Max(22, em * .94) : 0));
            }
        }

        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.PushTransform(new TranslateTransform(ActualWidth / 2, baseline));
        if (name && !plates[^1].IsEmpty)
        {
            double top = plates[^1].Top;
            foreach (var rect in plates) if (!rect.IsEmpty) top = Math.Min(top, rect.Top);
            DrawName(dc, top, em, dpi, Scene.Phrases[^1]);
        }
        for (int i = 0; i < Scene.Phrases.Count; i++)
        {
            var phrase = Scene.Phrases[i];
            double visibility = phrase.Visibility(_now);
            if (visibility <= .01) continue;
            // One balloon or card per speaker. Two phrases never draw overlapping frames.
            if (panel != null)
            {
                if (i != Scene.Phrases.Count - 1 || plates[i].IsEmpty) continue;
                double enter = Math.Clamp((_now - phrase.Letters[0].Birth) / panel.Entrance, 0, 1);
                double leave = Math.Clamp((_now - phrase.FallAt) / panel.Lifetime(phrase.Motion), 0, 1);
                dc.PushOpacity(Math.Min(1, enter * 3) * (1 - leave));
                dc.PushTransform(new MatrixTransform(panel.Transform(plates[i], em, enter, leave)));
                panel.DrawFrame(dc, plates[i], em, Speaker, Accent, dpi);
            }
            else if (_settings.Backplate && !plates[i].IsEmpty)
            {
                dc.PushOpacity(visibility * Math.Clamp(1 - (_now - phrase.FallAt) / .24, 0, 1));
                dc.DrawRoundedRectangle(Plate, null, plates[i], em * .25, em * .25);
                dc.Pop();
            }
            foreach (var c in phrase.Letters)
            {
                if (!c.Visible || string.IsNullOrWhiteSpace(c.Text)) continue;
                var pose = _style.Pose(c, phrase, c.Position(_now), em, _now);
                double alpha = pose.Alpha * visibility;
                if (alpha <= .01) continue;
                if (alpha < 1) dc.PushOpacity(alpha);
                int ink = _settings.WordEffects ? WordAccents.Apply(c, phrase, _style is PulseStyle, em, _now, ref pose) : 0;
                _cache.Draw(dc, c.Text, view.Project(pose), ink);
                if (alpha < 1) dc.Pop();
            }
            if (panel != null) { dc.Pop(); dc.Pop(); }
        }
        dc.Pop();
        dc.Pop();
    }

    private void DrawName(DrawingContext dc, double top, double em, double dpi, Phrase phrase)
    {
        var fontSize = Math.Clamp(em * .47, 11, 16);
        if (_name == null || _nameKey != (Speaker, fontSize, dpi))
        {
            _name = new FormattedText(Speaker, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold,
                    FontStretches.Normal), fontSize, Brushes.White, dpi) { MaxTextWidth = 160, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            _nameKey = (Speaker, fontSize, dpi);
        }
        var h = _name.Height + 5;
        var w = _name.Width + 28;
        var y = top - h - 3;
        dc.PushOpacity(Math.Clamp(1 - (_now - phrase.FallAt) / .23, 0, 1));
        dc.DrawRoundedRectangle(NamePlate, null, new Rect(-w / 2, y, w, h), h / 2, h / 2);
        dc.DrawEllipse(Accent, null, new Point(-w / 2 + 10, y + h / 2), 3, 3);
        dc.DrawText(_name, new Point(-w / 2 + 17, y + 2));
        dc.Pop();
    }

    private Rect RestBounds(Phrase phrase, double em, Camera view)
    {
        var area = Rect.Empty;
        foreach (var c in phrase.Letters)
        {
            if (!c.Visible) continue;
            var pos = c.Position(_now);
            double left = pos.X - c.Width / 2, right = pos.X + c.Width / 2;
            double top = pos.Y - .6 * em, bottom = pos.Y + .7 * em;
            area.Union(view.Project(left, top));
            area.Union(view.Project(right, top));
            area.Union(view.Project(left, bottom));
            area.Union(view.Project(right, bottom));
        }
        if (!area.IsEmpty) area.Inflate(em * .36, em * .08 + _settings.OutlineWidth);
        return area;
    }
}
