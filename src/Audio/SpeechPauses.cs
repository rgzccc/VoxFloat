namespace VoxFloat.Audio;

/// <summary>Detect short gaps between recognized tokens, even with pitch analysis disabled.</summary>
internal sealed class SpeechPauses
{
    private const int Frame = 320; // 20 ms at 16 kHz
    private readonly Queue<(int Start, int End)> _gaps = new();
    private int _count, _frames, _lastActive;
    private double _power, _reference;

    public void Observe(float[] samples)
    {
        foreach (float sample in samples)
        {
            _power += sample * sample;
            if (++_count < Frame) continue;
            ++_frames;
            // Compare with recent speech, allowing the reference to decay after a loud syllable.
            _reference = Math.Max(_power, _reference * .96);
            if (_power > Math.Max(Frame * 1e-7, _reference * .008))
            {
                if (_lastActive > 0 && _frames - _lastActive > 6)
                    _gaps.Enqueue((_lastActive, _frames - 1));
                _lastActive = _frames;
            }
            while (_gaps.TryPeek(out var gap) && gap.End < _frames - 200) _gaps.Dequeue();
            _power = _count = 0;
        }
    }

    public double Between(double left, double right)
    {
        // A slow syllable can produce a large timestamp gap with no actual pause.
        // Allow a small offset between token onset and the first audible frame.
        double longest = 0;
        foreach (var gap in _gaps)
        {
            double center = (gap.Start + gap.End) * .01;
            if (center > left && center <= right && gap.End * .02 <= right + .12)
                longest = Math.Max(longest, (gap.End - gap.Start) * .02);
        }
        return longest;
    }

    public void Reset()
    {
        _count = _frames = _lastActive = 0;
        _power = _reference = 0;
        _gaps.Clear();
    }
}
