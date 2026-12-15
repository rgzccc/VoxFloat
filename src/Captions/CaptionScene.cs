using System.Globalization;
using VoxFloat.Audio;
using VoxFloat.Vocabulary;

namespace VoxFloat.Captions;

internal sealed class Letter(string text, double birth, int seed)
{
    public readonly string Text = text;
    public readonly double Birth = birth;
    public readonly double Variation = Math.Sin(13.37 * seed + 2);
    public readonly double Spin = Math.Sin(37.71 * seed + 1);
    public readonly double Depth = Math.Cos(29.31 * seed);
    public double Width;
    public bool Visible;
    public double Stagger;
    public WordEffect Effect;
    public int EffectIndex;
    private Point _start, _target;
    private double _shift;

    public Point Position(double time)
    {
        var t = Math.Clamp((time - _shift) / .19, 0, 1);
        return _start + (_target - _start) * (1 - Math.Pow(1 - t, 3));
    }

    public void Place(Point target, double now, bool animate)
    {
        if (!Visible || !animate || _target != target)
        {
            _start = Visible && animate ? Position(now) : target;
            _shift = now;
            _target = target;
        }
        Visible = true;
    }
}

internal sealed class Phrase
{
    public List<Letter> Letters = [];
    public string Text = "";
    public double? Confirmed;
    public double FallAt = double.PositiveInfinity;
    public double Expires { get; private set; } = double.PositiveInfinity;
    public double LastBirth { get; private set; }
    public double EffectUntil { get; private set; }
    public FallSettings Motion { get; private set; } = new(1, 1, 1);
    public bool Raised { get; private set; }
    private const double OverlapFade = .12;
    private double _coveredAt = double.PositiveInfinity;

    public void Raise(double now)
    {
        if (Raised) return;
        Raised = true;
        // Letters already in flight cannot move to the upper row without
        // jumping. Fade them behind the first syllable of the new sentence.
        if (now >= FallAt)
        {
            _coveredAt = now;
            Expires = Math.Min(Expires, now + OverlapFade);
        }
    }

    public double Visibility(double now) => Math.Clamp(1 - (now - _coveredAt) / OverlapFade, 0, 1);

    public void Update(Transcript transcript, double now, Preferences style)
    {
        var next = new List<string>();
        var elements = StringInfo.GetTextElementEnumerator(transcript.Text);
        while (elements.MoveNext()) next.Add(elements.GetTextElement());

        int same = 0, tail = 0;
        while (same < Math.Min(next.Count, Letters.Count) && Letters[same].Text == next[same]) same++;
        while (tail < Math.Min(next.Count, Letters.Count) - same &&
               Letters[^(tail + 1)].Text == next[^(tail + 1)]) tail++;

        // Keep both stable ends. Substitutions inherit the old birth time so corrections
        // don't re-trigger the fly-in. Only inserted graphemes get an animation.
        var fresh = new List<Letter>(next.Count);
        fresh.AddRange(Letters.GetRange(0, same));
        int insertions = Math.Max(0, next.Count - Letters.Count);
        double step = Math.Min(.048, .32 / Math.Max(1, insertions - 1));
        double birth = now;
        for (int i = same; i < next.Count - tail; ++i)
        {
            bool replace = i < Letters.Count - tail;
            bool word = i > same && char.IsAsciiLetter(next[i][0]) && char.IsAsciiLetter(next[i-1][0]);
            if (!replace && i > same) birth += word ? step * .20 : step;
            fresh.Add(new Letter(next[i], replace ? Letters[i].Birth : birth, i + 11));
        }
        fresh.AddRange(Letters.GetRange(Letters.Count - tail, tail));
        Text = transcript.Text;
        Letters = fresh;
        int offset = 0, index = 0, within = 0;
        var marks = transcript.Marks ?? [];
        foreach (var letter in Letters)
        {
            while (index < marks.Length && offset >= marks[index].Start + marks[index].Length)
            {
                ++index;
                within = 0;
            }
            // Stable letters survive a revision, but an old match may have disappeared.
            letter.Effect = index < marks.Length && marks[index].Start <= offset
                ? marks[index].Effect : WordEffect.None;
            letter.EffectIndex = letter.Effect == WordEffect.None ? 0 : within++;
            offset += letter.Text.Length;
        }
        LastBirth = Letters.Max(c => c.Birth);
        if (transcript.Final)
        {
            Confirmed = now;
            Schedule(style);
        }
    }

    public void Schedule(Preferences settings)
    {
        if (Confirmed is not double confirmed || Letters.Count == 0) return;
        // Freeze the launch parameters at departure. Dragging a slider must not
        // rewind letters that are already in flight.
        var style = CaptionStyle.From(settings);
        Motion = FallSettings.From(settings);
        var landed = style.Entrance > 0 ? LastBirth + style.Entrance : confirmed;
        EffectUntil = settings.WordEffects && (Letters.Any(c => c.Effect is WordEffect.Punch or WordEffect.Rainbow)
            || style is PulseStyle && (Text.EndsWith('！') || Text.EndsWith('!'))) ? confirmed + .38 : confirmed;
        FallAt = Math.Max(EffectUntil, landed) + settings.Hold;
        Expires = FallAt + style.Lifetime(Motion);
    }
}

