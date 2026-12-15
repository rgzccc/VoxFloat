using System.IO;
using System.Text.Json;
using VoxFloat;
using VoxFloat.Vocabulary;

internal static class VocabularyChecks
{
    internal static void Run()
    {
        static void Check(bool valid, string what)
        {
            if (!valid) throw new Exception("Vocabulary: " + what);
        }
        static void Reject(Action test)
        {
            try { test(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid pack accepted");
        }

        var prefs = Preferences.Parse("""{"Corrections":"奇特=GitHub\n浮岩=浮言\n浮盐=浮言\nabc=奇特"}""");
        Check(prefs.Packs[0].Entries.Count == 3, "legacy grouped by target");
        var words = new Lexicon(prefs.Packs);
        string Format(string input) => words.Apply(new(input, false)).Text;
        Check(Format("浮岩浮盐 ABC abc12") == "浮言浮言 奇特 abc12", "case, boundary, no cascading");
        Check(Format("去 git hub 或 Github") == "去 GitHub 或 GitHub", "mixed-language longest match");
        Check(Format("shailow") == "shailow", "disabled pack");
        Check(words.Hotwords.Contains("GITHUB :3.5") && words.Hotwords.Contains("浮言 :1.5"), "bilingual boosts");
        Check(!Lexicon.CanBoost("Vox :2") && !Lexicon.CanBoost("🤍") && !Lexicon.CanBoost("A\nB"), "hotword syntax blocked");
        var personal = new WordPack(WordPack.Personal, true, [new("自定义", ["git hub"])]);
        Check(new Lexicon([personal, ..prefs.Packs.Skip(1)]).Apply(new("Git Hub!", true)).Text == "自定义!", "personal overrides packs");
        prefs.Packs[2] = prefs.Packs[2] with { Enabled = true };
        words = new Lexicon(prefs.Packs, false);
        Check(words.Hotwords == "", "greedy has no native bias");
        var caption = words.Apply(new("🍵 shailow，do w t h!", true));
        Check(caption.Text == "🍵 Ciallo～，WTH!" && caption.Marks is [{ Start: 3, Length: 7, Effect: WordEffect.Rainbow },
            { Start: 11, Length: 3, Effect: WordEffect.Punch }], "mark offsets after replacements");
        var pack = PackFile.Parse("游戏.txt", "浮岩=浮言\r\n浮盐=浮言\n\nC++");
        Check(pack.Entries.Count == 2 && pack.Entries[0].Aliases.Length == 2, "UTF-8 plain and legacy text");
        var next = PackFile.Parse("游戏.csv", "text,aliases,spoken,boost,effect\n\"浮言\",\"福言|伏言\",,0,Gold\n\"name,one\",a|b,NAME ONE,2,Rainbow");
        var (merged, index) = PackFile.Merge([personal, pack], next);
        Check(index == 1 && merged[1].Entries.Count == 3 && merged[1].Entries[0].Aliases.Length == 4
            && merged[1].Entries[0].Boost == 1 && pack.Entries.Count == 2, "atomic merge");
        var saved = PackFile.Export(merged[index]);
        Check(PackFile.Export(PackFile.Parse("copy.json", saved)) == saved, "portable JSON");
        Check(Preferences.Parse(JsonSerializer.Serialize(prefs)).Packs[2].Enabled, "pack state persisted");
        Reject(() => PackFile.Parse("bad.txt", "bad="));
        Reject(() => PackFile.Parse("bad.txt", "x=alpha\nX=beta"));
        Reject(() => PackFile.Parse("bad.csv", "test,a|b,TEST,4,Gold"));
        Reject(() => PackFile.Parse("bad.json", """{"version":1,"name":"demo","entries":[null]}"""));
        Reject(() => PackFile.Parse("bad.json", """{"version":3}"""));
        Reject(() => PackFile.Parse("bad.json", """{"version":1,"name":"demo","entries":[{"text":"test","aliases":null}]}"""));
        Reject(() => PackFile.Parse("large.txt", new string('a', PackFile.MaxBytes + 1)));
        Reject(() => PackFile.Merge(merged, new("游戏", true, [new("冲突", ["伏言"])])));
        Check(merged[1].Entries.Count == 3, "original not mutated on error");
        Console.WriteLine("PASS: legacy vocabulary migration, bilingual hotwords, greedy fallback, aliases, marks, TXT/CSV/JSON, incremental import");
    }
}
