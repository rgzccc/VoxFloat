using System.IO;
using System.Text.Json;
using VoxFloat;
using VoxFloat.Audio;
using VoxFloat.Vocabulary;
using VoxFloat.Views;

internal static class PronunciationChecks
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("Pronunciation: " + label);
    }

    public static void Run()
    {
        var pack = new WordPack("测试", true, [WordPack.Greeting,
            new("Zephyr", [], Pinyin: "ze4 fei1"), new("三次元", [], Pinyin: "san ci yuan", Fuzzy: true)]);
        pack.Validate();
        var lexicon = new Lexicon([pack], false);
        Transcript Parse(string text, bool final = true) => lexicon.Apply(new(text, final));
        var example = new Term("VoxFloat", ["vox float"]);
        var english = new Lexicon([new("demo", true, [example])]);
        Check(english.Refine("Welcome to voxfloat", 8, 19, example) == (11, 19) &&
            lexicon.Refine("大家好恰洛", 2, 5, WordPack.Greeting) == (3, 5), "do not swallow adjacent words");
        Check(Parse("恰洛。") is { Text: "Ciallo～", HitReason: "拼音" }, "homophone");
        Check(Parse("恰罗。") is { Text: "Ciallo～", Marks: [{ Length: 7 }] }, "spoken variants");
        Check(Parse("伽罗。") is { Text: "Ciallo～", HitReason: "独立短句" } &&
            Parse("我今天玩伽罗。").Text == "我今天玩伽罗。" && Parse("伽罗", false).Text == "伽罗" &&
            lexicon.Apply(new("伽罗。", true), isolated: false).Text == "伽罗。", "isolated only");
        Check(Lexicon.Protected("我今天玩家罗。", WordPack.Greeting, true) &&
            !Lexicon.Protected("大家好恰罗。", WordPack.Greeting, true), "protect alternate spellings");
        Check(Parse("恰洛", false).Text == "恰洛", "wait until confirmed");
        Check(Parse("仄飞").Text == "Zephyr" && Parse("则飞").Text == "则飞", "tones");
        Check(Parse("山次元") is { Text: "三次元", HitReason: "近音" } && Parse("山赤元").Text == "山赤元", "fuzzy limit");
        Check(Parse("恰洛在这里").Text == "Ciallo～在这里", "retain suffix");
        var guarded = new Lexicon([new("test", true, [new("Ciallo", [], Pinyin: "jia luo", Standalone: "加罗")])]);
        Check(guarded.Apply(new("我选加罗", true)).Text == "我选加罗", "isolated rule protects pinyin");
        var conflict = new Lexicon([new("test", true, [new("A", [], Pinyin:"qia luo"), new("B", [], Pinyin:"qia luo")])]);
        Check(conflict.Apply(new("恰洛", true)).Text == "恰洛", "ambiguous pinyin");
        var imported = PackFile.Parse("pack.csv", "Ciallo～,shailow,Ciallo | 恰咯,1,Rainbow,qia lo | qia luo,伽罗,1");
        var term = PackFile.Parse("test.json", PackFile.Export(imported)).Entries.Single();
        Check(term.Fuzzy && term.Pinyin == "qia lo | qia luo" && term.Standalone == "伽罗", "portable rules");
        string original = """{"Packs":[{"Name":"我的词汇","Enabled":true,"Entries":[]},{"Name":"网络用语","Enabled":false,"Entries":[{"Text":"Ciallo～","Spoken":"Ciallo","Aliases":["shailow"]}]}]}""";
        var prefs = Preferences.Parse(original);
        Check(!prefs.Packs[1].Enabled && prefs.Packs[1].Entries.Single().Pinyin.Contains("qia lo"), "upgrade default in place");
        prefs = Preferences.Parse(original.Replace("shailow", "custom"));
        Check(prefs.Packs[1].Entries.Single().Pinyin == "", "preserve custom entry");
        Check(Preferences.Parse("""{"ModelId":"../other","Voices":{"x":null}}""").ModelId == ModelCatalog.DefaultId, "invalid identifier");
        Console.WriteLine("PASS: pinyin, tone, near matches, collisions, isolated words, migration, portable data");
    }

    private static void English(Preferences prefs)
    {
        var words = new Lexicon(prefs.Packs);
        List<Transcript> events = [];
        using var decoder = new SpeechDecoder(2, t => { if (t.Final) events.Add(t); },
            new SpeechOptions(Hotwords: words.Hotwords, UseKeywords: true, Vocabulary: words));
        foreach (var file in Directory.GetFiles(".work/terms", "en-*.wav").Order())
        {
            events.Clear();
            decoder.Feed(PronunciationProbe.ReadWave(file));
            decoder.Feed(new float[48000]);
            string result = string.Join(" ", events.Select(t => t.Text));
            string sample = Path.GetFileNameWithoutExtension(file);
            Console.WriteLine($"English {sample}: {string.Join(" ", events.Select(t => t.RawText))} => {result}");
            if (sample == "en-intro") Check(result == "Welcome to VoxFloat.", "lost English preposition");
            if (sample == "en-negative") Check(events.All(t => t.Matched == null), "negative English");
        }
        decoder.Finish();
    }

    public static void Replay()
    {
        ModelCatalog.Kws.Verify();
        KeywordChecks.Integration(ModelCatalog.Kws.Folder);
        var files = Directory.GetFiles(".work/pronunciation", "*.wav").Order().ToDictionary(
            p => Path.GetFileNameWithoutExtension(p)!, PronunciationProbe.ReadWave);
        var greeting = files["greeting"];
        string template = VoiceProfiles.Enroll(greeting);
        var prefs = new Preferences();
        prefs.Packs[2] = prefs.Packs[2] with { Enabled = true };
        prefs.Voices[LocalVoices.Key("网络用语", WordPack.Greeting.Text)] = [template];
        var json = JsonSerializer.Serialize(prefs);
        Check(Preferences.Parse(json).Voices.Values.Single().Single() == template &&
            !json.Contains(template[..32]) && !PackFile.Export(prefs.Packs[2]).Contains(template[..32]), "local samples only");
        var personal = new Lexicon([new("custom", true, [new("TokenXYZ", [])])], false);
        var example = VocabularyPanel.Evaluate(greeting, new(Accurate: false, Vocabulary: personal, Voices: [("TokenXYZ", template)]));
        Console.WriteLine($"Profile: {example}");
        Check(example.Reason == "个人录音" && Lexicon.Body(example.Text) == "TokenXYZ", "recording match");
        var activeWords = new Lexicon(prefs.Packs, false);
        var activeVoices = LocalVoices.Active(prefs.Packs, prefs.Voices).ToArray();
        var captured = new List<Transcript>();
        using (var live = new SpeechDecoder(2, captured.Add, new(Accurate: false, UseKeywords: true, Vocabulary: activeWords,
                   Voices: activeVoices)))
        {
            live.FeedCaptured(greeting, 0);
            live.FeedCaptured(files["control-name"], 1);
            live.FeedCaptured(new float[48000], 1);
            foreach (var (name, audio) in files.Where(x => x.Key.StartsWith("control-") && x.Key != "control-name"))
            {
                live.FeedCaptured(audio, 1);
                live.FeedCaptured(new float[48000], 1);
            }
            live.Finish();
        }
        foreach (var t in captured.Where(t => t.Final))
            Console.WriteLine($"epoch {t.CaptureEpoch} {t.RawText} -> {t.Text} {t.HitReason}");
        Check(captured.Any(t => t.CaptureEpoch == 0 && t.Final && t.Matched == WordPack.Greeting.Text) &&
            captured.Any(t => t.CaptureEpoch == 1 && t.Final) &&
            captured.All(t => t.CaptureEpoch != 1 || t.Matched == null), "isolate acoustic evidence at sharing boundary");
        if (Directory.Exists(".work/terms")) English(prefs);
        foreach (var model in ModelCatalog.Speech.Where(m => m.BuiltIn || !Environment.GetCommandLineArgs().Contains("--brief")))
        {
            model.Verify();
            foreach (var accurate in new[] { false, true })
            {
                var words = new Lexicon(prefs.Packs, accurate && model.BuiltIn);
                var options = new SpeechOptions(Accurate: accurate, Hotwords: words.Hotwords,
                    ModelId: model.Id, UseKeywords: true, Vocabulary: words);
                List<Transcript> events = [];
                using var decoder = new SpeechDecoder(2, t => { if (t.Final) events.Add(t); }, options);
                Check(decoder.ModelId == model.Id && decoder.KeywordsLoaded > 0 && decoder.Warning == null, "selected model");
                int hits = 0;
                foreach (var (name, audio) in files)
                {
                    events.Clear();
                    decoder.Feed(audio);
                    decoder.Feed(new float[48000]);
                    string output = string.Join(" ", events.Select(x => x.Text));
                    Console.WriteLine($"{model.Id} {(accurate ? "beam" : "fast")} {name}  {string.Join(" ", events.Select(x => x.RawText))} => {output}  {string.Join(",", events.Select(x => x.HitReason))}");
                    if (name.StartsWith("control")) Check(!output.Contains("Ciallo"), "control " + name);
                    if (name.StartsWith("greeting") && output == "Ciallo～") hits++;
                    if (model.BuiltIn && name == "phrase") Check(output == "大家好。 Ciallo～", "preserve words around greeting");
                    if (model.BuiltIn && name == "name") Check(output == "Ciallo～", "isolated utterance");
                }
                decoder.Finish();
                Console.WriteLine($"hits {hits}");
                Check(hits == 3, "missed greeting");
            }
        }
    }
}
