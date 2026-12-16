using System.Diagnostics;
using System.IO;
using System.Text;
using NAudio.Wave;
using VoxFloat.Audio;

class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args is ["--qwen-live"]) return QwenLiveChecks.Run();
        if (args is ["--room-peer"])
        {
            try { return RoomChecks.RunPeer().WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult(); }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name); return 1; }
        }
        SceneChecks.Run();
        StyleChecks.Run();
        SpeechChecks.Run();
        SpeechLevelChecks.Run();
        VolumeChecks.Run();
        PreferenceChecks.Run();
        CloudCredentialChecks.Run();
        CloudCaptionChecks.Run();
        QwenProtocolChecks.Run();
        CloudDecoderChecks.Run();
        if (args.Contains("--cloud-credentials")) { CloudCredentialChecks.RoundTrip(); return 0; }
        VocabularyChecks.Run();
        VoiceProfileChecks.Run();
        KeywordChecks.Run();
        ModelCatalogChecks.Run();
        PronunciationChecks.Run();
        if (args.Contains("--online-models")) { ModelCatalogChecks.Online(); return 0; }
        if (args.Contains("--pronunciation")) { PronunciationChecks.Replay(); return 0; }
        RoomChecks.Unit();
        if (args.Contains("--room-ui")) return RoomUiChecks.Run();
        if (args.Contains("--rooms"))
        {
            try { RoomChecks.Run().WaitAsync(TimeSpan.FromSeconds(50)).GetAwaiter().GetResult(); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args.Contains("--obs") || args.Contains("--obs-demo")) return ObsChecks.Run(args.Contains("--obs-demo"));
        if (args.Contains("--obs-server"))
        {
            ObsServerChecks.Run().WaitAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult();
            return 0;
        }
        if (args.Contains("--unit")) return 0;
        if (args.Contains("--terms")) { TermChecks.Run(); return 0; }
        if (args.Contains("--continuous")) { ContinuousChecks.Run(!args.Contains("--fast")); return 0; }
        if (args.Contains("--pipeline")) { PipelineChecks.Run(); return 0; }
        if (args.Contains("--desktop")) { DesktopChecks.Run(); return 0; }
        if (args.Contains("--ui")) { VisualChecks.Run(); return 0; }
        var timer = Stopwatch.StartNew();
        List<Transcript> events = [];
        using var decoder = new SpeechDecoder(args.Contains("--eco") ? 1 : 2, t => events.Add(t),
            new SpeechOptions(Accurate: !args.Contains("--fast"), MaxSeconds: args.Contains("--short") ? 1 : SpeechOptions.DefaultSeconds));
        Console.WriteLine($"Load {timer.ElapsedMilliseconds}ms");
        double audio = 0;
        timer.Restart();
        foreach (var wav in Directory.GetFiles("models/test_wavs", "*.wav").Concat(Directory.Exists(".work/voices") ? Directory.GetFiles(".work/voices", "*.wav") : []).Order())
        {
            events.Clear();
            using var reader = new WaveFileReader(wav);
            var conv = new MonoConverter(reader.WaveFormat);
            var bytes = new byte[reader.WaveFormat.AverageBytesPerSecond / 20];
            int read, count = 0;
            while ((read = reader.Read(bytes, 0, bytes.Length)) > 0)
            {
                var data = conv.ConvertBlock(bytes, read);
                decoder.Feed(data);
                count += data.Length;
            }
            audio += reader.TotalTime.TotalSeconds;
            Check(Math.Abs(count / 16000.0 - reader.TotalTime.TotalSeconds) < .01, "sample rate");
            for (int i = 0; i < 26; i++) decoder.Feed(new float[1600]);
            Console.WriteLine($"{wav} ({events.Count} updates): " +
                string.Join(" / ", events.Where(t => t.Final).Select(t => t.Text)));
            Check(events.Any(t => !t.Final) && events.Last().Final, "interim + final");
        }
        decoder.Finish();
        Console.WriteLine($"Total {audio:f2}s processed in {timer.Elapsed.TotalSeconds:f2}s. Peak process working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MiB.");
        return 0;
    }

    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("Check failed: " + what);
    }
}
