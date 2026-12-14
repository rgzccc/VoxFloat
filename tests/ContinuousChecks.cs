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

        (string Text, int Count) Decode(int seconds)
        {
            var settings = new Preferences { Hold = .4, MaxChars = 10 };
            var scene = new CaptionScene();
            var text = new StringBuilder();
            int count = 0;
            double now = 0, last = 0, longest = 0;
            void Receive(Transcript t)
            {
                scene.Feed(t, now, settings);
                scene.Layout(540, 40, _ => 40, now, true, settings.MaxChars);
                var visible = scene.Phrases.SelectMany(p => p.Letters)
                    .Count(c => c.Visible && !string.IsNullOrWhiteSpace(c.Text));
                if (visible > settings.MaxChars * 2) throw new Exception("Too many letters on screen");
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
            if (scene.Phrases.Count != 0 || count < 5 || longest > seconds + 3)
                throw new Exception($"Stream stalled or failed to clear at {seconds}s, longest gap {longest:F2}s");
            Console.WriteLine($"Window {seconds}s, stream {now:F2}s, {count} finals, longest gap {longest:F2}s.");
            return (text.ToString(), count);
        }

        var shortPhrases = Decode(3);
        var longPhrases = Decode(15);
        if (shortPhrases.Count <= longPhrases.Count || shortPhrases.Text != longPhrases.Text)
            throw new Exception($"Re-segmentation changed transcripts ({shortPhrases.Text.Length}/{longPhrases.Text.Length} letters)");
        Console.WriteLine($"PASS: {shortPhrases.Text.Length} letters preserved across different reading breaks");
    }
}
