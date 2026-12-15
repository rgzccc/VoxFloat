using VoxFloat.Rooms;

namespace VoxFloat.Captions;

/// <summary>Local captions remain the first child. A peer owns its scene, timing, glyph cache and revision history.</summary>
public sealed class CaptionBoard : Panel
{
    private sealed class Track
    {
        internal readonly CaptionSurface Surface = new() { Compact = true, IsHitTestVisible = false };
        internal readonly RevisionGate Revisions = new();
        internal RoomLook? Look;
        internal double ExpireAt = double.PositiveInfinity;
    }

    private static readonly Brush[] Accents = new[] {"#89F5DE", "#FFD782", "#FFA5CD", "#A8B6FF" }
        .Select(GlyphCache.ColorBrush).ToArray();
    private readonly Dictionary<int, Track> _peers = [];
    private CaptionSurface Local => (CaptionSurface)Children[0];
    private Preferences _settings = new();
    private int _columns = 1;
    internal bool HasText => Local.HasText || _peers.Values.Any(t => t.Surface.HasText);
    internal int Lanes => 1 + _peers.Count;
    internal int Rows => (Lanes + _columns - 1) / _columns;

    internal void SetPeople(IEnumerable<Member> members, int self, ISet<int> hidden, Preferences settings, double now)
    {
        _settings = settings;
        var people = members.Where(m => m.Id == self || !hidden.Contains(m.Id)).OrderBy(m => m.Id).ToList();
        foreach (var id in _peers.Keys.ToArray())
        {
            if (id != self && people.Any(m => m.Id == id)) continue;
            Children.Remove(_peers[id].Surface);
            _peers.Remove(id);
        }
        Local.Speaker = "";
        Local.Compact = people.Count > 1;
        foreach (var person in people)
        {
            CaptionSurface surface = Local;
            if (person.Id != self)
            {
                if (!_peers.TryGetValue(person.Id, out var track))
                {
                    _peers.Add(person.Id, track = new());
                    Children.Add(track.Surface);
                }
                surface = track.Surface;
                if (track.Look != null) surface.Configure(track.Look.ToPreferences(settings), now);
            }
            surface.Speaker = person.Name;
            surface.Accent = Accents[(person.Id - 1) % Accents.Length];
            surface.InvalidateVisual();
        }
        Local.Configure(settings, now);
        _columns = Lanes > 1 && (!settings.RoomRows || Local.Preview && Lanes > 2) ? 2 : 1;
        InvalidateMeasure();
    }

    internal void Receive(int id, RoomCaption packet, double now)
    {
        if (!_peers.TryGetValue(id, out var track)) return;
        var before = track.Revisions.Sentence;
        if (!track.Revisions.Accept(packet)) return;
        var surface = track.Surface;
        if (before != packet.Sentence && surface.Scene.Phrases.LastOrDefault() is { Confirmed: null })
            surface.Clear();
        if (track.Look != packet.Look && before != packet.Sentence)
        {
            track.Look = packet.Look;
            surface.Configure(packet.Look.ToPreferences(_settings), now);
        }
        surface.Feed(new(packet.Text, packet.Final, packet.Marks), now);
        track.ExpireAt = packet.Final ? double.PositiveInfinity : now + 18;
    }

    internal void ClearPeer(int id)
    {
        if (!_peers.TryGetValue(id, out var track)) return;
        track.Revisions.Clear();
        track.Surface.Clear();
        track.ExpireAt = double.PositiveInfinity;
    }

    internal void Clear()
    {
        Local.Clear();
        foreach (int id in _peers.Keys) ClearPeer(id);
    }

    internal void Frame(double now)
    {
        Local.AdvanceIfDue(now);
        foreach (var (id, t) in _peers)
        {
            if (now >= t.ExpireAt) ClearPeer(id);
            else t.Surface.AdvanceIfDue(now);
        }
    }

    internal double NextFrameAt(double now)
    {
        var next = Local.NextFrameAt(now);
        foreach (var t in _peers.Values) next = Math.Min(next, Math.Min(t.ExpireAt, t.Surface.NextFrameAt(now)));
        return next;
    }

    private Rect Slot(int i, Size size)
    {
        if (Lanes == 1) return new Rect(size);
        double h = Math.Max(0, size.Height - (Local.Preview ? 47 : 0)) / Rows;
        double w = size.Width / _columns;
        // Anchor the local speaker in the lower lane. An odd last row spans the available width.
        int slot = i == 0 ? Lanes - 1 : i - 1;
        if (i == 0 && Lanes % _columns != 0) w = size.Width;
        return new((slot % _columns) * w, (slot / _columns) * h, w, h);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var limit = new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : 800,
            double.IsFinite(availableSize.Height) ? availableSize.Height : 260);
        for (int i = 0; i < Children.Count; i++) Children[i].Measure(Slot(i, limit).Size);
        return limit;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < Children.Count; i++) Children[i].Arrange(Slot(i, finalSize));
        return finalSize;
    }
}
