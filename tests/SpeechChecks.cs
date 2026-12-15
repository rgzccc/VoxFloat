using VoxFloat.Audio;

internal static class SpeechChecks
{
    public static void Run()
    {
        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("Speech check failed: " + what);
        }

        List<Transcript> updates = [];
        var captions = new SpeechSegmenter(new(MaxSeconds: 3), updates.Add);
        captions.Update(" HELLO WEL", [" HELLO", " WEL"], [0, 2.1f], false);
        captions.Update(" HELLO WELCOME", [" HELLO", " WEL", "COME"], [0, 2.1f, 3.2f], false);
        Check(updates.All(t => !t.Final), "hold for the end of an English word");
        captions.Update(" HELLO WELCOME TO", [" HELLO", " WEL", "COME", " TO"], [0, 2.1f, 3.2f, 3.5f], false);
        Check(updates[^2] == new Transcript("Hello welcome,", true) &&
              updates[^1] == new Transcript("To", false), "soft split continues with the next word");
        captions.Update(" HELLO WELCOME TO YOU", [" HELLO", " WEL", "COME", " TO", " YOU"], [0, 2.1f, 3.2f, 3.5f, 3.8f], true);
        captions.Finish();
        Check(updates[^1] == new Transcript("To you.", true) && updates.Count(t => t.Final) == 2, "flush once");

        updates.Clear();
        const string sentence = "我们现在来试试持续说话时字幕能不能保持流畅不重复也不遗漏";
        string[] words = sentence.Select(c => c.ToString()).ToArray();
        float[] times = words.Select((_, i) => i * .33f).ToArray();
        for (int i = 1; i <= words.Length; i++)
            captions.Update(sentence[..i], words[..i], times[..i], false);
        captions.Finish();
        var finals = updates.Where(t => t.Final).ToArray();
        Check(finals.Length >= 3 && finals[0].Text.EndsWith('，') &&
              string.Concat(finals.Select(t => t.Text.TrimEnd('，', '。'))) == sentence, "continuous sentence integrity");

        updates.Clear();
        captions.Update("测试字幕", ["测", "试", "字", "幕"], [0, 1, 3, 3.2f], false);
        captions.Update("调试字幕", ["调", "试", "字", "幕"], [0, 1, 3, 3.2f], true);
        Check(updates[^1] == new Transcript("字幕。", true), "revised committed prefix is never replayed");
        Check(SpeechDecoder.Clean("你好 WORLD") == "你好 world", "mixed language spacing");

        updates.Clear();
        captions.Update(" HELLO YOU", ["HELLO", "YOU"], [0, 1], false);
        captions.Observe(new float[3 * 16000]);
        captions.Update(" HELLO YOU ARE", ["HELLO", "YOU", "ARE"], [0, 1, 3], false);
        captions.Update(" HELLO YOU ARE NEXT", [], [], true);
        Check(updates[^3] == new Transcript("Hello you,", true) &&
              updates[^1] == new Transcript("Are next.", true), "sample clock fallback with unmatched subwords");

        updates.Clear();
        captions.Update("前半部分", [], [], false);
        captions.Observe(new float[3 * 16000]);
        captions.Update("前半部分后半部分", [], [], false);
        captions.Finish();
        Check(updates[^3] == new Transcript("前半部分，", true) &&
              updates[^1] == new Transcript("后半部分。", true), "no spaces and no word timestamps");

        updates.Clear();
        captions.Update(" THE DAY AFTER", [" THE", " DAY", " AFTER"], [0, .5f, 1.5f], false);
        captions.Update(" THE DAY AFTER TOMORROW", [" THE", " DAY", " AFTER", " TOMORROW"], [0, .5f, 1.5f, 2.4f], false);
        captions.Finish();
        Check(updates.Single(t => t.Final).Text == "The day after tomorrow.", "avoid a break after a preposition");

