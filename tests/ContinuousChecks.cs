using System.Text;
using NAudio.Wave;
using VoxFloat;
using VoxFloat.Audio;
using VoxFloat.Captions;

internal static class ContinuousChecks
{
    // Replay the same unbroken stream at both ends of the duration slider, including
    // the native recognizer's 90-second reset. A display break must not cost a word.
    internal static void Run(bool beam)
    {
        using var input = new WaveFileReader("models/test_wavs/8k.wav");
        var converter = new MonoConverter(input.WaveFormat);
        var bytes = new byte[input.Length];
        int n = input.Read(bytes, 0, bytes.Length);
        var audio = converter.ConvertBlock(bytes, n);
        var parts = audio.Chunk(800).ToArray();

        (string Text, int Count) Decode(double seconds)
        {
            var settings = new Preferences { Hold = .4, MaxChars = 10 };
            var scene = new CaptionScene();
            var text = new StringBuilder();
            int count = 0, exits = 0;
            double now = 0, last = 0, longest = 0;
            void Receive(Transcript t)
            {
                scene.Feed(t, now, settings);
                var lastRow = scene.ExitingRows.LastOrDefault();
                scene.Layout(540, 40, _ => 40, now, true, settings.MaxChars);
                if (lastRow != scene.ExitingRows.LastOrDefault()) exits++;
                if (scene.Phrases.Count > 3 || scene.Phrases.Any(p =>
                    p.Letters.Count(c => c.Visible && !string.IsNullOrWhiteSpace(c.Text)) > settings.MaxChars * 2))
                    throw new Exception("Live text or an outgoing sentence exceeded its layout");
                if (scene.Phrases.SkipLast(1).Any(p => !p.Raised || p.Confirmed == null || p.FallAt > now + .9))
                    throw new Exception("Continuous speech stalled a previous sentence");
                if (!t.Final) return;
                var phrase = scene.Phrases[^1];
                if (phrase.FallAt < now + settings.Hold) throw new Exception("Released before hold");
                longest = Math.Max(longest, now - last);
                last = now;
                count++;
                foreach (var c in t.Text.Where(char.IsLetterOrDigit)) text.Append(char.ToUpperInvariant(c));
            }
            using var decoder = new SpeechDecoder(2, Receive, new SpeechOptions(1.5, seconds, false, beam));
            while (now < 95)
            {
                foreach (var part in parts)
                {
                    now += part.Length / 16000.0;
                    scene.Prune(now, CaptionStyle.Floating);
                    decoder.Feed(part);
                }
            }
            decoder.Finish();
            scene.Prune(now + 5, CaptionStyle.Floating);
            if (scene.Phrases.Count != 0 || scene.ExitingRows.Count != 0 || count < 5 || longest > seconds + 3)
                throw new Exception($"Stream stalled or failed to clear at {seconds}s, longest gap {longest:F2}s");
            if (seconds == 15 && exits == 0) throw new Exception("No old rows animated during continuous speech");
            Console.WriteLine($"Window {seconds}s, stream {now:F2}s, {count} finals, {exits} row exits, longest gap {longest:F2}s.");
            return (text.ToString(), count);
        }

        var shortPhrases = Decode(1);
        var middle = Decode(2.5);
        var longPhrases = Decode(15);
        if (shortPhrases.Count <= middle.Count || middle.Count < longPhrases.Count)
            throw new Exception("Shorter time targets did not yield more reading breaks");
        foreach (var (target, result) in new[] { (1d, shortPhrases.Text), (2.5, middle.Text) })
        {
            if (result == longPhrases.Text) continue;
            var reference = longPhrases.Text;
            int i = 0;
            while (i < Math.Min(result.Length, reference.Length) && result[i] == reference[i]) i++;
            string Near(string s) => s[Math.Max(0, i - 16)..Math.Min(s.Length, i + 18)];
            throw new Exception($"Re-segmentation changed text at {i} ({result.Length}/{reference.Length} letters): " +
                $"{target}s {Near(result)} vs 15s {Near(reference)}");
        }
        Console.WriteLine($"PASS: {shortPhrases.Text.Length} letters preserved across different reading breaks");
    }
}
