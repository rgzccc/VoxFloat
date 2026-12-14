using System.Text;

namespace VoxFloat;

// Match once against the original transcript. Replacements never trigger another rule.
internal sealed class WordCorrections
{
    private readonly List<(string From, string To)> _rules = [];

    internal static bool TryParse(string input, out WordCorrections words, out string error)
    {
        words = new();
        error = "";
        if (input.Length > 4096) { error = "规则最多 4096 个字符"; return false; }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int number = 0;
        foreach (string line in input.Split('\n'))
        {
            ++number;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts.Any(p => p.Length is 0 or > 48))
                error = $"第 {number} 行应为 误听词=正确写法，每项 1–48 字";
            else if (!seen.Add(parts[0])) error = $"第 {number} 行的误听词重复";
            else if (seen.Count > 100) error = "最多添加 100 组词语";
            if (error != "") return false;
            words._rules.Add((parts[0], parts[1]));
        }
        words._rules.Sort((a, b) => b.From.Length.CompareTo(a.From.Length));
        return true;
    }

    internal string Apply(string text)
    {
        if (_rules.Count == 0) return text;
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length;)
        {
            int start = i;
            foreach (var (source, target) in _rules)
            {
                if (!text.AsSpan(i).StartsWith(source, StringComparison.OrdinalIgnoreCase)) continue;
                int end = i + source.Length;
                if (i > 0 && char.IsAsciiLetterOrDigit(text[i - 1]) && char.IsAsciiLetterOrDigit(source[0])) continue;
                if (end < text.Length && char.IsAsciiLetterOrDigit(text[end]) && char.IsAsciiLetterOrDigit(source[^1])) continue;
                result.Append(target);
                i = end;
                break;
            }
            if (start == i) result.Append(text[i++]);
        }
        return result.ToString();
    }
}
