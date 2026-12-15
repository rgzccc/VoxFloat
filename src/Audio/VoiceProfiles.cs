using NAudio.Dsp;
using System.Security.Cryptography;

namespace VoxFloat.Audio;

internal sealed record VoiceMatch(string Text, double Start, double End, double Score);

/// <summary>Local query-by-example matching on mono 16 kHz input. Templates
/// contain quantized spectral features only. Keep them out of shared packs.</summary>
internal sealed class VoiceProfiles
{
    public const int MaxWords = 32, MaxTemplates = 5;
    private const int Rate = 16000, Window = 512, Hop = 320, Bands = 20;
    private const int MinFrames = 10, MaxFrames = 149, MaxGap = 23, Header = 4, Checksum = 8;
    private const double Step = (double)Hop / Rate;
    private const float Floor = 5e-7f;
    private readonly record struct Frame(float[] Shape, bool Active);

    private sealed class Spectrum
    {
        private static readonly float[] Hann = Enumerable.Range(0, Window)
            .Select(i => (float)(.5 - .5 * Math.Cos(2 * Math.PI * i / (Window - 1)))).ToArray();
        // Fractional indices of triangular Mel filters spanning 80–7200 Hz.
        private static readonly double[] Mel = Enumerable.Range(0, Window / 2)
            .Select(i => (Bands + 1) * Math.Log((i * (double)Rate / Window + 700) / 780) /
                         Math.Log(7900d / 780) - 1).ToArray();
        private readonly Complex[] _bins = new Complex[Window];

        public Frame Extract(ReadOnlySpan<float> audio, float[] dst, out float power)
        {
            power = 0;
            for (int i = 1; i < Window; ++i) power += audio[i] * audio[i];
            power /= Window;
            Array.Clear(dst);
            if (power < Floor || !float.IsFinite(power)) return new(dst, false);
            _bins[0] = default;
            for (int i = 1; i < Window; ++i)
                _bins[i] = new Complex { X = (audio[i] - .96f * audio[i - 1]) * Hann[i] };
            FastFourierTransform.FFT(true, 9, _bins);
            for (int i = 1; i < Mel.Length; ++i)
            {
                int k = (int)Math.Floor(Mel[i]);
                float mix = (float)(Mel[i] - k);
                var b = _bins[i];
                float energy = b.X * b.X + b.Y * b.Y;
                if ((uint)k < Bands) dst[k] += energy * (1 - mix);
                if ((uint)(k + 1) < Bands) dst[k + 1] += energy * mix;
            }

            // Remove gain and cap the influence of the microphone's noise floor.
            float min = Math.Max(dst.Max() * .0001f, 1e-20f), mean = 0, norm = 0;
            for (int i = 0; i < Bands; ++i) mean += dst[i] = MathF.Log(Math.Max(dst[i], min));
            mean /= Bands;
            for (int i = 0; i < Bands; ++i)
            {
                dst[i] -= mean;
                norm += dst[i] * dst[i];
            }
            if (norm < 1e-6f || !float.IsFinite(norm))
            {
                Array.Clear(dst);
                return new(dst, false);
            }
            float scale = 1 / MathF.Sqrt(norm);
            for (int i = 0; i < Bands; ++i) dst[i] *= scale;
            return new(dst, true);
        }
    }

    public static string Enroll(float[] samples)
    {
        if (samples.Length < Window + (MinFrames - 1) * Hop || samples.Length > 6 * Rate)
            throw new InvalidDataException("请靠近麦克风，清楚地读一次词语，录音不要超过 6 秒。");
        if (samples.Any(x => !float.IsFinite(x) || Math.Abs(x) > 1.5f) || samples.Count(x => Math.Abs(x) >= .998f) > samples.Length / 25)
            throw new InvalidDataException("录音失真，请调低输入音量后重试。");

        var spectrum = new Spectrum();
        int count = (samples.Length - Window) / Hop + 1;
        var frames = new Frame[count];
        var power = new float[count];
        for (int i = 0; i < count; ++i)
            frames[i] = spectrum.Extract(samples.AsSpan(i * Hop, Window), new float[Bands], out power[i]);

        float peak = power.Max(), background = power.Order().ElementAt(count / 10);
        float gate = Math.Max(1e-6f, Math.Clamp(background * 4, peak * .001f, peak * .012f));
        int start = Array.FindIndex(power, p => p >= gate);
        int length = Array.FindLastIndex(power, p => p >= gate) - start + 1;
        if (start < 0 || length < MinFrames) throw new InvalidDataException("没有听清，请提高音量并读完整个词。");
        if (length > MaxFrames) throw new InvalidDataException("发音超过 3 秒，请只读一遍目标词。");

        int voiced = 0, quiet = 0;
        var mean = new float[Bands];
        var data = new byte[Header + length * Bands + Checksum];
        data[0] = (byte)'V'; data[1] = (byte)'F'; data[2] = 1; data[3] = (byte)length;
        for (int i = 0; i < length; ++i)
        {
            var f = frames[start + i];
            bool active = f.Active && power[start + i] >= gate;
            if (active) { ++voiced; quiet = 0; }
            else if (++quiet >= MaxGap) throw new InvalidDataException("中间停顿过长，请连贯地读一次。");
            for (int j = 0; j < Bands; ++j)
            {
                if (active) mean[j] += f.Shape[j];
                data[Header + i * Bands + j] = active ? (byte)(128 + (int)MathF.Round(f.Shape[j] * 127)) : (byte)128;
            }
        }
        // Steady hum, constant vowels and stationary noise are unreliable anchors.
        if (voiced < MinFrames || mean.Sum(x => x * x) > .90f * voiced * voiced)
            throw new InvalidDataException("发音变化太少或背景音太强，请换到安静环境再试。");
        Hash(data).CopyTo(data.AsSpan(data.Length - Checksum));
        return Convert.ToBase64String(data);
    }

