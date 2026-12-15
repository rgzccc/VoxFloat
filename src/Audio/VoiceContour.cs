namespace VoxFloat.Audio;

internal readonly record struct Inflection(double Sustained, double Semitones, double GainDb, bool SingleRun);

/// <summary>
/// Lightweight prosody estimate for the current caption. Keep a 40 ms analysis window
/// and only pitch / relative energy samples from the most recent speech.
/// </summary>
internal sealed class VoiceContour
{
    private const int Rate = 8000;
    private const int Window = 320;
    private const int Hop = 160;
    private readonly float[] _samples = new float[Window];
    private readonly List<Frame> _frames = [];
    private readonly record struct Frame(double Seconds, double Db, double Pitch);
    private int _count, _clock;
    private float _pair;
    public bool HasVoicing => _frames.Count > 0;

    public void Reset()
    {
        _count = _clock = 0;
        _frames.Clear();
    }

    public void Observe(float[] samples)
    {
        foreach (float sample in samples)
        {
            if ((_clock++ & 1) == 0)
            {
                _pair = sample;
                continue;
            }
            _samples[_count++] = .5f * (sample + _pair);
            if (_count != Window) continue;
            Extract(_clock / 16000.0);
            Array.Copy(_samples, Hop, _samples, 0, Window - Hop);
            _count -= Hop;
        }
    }

    private void Extract(double time)
    {
        double mean = 0;
        foreach (float s in _samples) mean += s;
        mean /= Window;
        Span<float> x = stackalloc float[Window];
        double power = 0;
        for (int i = 0; i < Window; i++)
        {
            x[i] = (float)(_samples[i] - mean);
            power += x[i] * x[i];
        }
        // Ignore sustained digital silence and very low-level noise.
        if (power < Window * 1e-6) return;
        const int minLag = 19, maxLag = 110;
        Span<double> scores = stackalloc double[maxLag + 2];
        double best = 0;
        for (int lag = minLag - 1; lag <= maxLag + 1; lag++)
        {
            double dot = 0, energy = 0;
            for (int i = lag; i < Window; i++)
            {
                float a = x[i], b = x[i - lag];
                dot += a * b;
                energy += a * a + b * b;
            }
            scores[lag] = 2 * dot / Math.Max(energy, 1e-9);
            best = Math.Max(best, scores[lag]);
        }
        // Choose the first sufficiently periodic local maximum to avoid octave errors.
        for (int lag = minLag; lag <= maxLag; lag++)
        {
            if (scores[lag] < Math.Max(.62, .91 * best) ||
                scores[lag] < scores[lag - 1] || scores[lag] < scores[lag + 1]) continue;
            _frames.Add(new(time, 10 * Math.Log10(power / Window), (double)Rate / lag));
            if (_frames.Count > 1000) _frames.RemoveRange(0, 100);
            break;
        }
    }

    public Inflection Summary(double start, double endTime = double.PositiveInfinity)
    {
        var active = _frames.Where(f => f.Seconds >= start && f.Seconds < endTime).ToArray();
        if (active.Length < 8) return default;
        double floor = active.Max(f => f.Db) - 25;
        var voiced = active.Where(f => f.Db >= floor).ToArray();
        if (voiced.Length < 8) return default;

        int first = voiced.Length - 1;
        while (first > 0 && voiced[first].Seconds - voiced[first - 1].Seconds <= .085) first--;
        double duration = voiced[^1].Seconds - voiced[first].Seconds + .04;
        double end = voiced[^1].Seconds;
        var tail = voiced.Where(f => f.Seconds >= end - .14).ToArray();
        var lead = voiced.Where(f => f.Seconds >= end - .90 && f.Seconds < end - .14).ToArray();
        if (tail.Length < 4 || lead.Length < 5) return new(duration, 0, 0, first == 0);

        static double Median(IEnumerable<double> values)
        {
            var ordered = values.Order().ToArray();
            return ordered[ordered.Length / 2];
        }

        double ratio = Median(tail.Select(f => f.Pitch)) / Median(lead.Select(f => f.Pitch));
        double gain = Median(tail.Select(f => f.Db)) - Median(lead.Select(f => f.Db));
        return new(duration, 12 * Math.Log2(ratio), gain, first == 0);
    }
}
