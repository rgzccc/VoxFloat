namespace VoxFloat.Vocabulary;

// Tone is optional in the query. Never equate all polyphonic characters by their first reading.
internal sealed class PinyinIndex
{
    private readonly record struct Sound(string Body, int Tone)
    {
        public string Group
        {
            get
            {
                string s = Body;
                if (s.StartsWith("zh") || s.StartsWith("sh") || s.StartsWith("ch")) s = s.Remove(1, 1);
                if (s.StartsWith('n')) s = "l" + s[1..];
                if (s.EndsWith("ang") || s.EndsWith("eng") || s.EndsWith("ing")) s = s[..^1];
                return s;
            }
        }

        internal static Sound Parse(string raw)
        {
            var (body, tone) = Audio.KeywordDetector.ReadSyllable(raw);
            return new(body, tone);
        }
    }

    private static readonly Lazy<Dictionary<char, Sound[]>> Sounds = new(() =>
    {
        using var stream = typeof(PinyinIndex).Assembly.GetManifestResourceStream("VoxFloat.Readings.txt")!;
        using var reader = new StreamReader(stream);
        var table = new Dictionary<char, Sound[]>();
        while (reader.ReadLine() is { Length: > 1 } row)
            table[row[0]] = row[1..].Split(',').Select(Sound.Parse).ToArray();
        return table;
    });

    private sealed record Rule(Term Term, Sound[] Sounds);
    private readonly Dictionary<string, List<Rule>> _rules = new();
    internal static string[] Split(string text) => Audio.KeywordDetector.SplitPinyin(text);

    // Protect a name even when ASR chooses a different spelling, e.g. 伽罗 / 家罗.
    internal static bool ContainsHomophone(string text, string name)
    {
        if (name.Length < 2 || name.Length > text.Length || !name.All(Audio.SpeechPunctuation.Hanzi)) return false;
        for (int i = 0; i <= text.Length - name.Length; ++i)
        {
            int j = 0;
            for (; j < name.Length; ++j)
            {
                if (name[j] == text[i + j]) continue;
                if (!Sounds.Value.TryGetValue(name[j], out var aliases) ||
                    !Sounds.Value.TryGetValue(text[i + j], out var actual) ||
                    !aliases.Any(a => a.Body.Length > 0 && actual.Any(b => b.Body == a.Body))) break;
            }
            if (j == name.Length) return true;
        }
        return false;
    }

    internal void Add(Term term)
    {
        foreach (string variant in PackFile.SplitAliases(term.Pinyin))
        {
            var sounds = Split(variant).Select(Sound.Parse).ToArray();
            if (sounds.Length < 2) continue;
            if (!_rules.TryGetValue(sounds[0].Group, out var list)) _rules[sounds[0].Group] = list = [];
            list.Add(new(term, sounds));
        }
    }

    internal (Term? Term, int Length, string Source) Match(string text, int start)
    {
        if (_rules.Count == 0 || !Sounds.Value.TryGetValue(text[start], out var readings)) return default;
        int best = 0, length = 0;
        Term? found = null;
        string source = "";
        foreach (var first in readings)
        {
            if (!_rules.TryGetValue(first.Group, out var list)) continue;
            foreach (var rule in list)
            {
                var query = rule.Sounds;
                if (query.Length > text.Length - start) continue;
                bool near = rule.Term.Fuzzy && query.Length >= 3;
                int errors = 0;
                for (int j = 0; j < query.Length; ++j)
                {
                    if (!Sounds.Value.TryGetValue(text[start + j], out var choices)) { errors = 2; break; }
                    int cost = 2;
                    foreach (var choice in choices)
                    {
                        if (query[j].Tone != 0 && query[j].Tone != (choice.Tone == 0 ? 5 : choice.Tone)) continue;
                        if (query[j].Body == choice.Body) { cost = 0; break; }
                        if (near && query[j].Group == choice.Group) cost = 1;
                    }
                    if ((errors += cost) > 1) break;
                }
                if (errors > 1) continue;
                int score = query.Length + (errors == 0 ? 100 : 0);
                if (score == best && found?.Text != rule.Term.Text) found = null;
                if (score <= best) continue;
                best = score;
                length = query.Length;
                found = rule.Term;
                source = errors == 0 ? "拼音" : "近音";
            }
        }
        return (found, length, source);
    }
}