    private static ReadOnlySpan<byte> Hash(byte[] data) =>
        SHA256.HashData(data.AsSpan(0, data.Length - Checksum)).AsSpan(0, Checksum);

    private static Frame[]? Decode(string? template)
    {
        if (string.IsNullOrEmpty(template) || template.Length > 4096) return null;
        byte[] data;
        try { data = Convert.FromBase64String(template); }
        catch (FormatException) { return null; }
        if (data.Length < Header + Checksum || data[0] != 'V' || data[1] != 'F' || data[2] != 1 ||
            data[3] is < MinFrames or > MaxFrames || data.Length != Header + data[3] * Bands + Checksum ||
            !Hash(data).SequenceEqual(data.AsSpan(data.Length - Checksum))) return null;
        var frames = new Frame[data[3]];
        for (int i = 0; i < frames.Length; ++i)
        {
            var values = new float[Bands];
            float norm = 0;
            for (int j = 0; j < Bands; ++j)
            {
                float x = (data[Header + i * Bands + j] - 128) / 127f;
                values[j] = x;
                norm += x * x;
            }
            if (norm != 0 && Math.Abs(norm - 1) > .05f) return null;
            if (norm != 0)
            {
                float scale = 1 / MathF.Sqrt(norm);
                for (int j = 0; j < Bands; ++j) values[j] *= scale;
            }
            frames[i] = new(values, norm != 0);
        }
        return frames;
    }

    public static bool IsValid(string? template) => Decode(template) != null;

    // Compare the entire pair, not merely the best substring of a longer sample.
    public static double Compare(string a, string b)
    {
        if (Decode(a) is not { } x || Decode(b) is not { } y) return 0;
        var path = new Alignment("", x);
        path.Reset();
        for (int i = 0; i < y.Length; ++i) path.Push(y[i], y[Math.Max(0, i - 3)], i, false);
        return path.Score;
    }

    // Online subsequence DTW. Limit local slope to [1/2, 2] and penalize
    // repeated/skipped frames so a single vowel cannot explain a whole word.
    private sealed class Alignment(string text, Frame[] pattern)
    {
        private readonly record struct Cell(float Cost, int Start);
        private Cell[] _older = new Cell[pattern.Length + 1], _last = new Cell[pattern.Length + 1],
                       _next = new Cell[pattern.Length + 1];
        private readonly float[] _distances = new float[pattern.Length + 1];
        public string Text => text;
        public int Start => _last[^1].Start;
        public double Score => Math.Clamp(1 - _last[^1].Cost / pattern.Length, 0, 1);
        public double Threshold => pattern.Length < 20 ? .87 : pattern.Length < 35 ? .83 : .80;

        public void Reset()
        {
            Array.Fill(_older, new Cell(float.PositiveInfinity, 0));
            Array.Fill(_last, new Cell(float.PositiveInfinity, 0));
        }

        public void Push(Frame input, Frame past, int index, bool continuous)
        {
            _last[0] = continuous || index == 0 ? new(0, index) : new(float.PositiveInfinity, 0);
            float previous = 0;
            for (int j = 1; j <= pattern.Length; ++j)
            {
                float d = Distance(pattern[j - 1], pattern[Math.Max(0, j - 4)], input, past);
                var best = new Cell(_last[j - 1].Cost + d, _last[j - 1].Start);
                if (j > 1)
                {
                    float fast = _last[j - 2].Cost + previous + d + .05f;
                    if (fast < best.Cost) best = new(fast, _last[j - 2].Start);
                }
                float slow = _older[j - 1].Cost + (d + _distances[j]) * .5f + .05f;
                if (slow < best.Cost) best = new(slow, _older[j - 1].Start);
                previous = _distances[j] = d;
                _next[j] = best;
            }
            (_older, _last, _next) = (_last, _next, _older);
        }