        // Synthetic, deterministic voiced signals. Deliberately split on odd samples.
        static float[] Tone(double seconds, int hz, double amplitude = .1) =>
            Enumerable.Range(0, (int)(seconds * 16000))
                .Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / 16000))).ToArray();

        updates.Clear();
        var rapid = new SpeechSegmenter(new(MaxSeconds: 15), updates.Add);
        rapid.Update("准备好了吗", [], [], false);
        Check(updates.Single() == new Transcript("准备好了吗", false), "premature final without a following word");
        rapid.Update("准备好了吗我们出发", [], [], false);
        Check(updates[^2] == new Transcript("准备好了吗？", true) && updates[^1] == new Transcript("我们出发", false),
            "early question before the duration limit");
        rapid.Update("准备好了吗我们出发。到了吗？到了！", [], [], true);
        Check(updates.Where(t => t.Final).Select(t => t.Text).SequenceEqual(["准备好了吗？", "我们出发。", "到了吗？", "到了！"]),
            "multiple sentences arriving in the final batch");

        updates.Clear();
        rapid.Update(" VERSION 3.14 IS READY?! YES.", [], [], true);
        Check(updates.Select(t => t.Text).SequenceEqual(["Version 3.14 is ready?!", "Yes."]),
            "keep decimal points and adjacent punctuation intact");
        updates.Clear();
        var pauses = new SpeechSegmenter(new(MaxSeconds: 15, Intonation: false), updates.Add);
        foreach (var part in Tone(.64, 160).Concat(new float[5120]).Concat(Tone(.32, 180)).Chunk(973))
            pauses.Observe(part);
        pauses.Update("到站下车", ["到","站","下","车"], [0, .3f, .96f, 1.1f], false);
        Check(updates.SequenceEqual([new Transcript("到站。", true), new Transcript("下车", false)]),
            "pause before a new word without intonation analysis");
        pauses.Finish();
        updates.Clear();
        pauses.Observe(Tone(1.28, 160));
        pauses.Update("到站下车", ["到","站","下","车"], [0, .3f, .96f, 1.1f], false);
        Check(updates.Single().Text == "到站下车", "slow syllable is not a pause");

        updates.Clear();
        var shortest = new SpeechSegmenter(new(MaxSeconds: 1), updates.Add);
        shortest.Update("第一句第二句", ["第","一","句","第","二","句"], [0,.3f,.6f,1,1.2f,1.45f], false);
        Check(updates.SequenceEqual([new Transcript("第一句，", true), new Transcript("第二句", false)]),
            "one-second reading break");
        updates.Clear();
        var live = new SpeechSegmenter(new(MaxSeconds: 15), updates.Add);
        live.Update("持续说话", ["持","续","说","话"], [0,.4f,.8f,1.2f], false);
        live.SetMaxSeconds(1);
        live.Update("持续说话继续", ["持","续","说","话","继","续"], [0,.4f,.8f,1.2f,1.55f,1.8f], false);
        Check(updates[^2] == new Transcript("持续说话，", true) && updates[^1].Text == "继续",
            "live slider update must not replay the visible prefix");
        Check(SpeechPunctuation.EndsSentence("第一句说完了", "第二句开始") &&
            !SpeechPunctuation.EndsSentence("我告诉了", "你一个秘密"), "distinguish a completed clause from a verb");
        updates.Clear();
        var uninterrupted = new SpeechSegmenter(new(MaxSeconds: 15), updates.Add);
        uninterrupted.Update(sentence, words, times, false);
        Check(updates.Single() == new Transcript(sentence, false), "wrapping must not confirm the utterance");
        uninterrupted.Finish();
        Check(updates.Single(t => t.Final).Text == sentence + "。", "one complete transcript after several rows");
        updates.Clear();
        var bilingual = new SpeechSegmenter(new(MaxSeconds: 1), updates.Add);
        bilingual.Update(" ON TIME教", [" ON", " TIME", "教"], [0, .3f, .8f], false);
        bilingual.Update(" ON TIME教准", [" ON", " TIME", "教", "准"], [0, .3f, .8f, 1.2f], false);
        Check(updates.All(t => !t.Final), "premature commit after the first Hanzi following English");
        bilingual.Update(" ON TIME要准时", [" ON", " TIME", "要", "准", "时"], [0, .3f, .8f, 1.2f, 1.5f], true);
        Check(string.Concat(updates.Where(t => t.Final).Select(t => t.Text.TrimEnd('，', '。'))) == "On time 要准时",
            "mixed-language correction lost");

        static string Say(string text, float[] signal, bool enabled = true)
        {
            List<Transcript> events = [];
            var segment = new SpeechSegmenter(new(Intonation: enabled), events.Add);
            foreach (var chunk in signal.Chunk(981)) segment.Observe(chunk);
            segment.Observe(new float[16000]);
            segment.Update(text, [], [], true);
            return events.Single().Text;
        }

        Check(Say("嗯", Tone(.8, 160)) == "嗯——", "sustained filler");
        Check(Say("嗯嗯", Tone(.80, 160)) == "嗯——", "one continuous sound decoded twice");
        Check(Say("嗯嗯", [..Tone(.26, 160), ..new float[3200], ..Tone(.65, 160)]) == "嗯嗯。", "actual repetition");
        updates.Clear();
        captions.Observe(Tone(.80, 160));
        captions.Update("嗯", ["嗯"], [0], true);
        captions.Observe(new float[16000]);
        captions.Update("嗯", ["嗯"], [0], false);
        captions.Update("嗯", ["嗯"], [0], true);
        Check(updates.Count == 1 && updates[0] == new Transcript("嗯——", true), "no echo after reset");
        Check(Say("嗯", Tone(.24, 160)) == "嗯。", "trailing silence is not a long sound");
        Check(Say("嗯", [..Tone(.34, 160), ..new float[4000], ..Tone(.32, 160)]) == "嗯。", "separate syllables");
        Check(Say("嗯", Tone(.80, 160), false) == "嗯。", "opt out");
        Check(Say("真的", [..Tone(.56, 160), ..Tone(.18, 240)]) == "真的？", "rising pitch");
        Check(Say("真的", [..Tone(.56, 160), ..Tone(.18, 240, .3)]) == "真的？！", "emphatic rise");
        Check(Say("你好吗", []) == "你好吗？" && Say("太好了", []) == "太好了！", "textual cues");
        Check(Say(" ARE YOU READY", []) == "Are you ready?" && Say(" WOW", []) == "Wow!", "English cues");
        Check(Say(" HAVE A NICE DAY", []) == "Have a nice day.", "imperative is not a question");
        Check(Say("你好", [..Tone(.56, 160), ..Tone(.18, 240)]) == "你好。", "lexical tone alone");
        Check(Say("哇！", []) == "哇！", "keep existing punctuation");
        Console.WriteLine("PASS: reading breaks, stable word boundaries, pitch, duration and punctuation");
    }
}
