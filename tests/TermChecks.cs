using System.Diagnostics;
using VoxFloat.Vocabulary;
using System.IO;
using NAudio.Wave;
using VoxFloat.Audio;

internal static class TermChecks
{
    internal static void Run()
    {
        string[] files = Directory.GetFiles(".work/terms", "*.wav").Order().ToArray();
        if (files.Length == 0) throw new Exception("Run scripts/TestTerms.ps1 first.");
        var targets = new Dictionary<string, string>
        {
            ["en-name"] = "GitHub", ["en-intro"] = "VoxFloat", ["en-letters"] = "WTH",
            ["en-greeting"] = "Ciallo～", ["zh-homophone"] = "浮言字幕", ["zh-mixed"] = "GitHub"
        };
        int found = 0, controls = 0, expected = 0;
        var baseline = new Dictionary<string, string>();
        foreach (var enabled in new[] { false, true })
        {
            var words = new Lexicon(enabled ? WordPack.Defaults().Select(p => p with { Enabled = true }) : []);
            var finals = new List<string>();
            using var model = new SpeechDecoder(2, t => { if (t.Final) finals.Add(words.Apply(t).Text); },
                new SpeechOptions(Hotwords: words.Hotwords));
            var watch = Stopwatch.StartNew();
            foreach (var file in files)
            {
                using var wav = new WaveFileReader(file);
                var converter = new MonoConverter(wav.WaveFormat);
                var data = new byte[wav.Length];
                var n = wav.Read(data, 0, data.Length);
                model.Feed(converter.ConvertBlock(data, n));
                model.Feed(new float[16000 * 3]);
                if (finals.Count == 0) throw new Exception("No final for " + file);
                var sample = Path.GetFileNameWithoutExtension(file);
                string result = string.Join(" ", finals);
                if (!enabled) baseline.Add(sample, result);
                else
                {
                    Console.WriteLine($"{sample}  {baseline[sample]} -> {result}");
                    if (sample.EndsWith("-negative"))
                    {
                        controls++;
                        if (result != baseline[sample]) throw new Exception("Unexpected change in control sentence: " + sample);
                    }
                    if (targets.TryGetValue(sample, out var target))
                    {
                        expected++;
                        if (result.Contains(target, StringComparison.Ordinal)) found++;
                    }
                }
                finals.Clear();
            }
            model.Finish();
            Console.WriteLine($"Decoded in {watch.Elapsed.TotalSeconds:F2}s");
        }
        Console.WriteLine($"Target spellings: {found}/{expected}. Unchanged controls: {controls}.");
        if (expected == 0 || found != expected || controls == 0)
            throw new Exception("Check target spellings and installed SAPI voices.");
    }
}
