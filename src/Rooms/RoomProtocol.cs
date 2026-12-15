using System.Globalization;
using VoxFloat.Audio;
using VoxFloat.Captions;
using VoxFloat.Vocabulary;

namespace VoxFloat.Rooms;

// Only allow-listed visual data goes on the wire. Never serialize Preferences, devices, cursor or dictionaries.
internal sealed record RoomLook(string Style, CaptionPaint Paint, int Size, int LineLimit, double Hold,
                                FallSettings Motion, bool Effects)
{
    internal static RoomLook From(Preferences p) => new(p.StyleId, CaptionPaint.From(p), p.Size,
        p.MaxChars, p.Hold, FallSettings.From(p), p.WordEffects);

    internal bool Valid => CaptionStyle.IsKnown(Style) && Paint is { Valid: true } &&
        Size is >= 24 and <= 64 && LineLimit is >= 8 and <= 42 && Hold is >= .2 and <= 5
        && Motion.Spread is >= .3 and <= 2 && Motion.Gravity is >= .3 and <= 2 && Motion.BurstSpeed is >= .3 and <= 2;

    internal Preferences ToPreferences(Preferences local)
    {
        if (local.SimplePeers)
            return new() { StyleId = "classic", Size = local.Size, Hold = local.Hold, MaxChars = local.MaxChars,
                FillMode = "solid", PrimaryColor = "#FFFFFF", OutlineColor = "#151627", OutlineWidth = 1.5,
                LightFace = false, WordEffects = false, Backplate = true };
        var p = new Preferences
        {
            StyleId = Style, Size = Size, MaxChars = LineLimit, Hold = Hold, WordEffects = local.WordEffects && Effects,
            Spread = Motion.Spread, Gravity = Motion.Gravity, BurstSpeed = Motion.BurstSpeed
        };
        Paint.Apply(p);
        return p;
    }
}

internal sealed record Member(int Id, string Name);

internal sealed record RoomCaption(long Sentence, int Revision, string Text, bool Final, RoomLook Look, WordMark[]? Marks)
{
    public const int MaxLength = 384;
    internal bool Valid()
    {
        if (Sentence <= 0 || Revision <= 0 || !WordPack.Plain(Text, MaxLength) || Look?.Valid != true
            || Marks?.Length > 24 || Text.Contains('\uFFFD')) return false;
        // Keep single glyph bitmaps bounded even for pasted combining sequences.
        int[] boundaries = StringInfo.ParseCombiningCharacters(Text);
        int previous = 0;
        foreach (var offset in boundaries)
        {
            if (offset - previous > 24) return false;
            previous = offset;
        }
        if (Text.Length - previous > 24) return false;
        int end = 0;
        foreach (var mark in Marks ?? [])
        {
            if (mark.Start < end || mark.Length is < 1 or > 48 || mark.Start > Text.Length - mark.Length
                || !Enum.IsDefined(mark.Effect) || Array.BinarySearch(boundaries, mark.Start) < 0) return false;
            end = mark.Start + mark.Length;
            if (end != Text.Length && Array.BinarySearch(boundaries, end) < 0) return false;
        }
        return true;
    }

    internal static RoomCaption Create(long sentence, int revision, Transcript t, RoomLook look)
    {
        // Transmit the visible tail of unusually long unbroken speech. Keep Unicode clusters intact.
        int offset = 0;
        if (t.Text.Length > MaxLength)
        {
            offset = StringInfo.ParseCombiningCharacters(t.Text)
                .FirstOrDefault(i => i >= t.Text.Length - MaxLength && !char.IsWhiteSpace(t.Text[i]), t.Text.Length);
        }
        var marks = t.Marks?.Where(m => m.Start >= offset).Take(24)
            .Select(m => m with { Start = m.Start - offset }).ToArray();
        return new(sentence, revision, t.Text[offset..], t.Final, look, marks);
    }
}

internal sealed record RoomMessage(string Kind, int Sender = 0, Member[]? People = null,
    RoomCaption? Caption = null, string? Name = null, string? Ticket = null)
{
    internal const int Capacity = 4;

    internal bool ValidRoster() => People is { Length: > 0 and <= Capacity }
        && People.All(p => p != null && p.Id > 0 && WordPack.Plain(p.Name, 16))
        && People[0].Id == 1
        && People.Select(p => p.Id).Distinct().Count() == People.Length
        && People.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == People.Length
        && People.Any(p => p.Id == Sender);
}

// Server and renderer both enforce increasing revisions. Never reopen a finalized sentence.
internal sealed class RevisionGate
{
    public long Sentence { get; private set; }
    private int _revision;
    private bool _final;
    internal bool Accept(RoomCaption c)
    {
        if (c.Sentence < Sentence || (c.Sentence == Sentence && (_final || c.Revision <= _revision))) return false;
        Sentence = c.Sentence;
        _revision = c.Revision;
        _final = c.Final;
        return true;
    }
    internal void Clear() => _final = true;
}
