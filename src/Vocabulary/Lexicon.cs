using System.Text;
using VoxFloat.Audio;

namespace VoxFloat.Vocabulary;

/// <summary>Immutable per listening session. The display trie never feeds its own output back into the matcher.</summary>
internal sealed class Lexicon
{
    private sealed class Node
    {
        public Dictionary<char, Node>? Children;
        public Term? Value;
    }

    private readonly PinyinIndex _pinyin = new();
    private readonly Dictionary<string, Term> _isolated = new(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string, Term> Terms = new(StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<(string Key, string Reading, bool Pinyin)> Keywords =>
        Terms.Values.SelectMany(t => PackFile.SplitAliases(t.Pinyin).Select(r => (t.Text, r, true)))
        .Concat(Terms.Values.Where(t => t.Boost > 0).SelectMany(t => t.Readings
            .Where(r => r.All(c => char.IsAsciiLetter(c) || c == ' ')).Select(r => (t.Text, r, false))))
        .Take(64);

    private readonly Node _root = new();
    private readonly Dictionary<string, int> _bias = new(StringComparer.Ordinal);
    public const int MaxBoosted = 512;
    internal int Boosted => _bias.Count;
    internal int Skipped { get; private set; }

    private static readonly Lazy<HashSet<char>> Chinese = new(() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "models", "tokens.txt"))
            .Where(s => s.Length > 2 && s[1] == ' ' && SpeechPunctuation.Hanzi(s[0]))
            .Select(s => s[0]).ToHashSet());

    internal static bool CanBoost(string text) => text.Length is > 0 and <= 48
        && text.Any(c => c != ' ') && text.All(c => c == ' ' || char.IsAsciiLetter(c)
            || (SpeechPunctuation.Hanzi(c) && Chinese.Value.Contains(c)));

    internal Lexicon(IEnumerable<WordPack> packs, bool accurate = true)
    {
        foreach (var pack in packs.Where(p => p.Enabled))
        {
            // Explicit aliases win over display casing in the same pack.
            foreach (var term in pack.Entries)
            {
                foreach (var alias in term.Aliases) Insert(alias, term);
                if (term.Spoken.Length > 0)
                    foreach (var reading in term.Readings) Insert(reading, term);
                foreach (var alias in PackFile.SplitAliases(term.Standalone)) _isolated.TryAdd(alias, term);
                _pinyin.Add(term);
                Terms.TryAdd(term.Text, term);
            }
            foreach (var term in pack.Entries)
            {
                Insert(term.Text, term);
                if (!accurate || term.Boost == 0) continue;
                foreach (var reading in term.Readings)
                {
                    var spoken = reading.ToUpperInvariant();
                    if (_bias.ContainsKey(spoken)) continue;
                    if (_bias.Count >= MaxBoosted || !CanBoost(spoken)) { Skipped++; continue; }
                    _bias.Add(spoken, term.Boost);
                }
            }
        }
    }

    public string Hotwords => string.Join('\n', _bias.Select(pair => pair.Key + (pair.Value == 2 ? " :3.5" : " :1.5")));

    private void Insert(string key, Term term)
    {
        var node = _root;
        foreach (char value in key)
        {
            char c = char.ToUpperInvariant(value);
            node.Children ??= [];
            if (!node.Children.TryGetValue(c, out var child)) node.Children.Add(c, child = new());
            node = child;
        }
        node.Value ??= term;
    }

    private static bool InsideWord(string s, int at) => at > 0 && at < s.Length &&
        char.IsAsciiLetterOrDigit(s[at - 1]) && char.IsAsciiLetterOrDigit(s[at]);

    internal readonly record struct SpanHit(int Start, int End, Term Term, string Reason);
    internal static string Body(string text) => text.TrimEnd('。', '.', '!', '！', '?', '？', ',', '，', '—', ' ', '～');
    internal static bool Protected(string text, Term term, bool isolated)
    {
        if (term.Standalone.Length == 0) return false;
        string body = Body(text);
        return PackFile.SplitAliases(term.Standalone).Any(a => (!isolated || body.Length != a.Length) &&
            (body.Contains(a, StringComparison.OrdinalIgnoreCase) || PinyinIndex.ContainsHomophone(body, a)));
    }

    private (Term? Term, int End) Exact(string text, int start)
    {
        var node = _root;
        Term? hit = null;
        int end = start;
        for (int j = start; j < text.Length; j++)
        {
            if (node.Children == null || !node.Children.TryGetValue(char.ToUpperInvariant(text[j]), out node)) break;
            if (node.Value == null || InsideWord(text, j + 1)) continue;
            hit = node.Value;
            end = j + 1;
        }
        return (hit, end);
    }

    // Acoustic timestamps describe sounds. They may include the preceding preposition
    // or a following syllable. Prefer an overlapping, unambiguous spelling when available.
    internal (int Start, int End) Refine(string body, int start, int end, Term term)
    {
        if (start < 0 || end <= start) return (start, end);
        int best = -1, length = 0;
        for (int i = start; i < end; ++i)
        {
            if (InsideWord(body, i)) continue;
            var match = Exact(body, i);
            if (match.Term?.Text == term.Text && match.End - i > length)
            {
                best = i;
                length = match.End - i;
            }
            var candidate = _pinyin.Match(body, i);
            if (candidate.Term?.Text == term.Text && candidate.Length > length)
            {
                best = i;
                length = candidate.Length;
            }
        }
        return best < 0 ? (start, end) : (best, best + length);
    }

    public Transcript Apply(Transcript input, IReadOnlyList<SpanHit>? evidence = null, bool isolated = true)
    {
        string text = input.Text;
        StringBuilder? output = null;
        List<WordMark>? marks = null;
        string? source = null;
        string? matched = null;
        int copied = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (InsideWord(text, i)) continue;
            var (hit, end) = Exact(text, i);
            string reason = "读法 / 别名";
            if (input.Final)
            {
                if (i == 0 && isolated && _isolated.Count > 0 && _isolated.TryGetValue(Body(text), out var alone))
                {
                    hit = alone;
                    end = Body(text).Length;
                    reason = "独立短句";
                }
                if (hit == null)
                {
                    var match = _pinyin.Match(text, i);
                    if (match.Term != null && !Protected(text, match.Term, isolated))
                    {
                        hit = match.Term;
                        end = i + match.Length;
                        reason = match.Source;
                    }
                }
                if (evidence != null)
                foreach (var span in evidence)
                {
                    if (span.Start != i || span.End <= i || span.End > text.Length) continue;
                    if (hit != null && (hit.Text != span.Term.Text || end > span.End)) continue;
                    hit = span.Term;
                    end = span.End;
                    reason = span.Reason;
                    break;
                }
            }
            if (hit == null) continue;
            if (text.AsSpan(i, end - i).Equals(hit.Text, StringComparison.OrdinalIgnoreCase) && reason == "读法 / 别名")
                reason = "原词";
            source ??= reason;
            matched ??= hit.Text;
            output ??= new StringBuilder(text.Length);
            output.Append(text, copied, i - copied);
            if (hit.Effect != WordEffect.None)
                (marks ??= []).Add(new(output.Length, hit.Text.Length, hit.Effect));
            output.Append(hit.Text);
            if (end == text.Length - 1 && text[end] is '.' or '。' && "！!?？～。.".Contains(hit.Text[^1]))
                end++;
            copied = end;
            i = end - 1;
        }
        return output == null ? input : input with
        {
            Text = output.Append(text.AsSpan(copied)).ToString(), Marks = marks?.ToArray(),
            HitReason = source, Matched = matched
        };
    }
}
