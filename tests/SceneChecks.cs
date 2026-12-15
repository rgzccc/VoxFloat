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
        OverflowChecks();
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

    private static void OverflowChecks()
    {
        const string first = "第一行会独立散落", second = "第二行会向上移动", third = "第三行会继续出现";
        var scene = new CaptionScene();
        var p = new Preferences { MaxChars = 8, Hold = 5, Spread = 1.3 };
        void Show(string text, double at, bool final = false, double width = 800)
        {
            scene.Feed(new(text, final), at, p);
            scene.Layout(width, 30, _ => 10, at, true, p.MaxChars);
        }
        static string Visible(Phrase phrase) => string.Concat(phrase.Letters.Where(c => c.Visible).Select(c => c.Text));
        Show(first + second, 0);
        var active = scene.Phrases.Single();
        var expected = active.Letters[0].Position(1);
        var survivor = active.Letters[8];
        Assert(Visible(active) == first + second && scene.ExitingRows.Count == 0, "two full rows exited early");
        Show(first + second + "第", 1);
        var exit = scene.ExitingRows.Single();
        Assert(exit.FallAt == 1 && exit.Motion.Spread == 1.3 && exit.Confirmed == null && Visible(exit) == first &&
            exit.Letters[0].Position(1.25) == expected && !ReferenceEquals(exit.Letters[0], active.Letters[0]),
            "overflow lost the first row, shared mutable glyphs, or waited for the sentence hold");
        Assert(active.Confirmed == null && double.IsInfinity(active.FallAt) && Visible(active) == second + "第" &&
            active.Letters[8] == survivor && survivor.Birth < 1 && active.ScrollOffset(1) == 1,
            "scroll finalized the live partial or replayed the surviving row");
        var pose = CaptionStyle.Floating.Pose(exit.Letters[0], exit, expected, 30, 1.22);
        Assert(pose.Alpha > 0 && pose.Roll != 0 && pose.X != expected.X && active.ScrollOffset(1.22) is > 0 and < 1,
            "row exit did not animate with live scrolling");
        Show(first + second + "地三", 1.24);
        Show(first + second + third, 1.33);
        Show(first + second + "第三行", 1.38);
        Assert(scene.ExitingRows.Single() == exit && Visible(active) == second + "第三行", "correction replayed an exit");
        Show(first + second, 1.45);
        Assert(Visible(active) == second && scene.ExitingRows.Single() == exit, "retired text returned after rollback");
        Show(first + second + third, 1.56);
        Show(first + second + third + "四", 1.6);
        Assert(scene.ExitingRows.Count == 2 && Visible(scene.ExitingRows[1]) == second &&
            Visible(active) == third + "四", "fourth line did not retire the second independently");
        scene.Prune(3, true);
        Assert(scene.ExitingRows.Count == 0 && double.IsInfinity(scene.NextFrameAt(3, CaptionStyle.Floating)),
            "row animation leaked or idle renderer did not sleep");
        Show(first + second + third + "四。", 3.1, true);
        Assert(active.Text == first + second + third + "四。" && Visible(active) == third + "四。" &&
            scene.ExitingRows.Count == 0 && active.FallAt > 8, "final duplicated an overflow or lost the transcript");

        foreach (var style in new[] { "floating", "classic", "pulse", "bubble", "comic" })
        {
            scene.Clear();
            p.SelectStyle(style);
            p.MaxChars = 42;
            Show(first + second, 0, width: 80);
            Show(first + second + "三", 1, true, 80);
            Assert(Visible(scene.ExitingRows.Single()) == first && Visible(scene.Phrases.Single()) == second + "三",
                "physical width overflow failed on " + style);
            scene.Clear();
            Assert(scene.ExitingRows.Count == 0, "clear left frozen glyphs");
        }
        Show(first + second + third, 0);
        scene.Layout(80, 30, _ => 10, 1, false, 42);
        Assert(scene.ExitingRows.Count == 0, "resize should not fake a speech update");
        scene.Layout(800, 30, _ => 10, 1.1, false, 42);
        Assert(Visible(scene.Phrases.Single()) == first + second + third, "resize discarded text");
        Console.WriteLine("PASS: rolling rows, independent flight, fourth row, revision, final, resize and five styles");
    }
}
