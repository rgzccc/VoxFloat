using VoxFloat.Audio;
using VoxFloat.Audio.Cloud;
using VoxFloat.Vocabulary;

internal static class CloudCaptionChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("Cloud captions: " + message);
        }
        static CloudWord Word(string text, int at, bool stable = true) => new(text, stable, at, at + 200);

        List<Transcript> updates = [];
        var captions = new CloudCaptions(new(), updates.Add);
        captions.Update(new(0, "  iPh  ", false, []));
        captions.Update(new(0, "iPh", false, []));
        captions.Update(new(0, "iPhone，OK?!", true, []));
        captions.Update(new(0, "late", false, []));
        captions.Update(new(0, "iPhone，OK?!", true, []));
        Check(updates.SequenceEqual([new Transcript("iPh", false), new Transcript("iPhone，OK?!", true)]),
            "one revision and one confirmation with original casing and punctuation");

        updates.Clear();
        var withdrawal = new CloudCaptions(new(MaxSeconds: 1), updates.Add);
        withdrawal.Update(new(1, "第一句尾", false, [Word("第一句", 0), Word("尾", 1200, false)]));
        withdrawal.Update(new(1, "第一句", true, []));
        withdrawal.Finish();
        var scene = new VoxFloat.Captions.CaptionScene();
        foreach (var t in updates) scene.Feed(t, 0, new());
        Check(updates is [{ Text: "第一句", Final: true }, { Text: "尾", Final: false }, { Withdrawn: true }]
            && scene.Phrases.Count == 1 && scene.Phrases[0].Text == "第一句", "withdraw a deleted tail and retain the confirmed phrase");
        updates.Clear();
        captions.Update(new(1, "好", false, []));
        captions.Update(new(1, "", true, []));
        captions.Update(new(2, "好", false, []));
        captions.Update(new(4, "下一句", false, []));
        captions.Update(new(2, "过期", true, []));
        captions.Finish();
        captions.Finish();
        captions.Update(new(5, "过期", true, []));
        Check(updates.Where(t => t.Final).Select(t => t.Text).SequenceEqual(["好", "好", "下一句"])
            && updates.Count == 6, "empty final, missing final, stale sentence and terminal flush");

        updates.Clear();
        captions = new(new(MaxSeconds: 15), updates.Add);
        captions.Update(new(0, "起点 API 3.1", false,
            [Word("起点", 5000), Word("api", 6000), Word("3.1", 6650)]));
        captions.SetMaxSeconds(1);
        captions.Update(new(0, "起点 API 3.1，继续", false,
            [Word("起点", 5000), Word("api", 6000), Word("3.1，", 6650), Word("继续", 7100, false)]));
        Check(updates.Count == 3 && updates[1] == new Transcript("起点 API 3.1，", true)
            && updates[2] == new Transcript("继续", false), "live duration change keeps the visible words together");
        captions.Update(new(0, "新的起点 API 3.1，继续吧！", true,
            [Word("新的起点", 5000), Word("API", 6000), Word("3.1，", 6650), Word("继续吧！", 7050)]));
        Check(updates.Count == 4 && updates[^1] == new Transcript("继续吧！", true),
            "reformatted fixed prefix and adjusted timestamps do not replay the prefix");

        updates.Clear();
        captions = new(new(MaxSeconds: 1), updates.Add);
        captions.Update(new(0, "试试修订", false, [Word("试试", 0, false), Word("修订", 1200)]));
        captions.Update(new(0, "试试修改", false, [Word("不匹配", 0), Word("修改", 1200)]));
        Check(updates.Count == 2 && updates.All(t => !t.Final), "unstable or misaligned words cannot be sealed");
        captions.Update(new(0, "试试修改，新版本", false,
            [Word("试试", 0), Word("修改，", 1200), Word("新版本", 2300, false)]));
        captions.Update(new(0, "试试修改，新版本！", true, []));
        Check(updates.Where(t => t.Final).Select(t => t.Text).SequenceEqual(["试试修改，", "新版本！"]),
            "a final without word metadata still resumes at the correct offset");

        updates.Clear();
        captions.Update(new(1, "WebSocket 3.14，正常！", true,
            [Word("Web", 0, false), Word("Socket", 1100), Word("3.", 1600), Word("14", 2800),
             Word("，", 3000), Word("正常！", 3200)]));
        Check(updates.Select(t => t.Text).SequenceEqual(["WebSocket", "3.14，", "正常！"]) && updates.All(t => t.Final),
            "multiple final breaks leave subwords, decimals and punctuation intact");
        updates.Clear();
        captions.Update(new(2, "字\uFE00形", true, [Word("字", 0), Word("\uFE00", 1100), Word("形", 1400)]));
        Check(updates.Select(t => t.Text).SequenceEqual(["字\uFE00", "形"]), "preserve Unicode variation selectors");

        updates.Clear();
        var lexicon = new Lexicon([new WordPack("test", true,
            [new("GitHub", ["git hub"], Effect: WordEffect.Gold), new("OK", [], Standalone: "好")])], accurate: false);
        captions = new(new(MaxSeconds: 1, Vocabulary: lexicon), updates.Add);
        captions.Update(new(0, "好上 git hub", false, [Word("好", 0), Word("上", 1200), Word("git hub", 1500)]));
        captions.Update(new(0, "好上 git hub！", true, []));
        captions.Update(new(1, "好", true, []));
        Check(updates.Count == 4 && updates[0].Text == "好" && updates[1].Text == "上 GitHub"
            && updates[2].Text == "上 GitHub！" && updates[2].RawText == "上 git hub！"
            && updates[2].Marks is [WordMark(2, 6, WordEffect.Gold)] && updates[3].Text == "OK",
            "local corrections, mark offsets and standalone rules respect reading breaks");
        Console.WriteLine("PASS: cloud revisions, stable reading breaks, finalization and vocabulary");
    }
}
