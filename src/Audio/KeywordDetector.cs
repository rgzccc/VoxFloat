using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using SherpaOnnx;

namespace VoxFloat.Audio;

/// <summary>Local, streaming keyword spotting on the same 16 kHz mono samples as ASR.</summary>
internal sealed class KeywordDetector : IDisposable
{
    private const int SampleRate = 16000;
    private readonly Action<string, double, double> _onHit;
    private readonly Dictionary<string, string> _keys = new();
    private readonly Spotter? _spotter;
    private OnlineStream? _stream;
    private long _samples, _chunks;
    private bool _finished;

    public int Loaded => _keys.Count;

    public KeywordDetector(string directory, IEnumerable<(string Key, string Reading, bool Pinyin)> entries,
        Action<string, double, double> onHit)
    {
        _onHit = onHit;
        var buffer = Keywords(directory, entries);
        if (buffer.Length == 0) return;
        // The pinned managed binding marshals config strings as LPStr. Both VoxFloat
        // executables have a UTF-8 manifest, but dotnet.exe may use a legacy ACP.
        if (GetACP() != 65001 && (!Ascii.IsValid(directory) || !Ascii.IsValid(buffer)))
            throw new InvalidOperationException("当前启动方式不支持拼音检测，请直接打开 VoxFloat.exe。");

        var config = new KeywordSpotterConfig();
        config.FeatConfig.SampleRate = SampleRate;
        config.FeatConfig.FeatureDim = 80;
        string Network(string prefix) => Path.Combine(directory, ModelCatalog.Kws.NetworkFile(prefix));
        config.ModelConfig.Transducer.Encoder = Network("encoder");
        config.ModelConfig.Transducer.Decoder = Network("decoder");
        config.ModelConfig.Transducer.Joiner = Network("joiner");
        config.ModelConfig.Tokens = Path.Combine(directory, "tokens.txt");
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.NumThreads = 1;
        config.ModelConfig.Debug = 0;
        config.MaxActivePaths = 4;
        config.NumTrailingBlanks = 1;
        config.KeywordsScore = 1.5f;
        config.KeywordsThreshold = .25f;
        config.KeywordsBuf = buffer;
        config.KeywordsBufSize = Encoding.UTF8.GetByteCount(buffer);
        _spotter = SherpaOnnxCreateKeywordSpotter(ref config);
        if (_spotter.IsInvalid) throw new InvalidDataException("无法加载关键词检测模型。");
        try { Reset(); }
        catch { _spotter.Dispose(); throw; }
    }

    public void Reset()
    {
        if (_spotter is null) return;
        var handle = SherpaOnnxCreateKeywordStream(_spotter);
        if (handle == 0) throw new InvalidDataException("无法启动关键词检测。");
        _stream?.Dispose();
        _stream = new OnlineStream(handle);
        _samples = _chunks = 0;
        _finished = false;
    }

    public void Feed(float[] samples)
    {
        if (_stream is null || _finished || samples.Length == 0) return;
        _samples += samples.Length;
        _stream.AcceptWaveform(SampleRate, samples);
        Decode(_stream, _spotter!);
    }

    public void Finish()
    {
        if (_stream is null || _finished) return;
        _finished = true;
        _stream.AcceptWaveform(SampleRate, new float[SampleRate / 2]);
        _stream.InputFinished();
        Decode(_stream, _spotter!);
    }

