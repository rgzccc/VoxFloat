using System.Globalization;
using VoxFloat.Audio;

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
    private Point _start, _target;
    private double _shift;

    public Point Position(double time)
    {
        var t = Math.Clamp((time - _shift) / .19, 0, 1);
        return _start + (_target - _start) * (1 - Math.Pow(1 - t, 3));
    }

    public void Place(Point target, double now, bool animate)
    {
        if (!Visible || _target != target)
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
    public double? Confirmed;
    public double FallAt = double.PositiveInfinity;
    public double Expires => FallAt + 1.52;
    public bool Raised;
    public string Text = "";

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
        if (transcript.Final)
        {
            Confirmed = now;
            Schedule(style);
        }
    }

    public void Schedule(Preferences style)
    {
        if (Confirmed is not double confirmed || Letters.Count == 0) return;
        // The hold starts after BOTH the recognizer endpoint and the last landing.
        var landed = style.Animated ? Letters.Max(c => c.Birth) + .395 : confirmed;
        FallAt = Math.Max(confirmed, landed) + style.Hold;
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
    public void Prune(double now, bool animated)
    {
        if (Phrases.RemoveAll(p => now >= (animated ? p.Expires : p.FallAt + .26)) > 0) Revision++;
    }

    public void Layout(double maxWidth, double size, Func<string, double> measure, double now, bool animate)
    {
        int rowIndex = 0;
        for (int i = Phrases.Count - 1; i >= 0; i--)
        {
            var phrase = Phrases[i];
            var letters = phrase.Letters;
            // Never pull an already falling line up to a new baseline.
            if (now >= phrase.FallAt && letters.Any(c => c.Visible)) continue;
            // Keep the departing sentence on its own track, behind the current one.
            phrase.Raised = rowIndex > 0;
            foreach (var c in letters) c.Width = measure(c.Text);
            var rows = Wrap(letters, maxWidth);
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
                    x += c.Width;
                }
            }
        }
    }

    private static List<(int Start, int End)> Wrap(List<Letter> letters, double limit)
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
                if (end > start && w + c.Width > limit) break;
                w += c.Width;
                if (!char.IsAsciiLetterOrDigit(c.Text[0])) boundary = end + 1;
            }
            if (end < letters.Count && boundary > start && char.IsAsciiLetterOrDigit(letters[end].Text[0]))
                end = boundary;
            lines.Add((start, end));
            start = end;
        }
        return lines;
    }
}
