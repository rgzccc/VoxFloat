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
                if (term.Spoken.Length > 0) Insert(term.Spoken, term);
            }
            foreach (var term in pack.Entries)
            {
                Insert(term.Text, term);
                if (!accurate || term.Boost == 0) continue;
                var spoken = term.Pronunciation.ToUpperInvariant();
                if (_bias.ContainsKey(spoken)) continue;
                if (_bias.Count >= MaxBoosted || !CanBoost(spoken)) { Skipped++; continue; }
                _bias.Add(spoken, term.Boost);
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

    public Transcript Apply(Transcript input)
    {
        string text = input.Text;
        StringBuilder? output = null;
        List<WordMark>? marks = null;
        int copied = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (InsideWord(text, i)) continue;
            var node = _root;
            Term? hit = null;
            int end = i;
            for (int j = i; j < text.Length; j++)
            {
                if (node.Children == null || !node.Children.TryGetValue(char.ToUpperInvariant(text[j]), out node)) break;
                if (node.Value == null || InsideWord(text, j + 1)) continue;
                hit = node.Value;
                end = j + 1;
            }
            if (hit == null) continue;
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
            Text = output.Append(text.AsSpan(copied)).ToString(), Marks = marks?.ToArray()
        };
    }
}
