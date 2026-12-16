using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using SherpaOnnx;
using VoxFloat.Vocabulary;

namespace VoxFloat.Audio;

internal readonly record struct Transcript(string Text, bool Final, WordMark[]? Marks = null)
{
    // Local provenance only. Never transmitted in RoomCaption.
    internal string? RawText { get; init; }
    internal string? HitReason { get; init; }
    internal string? Matched { get; init; }
    internal int CaptureEpoch { get; init; }
    internal bool Withdrawn { get; init; }
}

internal interface ISpeechDecoder : IDisposable
{
    string? Warning { get; }
    void SetMaxSeconds(double seconds);
    void FeedCaptured(float[] samples, int epoch);
    void Feed(float[] samples);
    void Finish();
}

internal sealed class SpeechDecoder : ISpeechDecoder
{
    private readonly OnlineRecognizer _recognizer;
    private OnlineStream _stream;
    private readonly SpeechSegmenter _captions;
    private int _captureEpoch;
    private int _silentFrames;
    private bool _finished;

    private readonly PronunciationSession? _words;
    public static bool Installed => ModelCatalog.Default.Installed;
    public string? Warning { get; }
    internal int KeywordsLoaded => _words?.Loaded ?? 0;
    internal string ModelId { get; }

    [DllImport("kernel32.dll")]
    private static extern uint GetACP();

    public SpeechDecoder(int threads, Action<Transcript> publish, SpeechOptions? options = null)
    {
        options ??= new SpeechOptions();
        var model = ModelCatalog.Resolve(options.ModelId);
        try { model.Verify(); }
        catch (Exception ex) when (!model.BuiltIn && ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            model = ModelCatalog.Default;
            model.Verify();
            Warning = "所选模型不可用，已临时切回内置中英模型";
        }
        ModelId = model.Id;
        // sherpa-onnx 1.12.39 marshals Windows paths and HotwordsBuf using LPStr.
        // Both shipped executables opt into UTF-8 in their manifest. A different
        // host (e.g. dotnet.exe) may not. Reject incompatible input before it
        // reaches the native decoder, which can fail fast on invalid paths.
        if (GetACP() != 65001 && (!Ascii.IsValid(model.Folder) || !Ascii.IsValid(options.Hotwords)
            || options.UseKeywords && !Ascii.IsValid(ModelCatalog.Kws.Folder)))
            throw new InvalidOperationException("当前启动方式不支持中文路径或热词。请直接打开 VoxFloat.exe。");
        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = 16000;
        config.FeatConfig.FeatureDim = 80;
        model.Configure(ref config);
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
        _recognizer = CreateRecognizer(config, options with { Hotwords = model.FilterHotwords(options.Hotwords) });
        try
        {
            _stream = _recognizer.CreateStream();
            if (options.Vocabulary != null) _words = new(options);
            Warning ??= _words?.Warning;
            _captions = new SpeechSegmenter(options, t => publish(t with { CaptureEpoch = _captureEpoch }), _words);
        }
        catch { _stream?.Dispose(); _recognizer.Dispose(); throw; }
    }

    private static OnlineRecognizer CreateRecognizer(OnlineRecognizerConfig config, SpeechOptions options)
    {
        if (!options.Accurate || options.Hotwords.Length == 0) return new OnlineRecognizer(config);
        config.HotwordsScore = 1.5f;
        config.HotwordsBuf = options.Hotwords;
        config.HotwordsBufSize = Encoding.UTF8.GetByteCount(options.Hotwords);
        return new OnlineRecognizer(config);
    }

    public void SetMaxSeconds(double seconds) => _captions.SetMaxSeconds(seconds);

    public void FeedCaptured(float[] samples, int epoch)
    {
        if (epoch != _captureEpoch)
        {
            // Enabling sharing mid-session must isolate even a cold-start backlog that
            // has produced no partial yet. Drain it locally, then start a fresh stream.
            Finish();
            _words?.Reset();
            var next = _recognizer.CreateStream();
            _stream.Dispose();
            _stream = next;
            _captureEpoch = epoch;
            _silentFrames = 0;
            _finished = false;
        }
        Feed(samples);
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
        _words?.Feed(samples);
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
            _words?.Advance();
            _captions.Update(result.Text ?? "", result.Tokens ?? [], result.Timestamps ?? [], endpoint);
            if (endpoint) _recognizer.Reset(_stream);
        }
    }

    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        _words?.Finish();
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
        _words?.Dispose();
        _stream.Dispose();
        _recognizer.Dispose();
    }
}
