namespace VoxFloat.Audio;

/// <summary>One 16 kHz mono writer, with non-consuming reads for the preview and desktop.</summary>
internal sealed class SpeechLevel
{
    private const int Frame = 320; // 20 ms, independent of capture packet size
    private readonly double[] _history = new double[28]; // 560 ms of levels, no audio
    private int _count, _cursor;
    private double _sum, _squares, _older, _last, _value, _recent;

    public double Value => Volatile.Read(ref _value);
    public double Recent => Volatile.Read(ref _recent);

    public void Reset()
    {
        _count = _cursor = 0;
        _sum = _squares = _older = _last = 0;
        Array.Clear(_history);
        Volatile.Write(ref _value, 0);
        Volatile.Write(ref _recent, 0);
    }

    public void Observe(float[] samples)
    {
        foreach (float sample in samples)
        {
            double x = float.IsFinite(sample) ? Math.Clamp(sample, -1f, 1f) : 0;
            _sum += x;
            _squares += x * x;
            if (++_count < Frame) continue;
            double mean = _sum / Frame;
            Update(_squares / Frame - mean * mean);
            _sum = _squares = _count = 0;
        }
    }

    private void Update(double power)
    {
        // Map DC-free RMS from -48 to -6 dBFS. Ease out of the noise floor.
        double x = power <= 0 ? 0 : Math.Clamp((10 * Math.Log10(power) + 48) / 42, 0, 1);
        double level = x * x * (3 - 2 * x);

        // A three-frame median rejects isolated clicks. Follow accents quickly
        // and coast across the shorter dips between syllables.
        double target = Math.Clamp(level, Math.Min(_older, _last), Math.Max(_older, _last));
        _older = _last;
        _last = level;
        double next = _value + (target - _value) * (target > _value ? .50 : .18);
        if (next < .004) next = 0;

        // A newly decoded word can still use the accent that produced it.
        // Exclude the release tail so it cannot extend the lookback indefinitely.
        _history[_cursor] = Math.Min(target, next);
        _cursor = (_cursor + 1) % _history.Length;
        double peak = next;
        foreach (double value in _history) peak = Math.Max(peak, value);
        Volatile.Write(ref _value, next);
        Volatile.Write(ref _recent, peak);
    }
}
