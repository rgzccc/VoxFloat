using VoxFloat;
using VoxFloat.Captions;
using VoxFloat.Audio;
using NAudio.Wave;
using System.Text;

internal static class SceneChecks
{
    static void Assert(bool pass, string reason)
    {
        if (!pass) throw new Exception(reason);
    }

    internal static void Run()
    {
        var p = new Preferences { Hold = 2.2 };
        var scene = new CaptionScene();
        scene.Feed(new("我想去背景玩", false), 0, p);
        var row = scene.Phrases.Single();
        var old = row.Letters.ToArray();
        scene.Feed(new("我想去北京玩", false), .3, p);
        Assert(ReferenceEquals(row.Letters[2], old[2]), "stable prefix replayed");
        Assert(ReferenceEquals(row.Letters[5], old[5]), "stable suffix replayed");
        Assert(row.Letters[3].Birth == old[3].Birth, "correction replayed");
        scene.Prune(12, true);
        Assert(scene.Phrases.Count == 1 && double.IsInfinity(row.FallAt), "partial text must never fall");
        scene.Feed(new("我想去北京玩两天", true), 13, p);
        Assert(row.FallAt >= 13.395 + p.Hold, "early drop before last glyph landed");
        scene.Prune(row.FallAt + 1, true);
        Assert(scene.Phrases.Count == 1, "exit truncated");
        scene.Prune(row.FallAt + 1.6, true);
        Assert(scene.Phrases.Count == 0, "exit not purged");
        scene.Feed(new("Hello world", false), 20, p);
        scene.Layout(7, 1, _ => 1, 21, false);
        var letters = scene.Phrases.Single().Letters;
        Assert(letters[6].Position(21).Y == 0 && letters[5].Position(21).Y < 0, "word wrapping");
        scene.Feed(new("Hello world", true), 24, p);
        Assert(scene.Phrases.Single().FallAt == 24 + p.Hold, "late confirmation");
        scene.Feed(new("中英混排 e\u0301", false), 25, p);
        Assert(scene.Phrases[^1].Letters.Count == 6, "combining mark split");
        scene.Layout(5, 1, _ => 1, 25, true);
        Assert(scene.Phrases.SelectMany(r => r.Letters).Where(l => l.Visible).Select(l => l.Position(26).Y).Distinct().Count() == 2, "two-line bound");
        scene.Clear();
        p.Animated = false;
        scene.Feed(new("普通字幕", true), 30, p);
        scene.Prune(30 + p.Hold + .3, false);
        Assert(!scene.Phrases.Any(), "classic fade");

        foreach (int rate in new[]{ 16000, 44100, 48000, 96000 })
        {
            var format = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
            var convert = new MonoConverter(format);
            var input = new float[rate * 2];
            for (int i = 0; i < rate; i++)
                input[2 * i] = (float)Math.Sin(i * 440 * 2 * Math.PI / rate);
            var bytes = new byte[input.Length * 4];
            Buffer.BlockCopy(input, 0, bytes, 0, bytes.Length);
            var mono = bytes.Chunk(8 * 467).SelectMany(buf => convert.ConvertBlock(buf, buf.Length)).ToArray();
            Console.WriteLine($"{rate} Hz -> {mono.Length} peak {mono.Max()}");
            Assert(Math.Abs(16000 - mono.Length) <= 2, "resample ratio");
            Assert(Math.Abs(mono.Max() - .5) < .05, "channel mixing");
        }
        Console.WriteLine("PASS: partial revisions, graphemes, wrapping, confirmation, hold, expiry, 16/44.1/48/96 kHz stereo");
    }
}