    private void Decode(OnlineStream stream, Spotter spotter)
    {
        while (SherpaOnnxIsKeywordStreamReady(spotter, stream.Handle) != 0)
        {
            SherpaOnnxDecodeKeywordStream(spotter, stream.Handle);
            _chunks++;
            nint result = SherpaOnnxGetKeywordResult(spotter, stream.Handle);
            if (result == 0) continue;
            try
            {
                var hit = Marshal.PtrToStructure<NativeResult>(result);
                if (hit.Count <= 0 || hit.Timestamps == 0) continue;
                SherpaOnnxResetKeywordStream(spotter, stream.Handle);
                if (!_keys.TryGetValue(Marshal.PtrToStringUTF8(hit.Keyword) ?? "", out var key)) continue;

                // The chunk-8 encoder advances 16 feature frames (4 x 40 ms) per decode.
                // sherpa 1.12.39 zeroes token offsets on every hit and also on long
                // silence. Anchor the trigger frame (two blanks after the last phone)
                // to our continuous chunk clock, including when given a whole WAV.
                float At(int i) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(hit.Timestamps, 4 * i));
                long first = (long)Math.Round(At(0) / .04);
                long last = (long)Math.Round(At(hit.Count - 1) / .04);
                long offset = (_chunks - 1 - (last + 2) / 4) * 4;
                double start = Math.Max(0, (offset + first) * .04);
                double end = Math.Min(_samples / (double)SampleRate, (offset + last + 3) * .04);
                if (start < end) _onHit(key, start, end);
            }
            finally { SherpaOnnxDestroyKeywordResult(result); }
        }
        GC.KeepAlive(stream);
    }

    public void Dispose()
    {
        _stream?.Dispose();
        _stream = null;
        _spotter?.Dispose();
    }

    // The managed KeywordResult in 1.12.39 exposes only Keyword. Bind the
    // corresponding C API to retain per-token times without accessing private fields.
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeResult
    {
        public nint Keyword, Tokens, TokenArray;
        public int Count;
        public nint Timestamps;
        public float StartTime;
        public nint Json;
    }

    private sealed class Spotter() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() { SherpaOnnxDestroyKeywordSpotter(handle); return true; }
    }

    private const string Lib = "sherpa-onnx-c-api";
    [DllImport("kernel32.dll")] private static extern uint GetACP();
    [DllImport(Lib)] private static extern Spotter SherpaOnnxCreateKeywordSpotter(ref KeywordSpotterConfig config);
    [DllImport(Lib)] private static extern void SherpaOnnxDestroyKeywordSpotter(nint spotter);
    [DllImport(Lib)] private static extern nint SherpaOnnxCreateKeywordStream(Spotter spotter);
    [DllImport(Lib)] private static extern int SherpaOnnxIsKeywordStreamReady(Spotter spotter, nint stream);
    [DllImport(Lib)] private static extern void SherpaOnnxDecodeKeywordStream(Spotter spotter, nint stream);
    [DllImport(Lib)] private static extern void SherpaOnnxResetKeywordStream(Spotter spotter, nint stream);
    [DllImport(Lib)] private static extern nint SherpaOnnxGetKeywordResult(Spotter spotter, nint stream);
    [DllImport(Lib)] private static extern void SherpaOnnxDestroyKeywordResult(nint result);

    internal static string[] SplitPinyin(string text) =>
        Regex.Split(text, @"[\s'’\-]+|(?<=[0-5])(?=\p{L})").Where(s => s.Length > 0).ToArray();

    internal static (string Body, int Tone) ReadSyllable(string raw)
    {
        if (raw.Length is 0 or > 16 || raw.Any(char.IsSurrogate)) return ("", -1);
        string spelling = raw.ToLowerInvariant().Replace("u:", "v").Normalize(NormalizationForm.FormD);
        var letters = new StringBuilder();
        int tone = 0;
        for (int i = 0; i < spelling.Length; ++i)
        {
            char c = spelling[i];
            if (char.IsAsciiLetterLower(c)) { letters.Append(c); continue; }
            if (letters.Length == 0) return ("", -1);
            if (c == '\u0308' && letters[^1] == 'u') { letters[^1] = 'v'; continue; }
            if (c == '\u0302' && letters[^1] == 'e') continue;
            if (tone != 0) return ("", -1);
            if (c is >= '0' and <= '5' && i == spelling.Length - 1) tone = c == '0' ? 5 : c - '0';
            else
            {
                tone = "\u0304\u0301\u030c\u0300".IndexOf(c) + 1;
                if (tone == 0 || !"aeiouvnm".Contains(letters[^1])) return ("", -1);
            }
        }
        if (letters.Length > 1 && "jqxy".Contains(letters[0]) && letters[1] == 'v') letters[1] = 'u';
        return (letters.ToString(), tone);
    }

    // Reuse the embedded Mandarin inventory. Frequencies only rank combinations
    // of unspecified tones on long phrases. A supplied tone always wins.
    private static readonly Lazy<Dictionary<string, int[]>> Syllables = new(() =>
    {
        using var source = typeof(KeywordDetector).Assembly.GetManifestResourceStream("VoxFloat.Readings.txt")!;
        using var reader = new StreamReader(source);
        var table = new Dictionary<string, int[]>();
        while (reader.ReadLine() is { Length: > 1 } row)
            foreach (string reading in row[1..].Split(','))
            {
                var (body, tone) = ReadSyllable(reading);
                if (tone < 0) continue;
                if (!table.TryGetValue(body, out var counts)) table.Add(body, counts = new int[6]);
                counts[tone == 0 ? 5 : tone]++;
            }
        return table;
    });

    public static bool IsPinyin(string input)
    {
        var parts = SplitPinyin(input);
        return parts.Length >= 2 && parts.All(p => Syllables.Value.ContainsKey(ReadSyllable(p).Body));
    }

    private static IEnumerable<string> Mandarin(string input, HashSet<string> tokens,
        ILookup<string, (string Token, int Tone)> finals, int budget)
    {
        var parts = SplitPinyin(input);
        if (parts.Length < 2) return [];
        var paths = new List<(string Phones, double Weight)> { ("", 0) };
        foreach (var part in parts)
        {
            var (body, tone) = ReadSyllable(part);
            if (!Syllables.Value.TryGetValue(body, out var counts)) return [];
            int initial = "aeo".Contains(body[0]) || body is "m" or "n" or "hm" ? 0 :
                body.Length > 1 && body[1] == 'h' ? 2 : 1;
            string prefix = initial == 0 ? "" : body[..initial] + " ";
            if (initial != 0 && !tokens.Contains(body[..initial])) return [];
            string final = body[initial..];
            var options = new List<(string Phones, double Weight)>();
            foreach (var (token, mark) in finals[final])
                if (tone == 0 || mark == tone)
                    options.Add((prefix + token, Math.Log(counts[mark] + 1)));
            if (options.Count == 0) return [];
            paths = (from path in paths
                     from option in options
                     orderby path.Weight + option.Weight descending
                     select ((path.Phones + " " + option.Phones).TrimStart(), path.Weight + option.Weight))
                .Take(budget).ToList();
        }
        return paths.Select(p => p.Phones);
    }

    private static Dictionary<string, string> EnglishPhones(string file, HashSet<string> words)
    {
        var phones = new Dictionary<string, string>();
        if (words.Count == 0) return phones;
        var wanted = words.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var line in File.ReadLines(file))
        {
            int n = line.IndexOf(' ');
            if (n <= 0 || !wanted.Remove(line.AsSpan(0, n))) continue;
            phones.Add(line[..n], line[(n + 1)..]);
            if (words.Count == 0) break;
        }
        return phones;
    }

    private static string[] Words(string text) =>
        text.ToUpperInvariant().Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);

    private static IEnumerable<string> Alternatives(string text, bool pinyin)
    {
        foreach (var reading in text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            yield return reading;
            // Many product names are absent from en.phone but their components
            // have pronunciations, e.g. VoxFloat -> VOX FLOAT.
            if (pinyin) continue;
            string split = Regex.Replace(reading, "(?<=[a-z])(?=[A-Z])", " ");
            if (split != reading) yield return split;
        }
    }

    private static IEnumerable<string> English(string reading, Dictionary<string, string> dictionary, HashSet<string> tokens)
    {
        var phones = new List<string>();
        foreach (string word in Words(reading))
        {
            if (!dictionary.TryGetValue(word, out var pronunciation)) yield break;
            phones.AddRange(pronunciation.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        if (phones.Count >= 3 && phones.All(tokens.Contains)) yield return string.Join(' ', phones);
    }

    // Repeated variants for one key are fine. A shared sequence cannot distinguish
    // words, so keep any other paths but never assign that one by insertion order.
    internal static IEnumerable<(string Phones, string Key)> UniquePaths(IEnumerable<(string Key, string Phones)> variants)
    {
        var paths = new Dictionary<string, string?>();
        foreach (var (key, phones) in variants)
            if (!paths.TryAdd(phones, key) && paths[phones] != key) paths[phones] = null;
        foreach (var (phones, key) in paths)
            if (key != null) yield return (phones, key);
    }

    private string Keywords(string directory, IEnumerable<(string Key, string Reading, bool Pinyin)> entries)
    {
        var readings = entries.SelectMany(e => Alternatives(e.Reading, e.Pinyin)
            .Select(r => (e.Key, Reading: r, e.Pinyin))).ToArray();
        if (readings.Length == 0) return "";
        var tokens = File.ReadLines(Path.Combine(directory, "tokens.txt"))
            .Select(line => line.Split(' ')[0]).Where(t => t.Length > 0).ToHashSet();
        var finals = tokens.Where(t => char.IsLower(t[0]))
            .Select(t => (Token: t, Sound: ReadSyllable(t)))
            .ToLookup(t => t.Sound.Body, t => (t.Token, t.Sound.Tone == 0 ? 5 : t.Sound.Tone));
        // Bound the graph without allowing a long untoned phrase to crowd out
        // later readings. All 25 tone pairs fit for the 64 active reading limit.
        int budget = Math.Clamp(2048 / Math.Max(1, readings.Count(r => r.Pinyin)), 1, 128);
        var words = readings.Where(e => !e.Pinyin).SelectMany(e => Words(e.Reading)).ToHashSet();
        var english = EnglishPhones(Path.Combine(directory, "en.phone"), words);
        var paths = readings.SelectMany(r =>
            (r.Pinyin ? Mandarin(r.Reading, tokens, finals, budget) : English(r.Reading, english, tokens))
            .Select(phones => (r.Key, phones)));

        var lines = new StringBuilder();
        var aliases = new Dictionary<string, string>();
        foreach (var (phones, key) in UniquePaths(paths))
        {
            // Never let user text become native @label, :score or #threshold syntax.
            if (!aliases.TryGetValue(key, out var alias))
            {
                alias = $"k{aliases.Count}";
                aliases.Add(key, alias);
                _keys.Add(alias, key);
            }
            // Very short phone sequences are much easier to match by accident.
            lines.Append(phones).Append(phones.Count(c => c == ' ') < 3 ? " #0.40 @" : " #0.25 @")
                .Append(alias).Append('\n');
        }
        return lines.ToString();
    }
}