        private static float Distance(Frame a, Frame beforeA, Frame b, Frame beforeB)
        {
            if (!a.Active) return b.Active ? .4f : 0;
            if (!b.Active) return .9f;
            float dot = 0, change = 0;
            for (int i = 0; i < Bands; ++i)
            {
                dot += a.Shape[i] * b.Shape[i];
                float delta = (a.Shape[i] - beforeA.Shape[i]) - (b.Shape[i] - beforeB.Shape[i]);
                change += delta * delta;
            }
            // Include 60 ms spectral change to distinguish similar syllables.
            return .8f * Math.Max(0, 1 - dot) + .2f * Math.Min(1, .5f * change);
        }

        public bool ValidDuration(int frame) => frame - Start + 1 >= .65 * pattern.Length &&
                                                frame - Start + 1 <= 1.60 * pattern.Length;
    }

    private readonly List<Alignment> _paths = [];
    private readonly Spectrum _spectrum = new();
    private readonly float[] _audio = new float[Window];
    private readonly Frame[] _past = new Frame[3];
    private float[] _current = new float[Bands];
    private int _filled, _frame, _silent, _lastEnd = -1;
    private VoiceMatch? _best, _runnerUp;

    public VoiceProfiles(IEnumerable<(string Text, string Template)> entries)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (text, template) in entries)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            int count = counts.GetValueOrDefault(text);
            if (count >= MaxTemplates || count == 0 && counts.Count >= MaxWords ||
                Decode(template) is not { } pattern) continue;
            _paths.Add(new(text, pattern));
            counts[text] = count + 1;
        }
        for (int i = 0; i < _past.Length; ++i) _past[i] = new(new float[Bands], false);
        Reset();
    }

    public void Reset()
    {
        _best = _runnerUp = null;
        _filled = _frame = _silent = 0;
        _lastEnd = -1;
        if (_paths.Count == 0) return;
        Array.Clear(_audio);
        Array.Clear(_current);
        for (int i = 0; i < _past.Length; ++i)
        {
            Array.Clear(_past[i].Shape);
            _past[i] = new(_past[i].Shape, false);
        }
        foreach (var path in _paths) path.Reset();
    }

    // Called with capture-sized chunks. Timestamps are seconds since the last Reset.
    public VoiceMatch? Feed(float[] samples)
    {
        if (_paths.Count == 0) return null;
        VoiceMatch? result = null;
        var rest = samples.AsSpan();
        while (!rest.IsEmpty)
        {
            int n = Math.Min(rest.Length, Window - _filled);
            rest[..n].CopyTo(_audio.AsSpan(_filled));
            rest = rest[n..];
            _filled += n;
            if (_filled != Window) continue;
            var frame = _spectrum.Extract(_audio, _current, out _);
            var hit = Observe(frame);
            if (hit != null && (result == null || hit.Score > result.Score)) result = hit;
            Array.Copy(_audio, Hop, _audio, 0, Window - Hop);
            _filled -= Hop;
            ++_frame;
        }
        return result;
    }

    private VoiceMatch? Observe(Frame feature)
    {
        if (feature.Active) _silent = 0;
        else ++_silent;
        int slot = _frame % _past.Length;
        if (_silent == MaxGap)
            foreach (var path in _paths) path.Reset();
        if (_silent < MaxGap)
        {
            foreach (var path in _paths)
            {
                path.Push(feature, _past[slot], _frame, true);
                if (!feature.Active || path.Start <= _lastEnd || path.Score < path.Threshold ||
                    !path.ValidDuration(_frame)) continue;
                var hit = new VoiceMatch(path.Text, path.Start * Step, _frame * Step + (double)Window / Rate, path.Score);
                if (_best == null || hit.Score > _best.Score)
                {
                    if (_best != null && _best.Text != hit.Text) _runnerUp = _best;
                    _best = hit;
                }
                else if (_best.Text != hit.Text && (_runnerUp == null || hit.Score > _runnerUp.Score))
                    _runnerUp = hit;
            }
        }
        _current = _past[slot].Shape;
        _past[slot] = feature;
        // Wait for the local maximum instead of firing as soon as the last vowel starts.
        return _best != null && (_silent >= 3 || _frame * Step + (double)Window / Rate - _best.End >= .10)
            ? Finish() : null;
    }

    public VoiceMatch? Finish()
    {
        var best = _best;
        if (best == null) return null;
        _lastEnd = (int)Math.Round((best.End - (double)Window / Rate) / Step);
        bool ambiguous = _runnerUp != null && _runnerUp.Score > best.Score - .035;
        _best = _runnerUp = null;
        return ambiguous ? null : best;
    }
}
