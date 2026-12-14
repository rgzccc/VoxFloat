using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SherpaOnnx;

namespace VoxFloat.Audio;

internal readonly record struct Transcript(string Text, bool Final);

internal sealed class SpeechDecoder : IDisposable
{
    private readonly OnlineRecognizer _recognizer;
    private readonly OnlineStream _stream;
    private readonly SpeechSegmenter _captions;
    private int _silentFrames;
    private bool _finished;

    // Guard native initialization against incomplete downloads or incompatible models.
    private static readonly (string Name, string Hash)[] Files =
    [
        ("encoder-epoch-99-avg-1.int8.onnx","8FA764187A261844F859D7143EBAA563AF5D10ADFECE4C18A8F414C88CBA2A9B"),
        ("decoder-epoch-99-avg-1.onnx","2E3B5EC371F8899EE6ACD829FD753BA45772DF57A91BDF37CDE3136354E7DB7D"),
        ("joiner-epoch-99-avg-1.onnx","5F2ADC585DD1BEC6421C8BB8660D2A73FC8B9CEB24491EF51399BA2A2F0FC31B"),
        ("tokens.txt","A8E0E4EC53810E433789B54A5C0134A7EAA2FFCA595A6334D54C00DA858841D3")
    ];

    public static bool Installed => Files.All(f => File.Exists(Model(f.Name)));
    private static string Model(string name) => Path.Combine(AppContext.BaseDirectory, "models", name);

    public SpeechDecoder(int threads, Action<Transcript> publish, SpeechOptions? options = null)
    {
        options ??= new SpeechOptions();
        _captions = new SpeechSegmenter(options, publish);
        foreach (var file in Files)
        {
            using var data = File.OpenRead(Model(file.Name));
            if (Convert.ToHexString(SHA256.HashData(data)) != file.Hash)
                throw new InvalidDataException("模型文件校验失败，请重新获取 models 目录。");
        }
        // INT8 encoder + FP32 decoder and joiner avoid repetition seen with all-INT8 on Mandarin.
        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Model(Files[0].Name);
        config.ModelConfig.Transducer.Decoder = Model(Files[1].Name);
        config.ModelConfig.Transducer.Joiner = Model(Files[2].Name);
        config.ModelConfig.Tokens = Model("tokens.txt");
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.NumThreads = Math.Clamp(threads, 1, 3);
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = options.Accurate ? "modified_beam_search" : "greedy_search";
        config.MaxActivePaths = 4;
        config.EnableEndpoint = 1;
        config.Rule1MinTrailingSilence = 2.4f;
        config.Rule2MinTrailingSilence = (float)Math.Clamp(options.PauseSeconds, .35, 1.5);
        // Normal reading breaks happen in managed code, without resetting the model
        // mid-word. Bound native state for pathological, uninterrupted streams.
        config.Rule3MinUtteranceLength = 90;
        _recognizer = new OnlineRecognizer(config);
        _stream = _recognizer.CreateStream();
    }

    public void Feed(float[] samples)
    {
        if (_finished || samples.Length == 0) return;
        // Keep acoustic observations aligned with decoding, even during large flushes.
        if (samples.Length > 1600)
        {
            foreach (var chunk in samples.Chunk(1600)) Feed(chunk);
            return;
        }
        if (Array.TrueForAll(samples, static f => Math.Abs(f) < 0.00001f))
        {
            if (_silentFrames >= 48000 && !_captions.HasPending) return;
            _silentFrames += samples.Length;
        }
        else _silentFrames = 0;
        _captions.Observe(samples);
        _stream.AcceptWaveform(16000, samples);
        Decode();
    }

    private void Decode()
    {
        while (_recognizer.IsReady(_stream))
        {
            _recognizer.Decode(_stream);
            var result = _recognizer.GetResult(_stream);
            bool endpoint = _recognizer.IsEndpoint(_stream);
            _captions.Update(result.Text ?? "", result.Tokens ?? [], result.Timestamps ?? [], endpoint);
            if (endpoint) _recognizer.Reset(_stream);
        }
    }

    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        _stream.AcceptWaveform(16000, new float[12800]);
        _stream.InputFinished();
        Decode();
        _captions.Finish();
    }

    internal static string Clean(string text)
    {
        var s = Regex.Replace(text.Trim(), @"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])", "");
        s = Regex.Replace(s, @"(?<=[a-zA-Z])(?=[\u3400-\u9fff])|(?<=[\u3400-\u9fff])(?=[a-zA-Z])", " ");
        if (s.Length == 0 || !s.Any(char.IsAsciiLetterUpper)) return s;
        s = Regex.Replace(s.ToLowerInvariant(), @"\bi\b", "I");
        return char.ToUpperInvariant(s[0]) + s.Substring(1);
    }

    public void Dispose()
    {
        _stream.Dispose();
        _recognizer.Dispose();
    }
}
