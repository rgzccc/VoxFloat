using Microsoft.VisualBasic.FileIO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace VoxFloat.Vocabulary;

/// <summary>Portable data only. An import is validated in isolation before touching any live settings.</summary>
internal static class PackFile
{
    private sealed record Document(int Version, string Name, List<Term> Entries);
    private static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true, PropertyNameCaseInsensitive = true, MaxDepth = 8
    };
    internal const int MaxBytes = 2 * 1024 * 1024;

    public static string Export(WordPack pack)
    {
        pack.Validate();
        return JsonSerializer.Serialize(new Document(1, pack.Name, pack.Entries), Options);
    }

    public static WordPack Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw new InvalidDataException("词库文件不能超过 2 MB。");
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        return Parse(Path.GetFileName(path), reader.ReadToEnd());
    }

    public static WordPack Parse(string filename, string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes) throw new InvalidDataException("词库文件不能超过 2 MB。");
        var ext = Path.GetExtension(filename).ToLowerInvariant();
        var name = Path.GetFileNameWithoutExtension(filename);
        List<Term> entries = [];
        switch (ext)
        {
            case ".json":
                Document? doc;
                try { doc = JsonSerializer.Deserialize<Document>(text, Options); }
                catch (JsonException) { throw new InvalidDataException("无法读取 JSON，请核对词库格式和字段。"); }
                if (doc is not { Version: 1 }) throw new InvalidDataException("不支持该词库版本。");
                name = doc.Name;
                entries = doc.Entries;
                break;
            case ".txt":
                // One term per line, or the original "alias=display" format.
                var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                int line = 0;
                foreach (string raw in text.Split('\n'))
                {
                    ++line;
                    var value = raw.Trim();
                    if (value == "" || value.StartsWith('#')) continue;
                    var parts = value.Split('=', StringSplitOptions.TrimEntries);
                    if (parts.Length > 2 || parts.Any(x => !WordPack.Plain(x, 48)))
                        throw new InvalidDataException($"第 {line} 行应为一个词，或「误听词=正确写法」。");
                    if (!map.TryGetValue(parts[^1], out var aliases)) map[parts[^1]] = aliases = [];
                    if (parts.Length == 2) aliases.Add(parts[0]);
                }
                entries = map.Select(x => new Term(x.Key, x.Value.Distinct(StringComparer.OrdinalIgnoreCase).ToArray())).ToList();
                break;
            case ".csv":
                entries = ReadCsv(text);
                break;
            default: throw new InvalidDataException("请选择 TXT、CSV 或 JSON 词库。");
        }
        var pack = new WordPack(name, true, entries);
        pack.Validate();
        if (pack.Entries.Count == 0) throw new InvalidDataException("词库中没有可导入的词条。");
        return pack;
    }

    private static List<Term> ReadCsv(string text)
    {
        using var csv = new TextFieldParser(new StringReader(text));
        csv.SetDelimiters(",");
        csv.HasFieldsEnclosedInQuotes = true;
        List<Term> list = [];
        bool first = true;
        while (!csv.EndOfData)
        {
            long line = csv.LineNumber;
            string[] parts;
            try { parts = csv.ReadFields() ?? []; }
            catch (MalformedLineException) { throw new InvalidDataException($"第 {line} 行的 CSV 格式错误。"); }
            if (first && parts.Length >= 2 && (parts[0].Equals("text", StringComparison.OrdinalIgnoreCase) || parts[0] == "显示词"))
            {
                first = false;
                continue;
            }
            first = false;
            if (parts.Length is < 1 or > 8) throw new InvalidDataException($"第 {line} 行的 CSV 列数错误。");
            string Column(int index) => parts.Length > index ? parts[index].Trim() : "";
            int boost = Column(3) switch { "" or "1" => 1, "0" => 0, "2" => 2, _ => -1 };
            if (!Enum.TryParse<WordEffect>(Column(4) == "" ? "None" : Column(4), true, out var effect) || !Enum.IsDefined(effect))
                throw new InvalidDataException($"第 {line} 行的词条效果无效。");
            bool fuzzy = Column(7) switch
            {
                "" or "0" => false, "1" => true, _ => throw new InvalidDataException($"第 {line} 行近音应为 0 或 1。")
            };
            list.Add(new(Column(0), SplitAliases(Column(1)), Column(2), boost, effect, Column(5), Column(6), fuzzy));
            if (list.Count > WordPack.MaxEntries) throw new InvalidDataException($"每个词库最多 {WordPack.MaxEntries} 个词条。");
        }
        return list;
    }

    public static string[] SplitAliases(string text) => text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // A same-name pack update adds new terms and merges aliases. Never overwrite personal display preferences.
    public static (List<WordPack> Packs, int Index) Merge(List<WordPack> previous, WordPack incoming)
    {
        incoming.Validate();
        var next = previous.ToList();
        int index = next.FindIndex(p => p.Name.Equals(incoming.Name, StringComparison.OrdinalIgnoreCase));
        if (index == -1)
        {
            index = next.Count;
            next.Add(incoming);
        }
        else
        {
            var entries = next[index].Entries.ToList();
            foreach (var term in incoming.Entries)
            {
                int i = entries.FindIndex(t => t.Text.Equals(term.Text, StringComparison.OrdinalIgnoreCase));
                if (i < 0) entries.Add(term);
                else entries[i] = entries[i].WithAliasesFrom(term);
            }
            next[index] = next[index] with { Entries = entries };
        }
        WordPack.ValidateLibrary(next);
        return (next, index);
    }
}
