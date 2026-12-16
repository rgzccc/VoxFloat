namespace VoxFloat.Captions;

/// <summary>One response per utterance. A confirmed line releases independently of the next speaker input.</summary>
internal sealed class VolumeMotion
{
    private double _input, _speed, _accent, _impact;
    private double _last = double.NaN;
    private double _demo = double.NegativeInfinity, _accentAt = double.NegativeInfinity, _waveAt = double.NegativeInfinity;

    public double Level { get; private set; }
    public bool Moving { get; private set; }
    public bool Demo => double.IsFinite(_demo);

    public bool Listen(double value)
    {
        if (Demo || value == _input || value != 0 && Math.Abs(value - _input) < .012) return false;
        _input = value;
        Moving = true;
        return true;
    }

    // Bridge the gap between the sound and the first partial transcript.
    public void Start(double now, double recent)
    {
        _accent = recent;
        _accentAt = now;
        _last = now;
        Moving = recent > 0;
    }

    public void Play(double now)
    {
        _demo = _last = now;
        Moving = true;
    }

    private static double Sample(double t) => t switch
    {
        < .14 => .08, < .32 => .38, < .54 => .08,
        < .78 => 1, < 1.06 => .12, < 1.21 => .53,
        < 1.44 => .16, < 1.72 => .89, < 1.88 => .38, _ => 0
    };

    public void Advance(double now, bool live, bool leaving)
    {
        if (!live) _input = 0;
        if (leaving || now - _demo > 1.9) _demo = double.NegativeInfinity;
        double target = Demo ? Sample(now - _demo) : _input;
        bool accent = !leaving && _accent > 0 && now - _accentAt < .16;
        if (accent) target = Math.Max(target, _accent);

        // Use the analytic damped spring solution so the 30 Hz saver mode
        // retains the same attack and rebound as the 60 Hz preview.
        double dt = double.IsNaN(_last) ? 0 : Math.Clamp(now - _last, 0, .06);
        _last = now;
        double delta = Level - target;
        if (-delta > .20 && now - _waveAt >= .36)
        {
            _impact = Math.Min(1, -delta * 1.6);
            _waveAt = now;
        }
        double damping = delta < 0 ? 21 : 14, frequency = delta < 0 ? 19 : 6;
        double decay = Math.Exp(-damping * dt);
        double c = Math.Cos(frequency * dt), s = Math.Sin(frequency * dt) / frequency;
        double v = _speed + damping * delta;
        Level = Math.Clamp(target + decay * (delta * c + v * s), 0, 1);
        _speed = decay * (_speed * c - (damping * v + frequency * frequency * delta) * s);
        if (Level is 0 or 1) _speed = 0;
        if (Math.Abs(Level - target) < .002 && Math.Abs(_speed) < .035)
        {
            Level = target;
            _speed = 0;
        }
        Moving = Demo || accent || now - _waveAt < .36 || Level != target || _speed != 0;
    }

    // A brief travelling lift makes stressed syllables legible even on full-width lines.
    public double Lift(double now, double fraction)
    {
        double age = (now - _waveAt - Math.Clamp(fraction, 0, 1) * .11) / .25;
        if (age is <= 0 or >= 1) return 0;
        double sine = Math.Sin(age * Math.PI);
        return _impact * sine * sine;
    }

    // Scale the painted caption, never the measurements used for wrapping or row retirement.
    internal static Matrix Fit(Rect bounds, Size viewport, double baseline, double growth, double topLimit)
    {
        double radius = Math.Max(Math.Abs(bounds.Left), Math.Abs(bounds.Right));
        double fit = Math.Min((viewport.Width * .5 - 1) / radius, (viewport.Height - topLimit - 1) / bounds.Height);
        double scale = Math.Clamp(fit, 1, 1 + growth);
        if (scale <= 1) return Matrix.Identity;
        double center = (bounds.Top + bounds.Bottom) / 2;
        double min = topLimit - baseline - bounds.Top * scale;
        double max = viewport.Height - 1 - baseline - bounds.Bottom * scale;
        double y = Math.Clamp(center * (1 - scale), min, Math.Max(min, max));
        return new Matrix(scale, 0, 0, scale, 0, y);
    }
}
