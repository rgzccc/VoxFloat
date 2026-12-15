using System.IO;
using NAudio.Wave;
using VoxFloat.Audio;

internal static class KeywordChecks
{
    internal static void Run()
    {
        foreach (string valid in new[] { "qia lo", "QIA LUO", "qià luó", "qia4luo2", "qia4-lo5", "nǚ'ér", "nv3 er2", "nU:3 er2" })
            if (!KeywordDetector.IsPinyin(valid)) throw new Exception("Invalid pinyin rejection: " + valid);
        foreach (string invalid in new[] { "", "qia", "qia6 lo", "qia loo", "qia1 @lo", "qia lo #3", "qià3 luo", "GitHub", "W T H", "qialuo" })
            if (KeywordDetector.IsPinyin(invalid)) throw new Exception("Invalid pinyin accepted: " + invalid);
        if (KeywordDetector.ReadSyllable("qià") != ("qia", 4) ||
            KeywordDetector.ReadSyllable("qia") != ("qia", 0) ||
            KeywordDetector.ReadSyllable("lo0") != ("lo", 5) ||
            KeywordDetector.ReadSyllable("lǜ") != ("lv", 4) ||
            KeywordDetector.ReadSyllable("nǚ") != ("nv", 3) ||
            !KeywordDetector.SplitPinyin("qia4luo2").SequenceEqual(["qia4", "luo2"]))
            throw new Exception("Tone or syllable normalization lost data.");
        (string, string)[] paths = [
            ("A", "q ià l o"), ("B", "q ià l o"), ("A", "q ià l o"),
            ("A", "q ià l uó"), ("A", "q ià l uó")
        ];
        foreach (var order in new[] { paths, paths.Reverse().ToArray() })
            if (!KeywordDetector.UniquePaths(order).SequenceEqual([("q ià l uó", "A")]))
                throw new Exception("Competing phone paths must be dropped without losing unique alternatives.");
    }

    internal static void Integration(string directory)
    {
        var hits = new List<(string Key, double Start, double End)>();
        using var ambiguous = new KeywordDetector(directory, [
            ("A", "qia lo", true), ("B", "qia lo", true), ("unknown", "UNKNOWABLEZXYZZY", false)
        ], (_, _, _) => throw new Exception("Ambiguous pronunciation cannot be an acoustic hit."));
        if (ambiguous.Loaded != 0) throw new Exception("Conflicting phones must be skipped.");
        ambiguous.Feed(new float[1600]);
        ambiguous.Finish();
        ambiguous.Reset();

        using var model = new KeywordDetector(directory, [
            ("Ciallo", "qia lo", true), ("Ciallo-variant", "qia luo", true),
            ("Ciallo-variant", "qià luó | qia4 luo2", true),
            ("GitHub", "GitHub", false), ("WTH", "W T H", false),
            ("Missing", "UNKNOWABLEZXYZZY", false), ("Unknown", "GitHub @k1", false),
            ("light", "LIGHT UP", false), ("France", "fa3 guo2", true)
        ], (key, start, end) => hits.Add((key, start, end)));
        if (model.Loaded != 6) throw new Exception($"Expected six distinct keys, got {model.Loaded}.");
        string folder = Path.Combine(directory, "test_wavs");
        if (!Directory.Exists(folder)) return;
        using var wav = new WaveFileReader(Path.Combine(folder, "en_0.wav"));
        var buffer = new byte[wav.Length];
        float[] english = new MonoConverter(wav.WaveFormat).ConvertBlock(buffer, wav.Read(buffer, 0, buffer.Length));
        for (int i = 0; i < 2; ++i)
        {
            model.Reset();
            hits.Clear();
            model.Feed(new float[48000]);
            model.Feed(english);
            model.Feed(new float[32000]);
            model.Feed(english);
            model.Finish();
            model.Finish();
            Console.WriteLine("Repeated: " + string.Join(", ", hits));
            if (hits.Count != 2 || hits.Any(h => h.Key != "light" || h.Start < 3 || h.Start >= h.End) ||
                Math.Abs(hits[1].Start - hits[0].Start - english.Length / 16000.0 - 2) > .25)
                throw new Exception("Unexpected keyword timing after silence or stream reset.");
        }
    }
}