internal sealed class CaptionScene
{
    public readonly List<Phrase> Phrases = [];
    public double LastUpdate { get; private set; }
    public int Revision { get; private set; }
    public void Feed(Transcript t, double now, Preferences style)
    {
        if (string.IsNullOrWhiteSpace(t.Text)) return;
        if (Phrases.Count == 0 || Phrases[^1].Confirmed.HasValue)
        {
            Phrases.Add(new Phrase());
            // Limit retained old sentences during rapid exchanges.
            if (Phrases.Count > 3) Phrases.RemoveAt(0);
        }
        LastUpdate = now;
        Phrases[^1].Update(t, now, style);
        Revision++;
    }

    public void Restyle(Preferences style, double now)
    {
        foreach (var p in Phrases) if (now < p.FallAt) p.Schedule(style);
        Revision++;
    }

    public void Clear() { Phrases.Clear(); Revision++; }

    // Compatibility for callers using the original two-style API.
    public void Prune(double now, bool animated) =>
        Prune(now, animated ? CaptionStyle.Floating : CaptionStyle.Classic);

    public void Prune(double now, CaptionStyle style)
    {
        for (int i = Phrases.Count - 1; i >= 0; --i)
        {
            var p = Phrases[i];
            if (now < p.FallAt) continue;
            // A newly selected style can finish sooner, never extend or restart a flight.
            if (now < Math.Min(p.Expires, p.FallAt + style.Lifetime(p.Motion))) continue;
            Phrases.RemoveAt(i);
            Revision++;
        }
    }

    public double NextFrameAt(double now, CaptionStyle style)
    {
        if (Phrases.Count == 0) return double.PositiveInfinity;
        if (style.InterpolatesLayout && now < LastUpdate + .20) return now;
        double next = double.PositiveInfinity;
        foreach (var phrase in Phrases)
        {
            if (now >= phrase.FallAt || now < phrase.EffectUntil ||
                (style.Entrance > 0 && now < phrase.LastBirth + style.Entrance)) return now;
            next = Math.Min(next, phrase.FallAt);
        }
        return next;
    }

    public void Layout(double maxWidth, double size, Func<string, double> measure, double now, bool animate,
                       int maxChars = int.MaxValue)
    {
        int rowIndex = 0;
        for (int i = Phrases.Count - 1; i >= 0; i--)
        {
            // Rows consumed by a newer phrase are gone for good. A correction
            // that shortens the live text must never bring an old sentence back.
            if (rowIndex >= 2)
            {
                Phrases.RemoveRange(0, i + 1);
                break;
            }
            var phrase = Phrases[i];
            var letters = phrase.Letters;
            if (rowIndex > 0) phrase.Raise(now);
            if (phrase.Raised) rowIndex = 1;
            // Never pull an already falling line up to a new baseline.
            if (now >= phrase.FallAt && letters.Any(c => c.Visible)) continue;
            foreach (var c in letters) c.Width = measure(c.Text);
            var rows = Wrap(letters, maxWidth, Math.Max(1, maxChars));
            for (int r = rows.Count - 1; r >= 0; --r, rowIndex++)
            {
                var (start, end) = rows[r];
                if (rowIndex >= 2)
                {
                    for (int j = start; j < end; ++j) letters[j].Visible = false;
                    continue;
                }
                double x = 0;
                for (int j = start; j < end; ++j) x -= letters[j].Width / 2;
                for (int j = start; j < end; ++j)
                {
                    var c = letters[j];
                    c.Stagger = (j - start) * Math.Min(.038, .30 / (end - start)) + (rows.Count - 1 - r) * .065;
                    c.Place(new Point(x + c.Width / 2, -rowIndex * size * 1.34), now, animate);
                    if (c.Width <= 0) c.Visible = false;
                    x += c.Width;
                }
            }
        }
    }

    private static bool CanBreak(Letter left, Letter right)
    {
        char a = left.Text[0], b = right.Text[0];
        // Keep contractions, numeric groups and trailing punctuation together.
        if ("，。？！；：、”’」』】）》…,.!?:;)]".Contains(b) || "“‘「『【（《([".Contains(a)) return false;
        if (a == '—' && b == '—' || a is '.' or ',' && char.IsAsciiDigit(b)) return false;
        static bool Word(char c) => char.IsAsciiLetterOrDigit(c) || c is '\'' or '’' or '-';
        return !(Word(a) && Word(b));
    }

    private static List<(int Start, int End)> Wrap(List<Letter> letters, double limit, int maxChars)
    {
        var lines = new List<(int, int)>();
        int start = 0;
        while (start < letters.Count)
        {
            double w = 0;
            int end = start, boundary = start;
            for (; end < letters.Count; end++)
            {
                var c = letters[end];
                if (end > start)
                {
                    if (CanBreak(letters[end-1], c)) boundary = end;
                    if (w + c.Width > limit || end - start >= maxChars) break;
                }
                w += c.Width;
            }
            // A word wider than a line still advances by at least one grapheme.
            if (end < letters.Count && boundary > start) end = boundary;
            // Attach inter-word whitespace to the preceding line with zero advance
            // so a line at its exact character limit never produces a blank row.
            while (end < letters.Count && string.IsNullOrWhiteSpace(letters[end].Text))
                letters[end++].Width = 0;
            for (int i = end - 1; i >= start && string.IsNullOrWhiteSpace(letters[i].Text); i--)
                letters[i].Width = 0;
            lines.Add((start, end));
            start = end;
        }
        return lines;
    }
}
