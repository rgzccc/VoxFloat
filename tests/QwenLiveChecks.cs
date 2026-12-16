using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using NAudio.Wave;
using VoxFloat.Audio;
using VoxFloat.Audio.Cloud;
using VoxFloat.Vocabulary;

// Explicitly invoked only. No microphone, system capture, user preferences, custom lexicon or fallback.
internal static class QwenLiveChecks
{
    internal static int Run()
    {
        const string hash = "7D93384CA14702CC584A7A33FE2FED92E89E708549161CB12EA38C916882103B";
        using var file = File.OpenRead("models/test_wavs/0.wav");
        if (Convert.ToHexString(SHA256.HashData(file)) != hash)
            throw new InvalidDataException("Expected the original bilingual model test fixture.");
        file.Position = 0;
        using var reader = new WaveFileReader(file);
        var converter = new MonoConverter(reader.WaveFormat);
        var provider = new QwenProvider();
        string key = CloudCredentials.Read(provider.CredentialId);
        if (key.Length == 0) { Console.Error.WriteLine("Configure the Beijing API key in Models first."); return 1; }
        try
        {
            var sw = Stopwatch.StartNew();
            CloudCatalog.ProbeAsync(provider, key, CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine($"Silent connection test OK ({sw.ElapsedMilliseconds} ms)");
            sw.Restart();
            long first = -1;
            var completed = new List<string>();
            var vocabulary = new Lexicon(WordPack.Defaults(), accurate: false);
            using var decoder = new CloudDecoder(new(provider, true, false), new SpeechOptions(Vocabulary: vocabulary), true,
                t =>
                {
                    if (!t.Final && first < 0) first = sw.ElapsedMilliseconds;
                    if (t.Final && !t.Withdrawn) completed.Add(t.Text);
                }, CancellationToken.None, () => key, () => throw new InvalidOperationException());
            Console.WriteLine($"Connected in {sw.ElapsedMilliseconds} ms");
            sw.Restart();
            byte[] bytes = new byte[reader.WaveFormat.AverageBytesPerSecond / 10];
            int count;
            while ((count = reader.Read(bytes, 0, bytes.Length)) > 0)
            {
                int delay = (int)(reader.CurrentTime.TotalMilliseconds - sw.ElapsedMilliseconds);
                if (delay > 0) Thread.Sleep(delay);
                decoder.Feed(converter.ConvertBlock(bytes, count));
            }
            long end = sw.ElapsedMilliseconds;
            decoder.Finish();
            var text = string.Join("", completed);
            Console.WriteLine($"First partial {first} ms; {completed.Count} finals; drain {sw.ElapsedMilliseconds - end} ms.");
            Console.WriteLine($"Uploaded {decoder.Usage.Duration.TotalSeconds:F2} s. Provider usage: {decoder.Usage.InputTokens} in, {decoder.Usage.OutputTokens} out.");
            if (first < 0 || !text.Contains("昨天") || !text.Contains("Monday", StringComparison.OrdinalIgnoreCase)
                || !text.Contains("三")) return 1;
            Console.WriteLine("PASS: real bilingual streaming recognition through the last phrase");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(CloudError.From(e).Message);
            return 1;
        }
    }
}
