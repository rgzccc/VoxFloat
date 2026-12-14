using VoxFloat.Captions;

namespace VoxFloat.Views;
public sealed class LevelMeter : FrameworkElement
{
    private static readonly Brush Inactive = GlyphCache.ColorBrush("#E2E6F0");
    private static readonly Brush Normal = GlyphCache.ColorBrush("#6066EF");
    private static readonly Brush Hot = GlyphCache.ColorBrush("#FF926A");
    private int _lit;
    internal void Set(double db)
    {
        int level = Math.Clamp((int)Math.Ceiling(32 * (db + 60) / 60), 0, 32);
        if (level == _lit) return;
        _lit = level;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var pitch = ActualWidth / 32;
        for (int i = 0; i < 32; ++i)
            dc.DrawRoundedRectangle(i >= _lit ? Inactive : i >= 29 ? Hot : Normal, null,
                new Rect(i*pitch, 0, Math.Max(1,pitch - 2.4), ActualHeight), 1.8, 1.8);
    }
}
