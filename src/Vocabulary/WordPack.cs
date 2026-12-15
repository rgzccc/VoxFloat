using System.Text.Json.Serialization;

namespace VoxFloat.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter<WordEffect>))]
internal enum WordEffect { None, Gold, Rainbow, Punch }

internal readonly record struct WordMark(int Start, int Length, WordEffect Effect);

internal sealed record Term(string Text, string[] Aliases, string Spoken = "", int Boost = 1,
                            WordEffect Effect = WordEffect.None, string Pinyin = "", string Standalone = "", bool Fuzzy = false)
{
    [JsonIgnore] public string Pronunciation => Spoken.Length == 0 ? Text : Spoken;
    [JsonIgnore] public string AliasLabel => string.Join("、", Aliases.Prepend(Spoken).Prepend(Pinyin).Append(Standalone).Where(a => a.Length > 0));
    internal string[] Readings => PackFile.SplitAliases(Pronunciation);
    internal static string Combine(string first, string second) => string.Join(" | ", PackFile.SplitAliases(first + "|" + second));
    [JsonIgnore] public string EffectLabel => Effect switch
    {
        WordEffect.Gold => "高亮", WordEffect.Rainbow => "彩虹", WordEffect.Punch => "冲击", _ => "跟随样式"
    };
    [JsonIgnore] public string BoostLabel => Boost switch { 1 => "标准", 2 => "加强", _ => "仅纠正" };

    internal Term WithAliasesFrom(Term additional)
    {
        var combined = Aliases.Concat(additional.Aliases);
        if (additional.Spoken.Length > 0 && !additional.Spoken.Equals(Spoken, StringComparison.OrdinalIgnoreCase))
            combined = combined.Concat(additional.Readings);
        return this with
        {
            Aliases = combined.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            Pinyin = Combine(Pinyin, additional.Pinyin), Standalone = Combine(Standalone, additional.Standalone)
        };
    }
}

internal sealed record WordPack(string Name, bool Enabled, List<Term> Entries)
{
    public const int MaxPacks = 16, MaxEntries = 256, MaxTotal = 2048, MaxAliases = 100;
    public const string Personal = "我的词汇";

    internal static readonly Term Greeting = new("Ciallo～", ["shailow"], "Ciallo | 恰咯 | 恰罗",
        1, WordEffect.Rainbow, "qia lo | qia luo", "伽罗 | 珈罗 | 迦罗 | 加罗");

    public static List<WordPack> Defaults(string legacy = "")
    {
        // Several old rules can target the same display word.
        List<Term> personal = [];
        if (legacy.Length > 0 && WordCorrections.TryParse(legacy, out _, out _))
        {
            foreach (var group in legacy.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .Select(line => line.Split('=', StringSplitOptions.TrimEntries)).GroupBy(x => x[1], StringComparer.OrdinalIgnoreCase))
                personal.Add(new(group.Key, group.Select(x => x[0]).ToArray(), Boost: 0));
        }
        return [
            new(Personal, true, personal),
            new("开发与软件", true, [
                new("GitHub", ["git hub"], Boost: 2, Effect: WordEffect.Gold),
                new("VoxFloat", ["vox float"], Effect: WordEffect.Gold),
                new("浮言", []),
                new("浮言字幕", ["敷衍字幕"], Boost: 0),
                new("ChatGPT", ["chat gpt"], "CHAT G P T"),
                new("VS Code", [], "V S CODE"),
                new("OpenAI", ["open ai"], "OPEN A I")
            ]),
            new("网络用语", false, [
                Greeting,
                new("WTH", ["dow t h", "do w t h"], "W T H", 1, WordEffect.Punch),
                new("GG", [], "G G", 0, WordEffect.Gold)
            ])
        ];
    }

    public static bool Plain(string? value, int limit) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= limit && value == value.Trim() && !value.Any(c => char.IsControl(c)
            || c is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    public static void ValidateLibrary(List<WordPack> packs)
    {
        if (packs.Count is < 1 or > MaxPacks || packs[0]?.Name != Personal)
            throw new InvalidDataException($"最多支持 {MaxPacks} 个词库，首项应为「{Personal}」。");
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        int total = 0, aliases = 0;
        foreach (var pack in packs)
        {
            if (pack == null) throw new InvalidDataException("词库不能为空。");
            pack.Validate();
            if (!names.Add(pack.Name)) throw new InvalidDataException("词库名称重复。");
            total += pack.Entries.Count;
            aliases += pack.Entries.Sum(t => t.Aliases.Length);
        }
        if (total > MaxTotal || aliases > MaxTotal * 4)
            throw new InvalidDataException($"最多保存 {MaxTotal} 个词条、{MaxTotal * 4} 个别名。");
    }

    public void Validate()
    {
        if (!Plain(Name, 24)) throw new InvalidDataException("词库名称应为 1–24 个字符。");
        if (Entries == null || Entries.Count > MaxEntries)
            throw new InvalidDataException($"单个词库最多 {MaxEntries} 个词条。");
        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Entries.Count; i++)
        {
            Term entry = Entries[i];
            InvalidDataException Error(string message) => new($"第 {i + 1} 个词条{message}");
            if (entry == null || !Plain(entry.Text, 48)) throw Error("的显示词应为 1–48 个字符。");
            if (!keys.Add(entry.Text)) throw Error("的显示词重复。");
            if (entry.Boost is < 0 or > 2 || !Enum.IsDefined(entry.Effect)) throw Error("的权重或效果无效。");
            foreach (var field in new[] { entry.Spoken, entry.Pinyin, entry.Standalone })
            {
                if (field == "") continue;
                if (!Plain(field, 304) || field.Split('|', StringSplitOptions.TrimEntries) is not { Length: <= 6 } parts
                    || parts.Any(s => !Plain(s, 48))) throw Error("最多填 6 种读法，每种 1–48 字符，用 | 分开。");
            }
            foreach (string reading in PackFile.SplitAliases(entry.Pinyin))
                if (!Audio.KeywordDetector.IsPinyin(reading))
                    throw Error("请用空格分开至少两个拼音音节，例如 qia lo。");
            if (entry.Aliases == null || entry.Aliases.Length > MaxAliases) throw Error($"最多填写 {MaxAliases} 个别名。");
            foreach (var source in entry.Spoken == "" ? entry.Aliases : entry.Aliases.Concat(entry.Readings))
            {
                if (!Plain(source, 48)) throw Error("的别名应为 1–48 个字符。");
                if (sources.TryGetValue(source, out var owner) && entry.Text != owner)
                    throw Error($"与「{owner}」用了相同的别名。");
                sources[source] = entry.Text;
            }
        }
    }
}
