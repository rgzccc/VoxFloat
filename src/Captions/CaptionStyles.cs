using System.Numerics;
using Vector = System.Windows.Vector;

namespace VoxFloat.Captions;

/// <summary>One extension point for timing, depth, glyph motion and pointer response.
/// Parsing and line breaking are shared by every style.</summary>
internal abstract class CaptionStyle
{
    internal static readonly CaptionStyle Classic = new ClassicStyle();
    internal static readonly CaptionStyle Floating = new FloatingStyle();
    private static readonly Dictionary<string, CaptionStyle> Styles =
        new CaptionStyle[] { Classic, Floating, new PulseStyle(), new BubbleStyle(), new ComicStyle() }
            .ToDictionary(style => style.Id, StringComparer.Ordinal);
    internal static bool IsKnown(string? id) => id != null && Styles.ContainsKey(id);
    internal static CaptionStyle From(Preferences p) =>
        p.StyleId != null && Styles.TryGetValue(p.StyleId, out var style) ? style : Floating;

    internal abstract string Id { get; }
    internal virtual bool SupportsPointer => false;
    internal virtual bool InterpolatesLayout => Entrance > 0;
    internal virtual bool HasDepth => false;
    internal virtual double Entrance => 0;
    internal abstract double Lifetime(FallSettings motion);
    internal abstract GlyphPose Pose(Letter letter, Phrase phrase, Point origin, double size, double now);
    internal virtual Camera View(Vector tilt, double width, double em) => Camera.Flat;
}

internal readonly record struct FallSettings(double Spread, double BurstSpeed, double Gravity)
{
    internal static FallSettings From(Preferences p) => new(p.Spread, p.BurstSpeed, p.Gravity);
}

internal readonly record struct GlyphPose(double X, double Y, double Alpha, double Scale = 1,
    double Pitch = 0, double Yaw = 0, double Roll = 0);

internal sealed class ClassicStyle : CaptionStyle
{
    internal override string Id => "classic";
    private const double Fade = .26;
    internal override double Lifetime(FallSettings motion) => Fade;
    internal override GlyphPose Pose(Letter letter, Phrase phrase, Point origin, double size, double now) =>
        new(origin.X, origin.Y, 1 - Math.Clamp((now - phrase.FallAt) / Fade, 0, 1));
}

internal sealed class FloatingStyle : CaptionStyle
{
    internal override string Id => "floating";
    internal override bool SupportsPointer => true;
    internal override bool HasDepth => true;
    internal override double Entrance => .395;
    internal override Camera View(Vector tilt, double width, double em) => new(tilt, width, em);

    // Bound the longest path: stagger across two rows + flight time of the slowest glyph.
    internal override double Lifetime(FallSettings motion) =>
        .365 / Math.Sqrt(motion.BurstSpeed) + 1.11 / Math.Sqrt(motion.Gravity) + .025;

    internal override GlyphPose Pose(Letter c, Phrase phrase, Point origin, double size, double now)
    {
        var u = Math.Clamp((now - c.Birth) / Entrance, 0, 1);
        var a = 1 - u;
        var arrive = a * a * (2.28 * a - 1.28);
        var pitch = (.46 + c.Spin * .12) * arrive;
        var yaw = (-.72 + c.Depth * .19) * arrive;
        var roll = c.Variation * .27 * arrive;
        var z = (.375 + c.Depth * .04) * arrive;
        var alpha = Math.Min(1, u * 3.5);
        var x = origin.X + (.70 + c.Spin * .23) * size * arrive;
        var y = origin.Y - (.88 + c.Depth * .18) * size * arrive;
        var shrink = 1d;
        var motion = phrase.Motion;
        var elapsed = now - phrase.FallAt - c.Stagger / Math.Sqrt(motion.BurstSpeed);
        if (elapsed > 0)
        {
            // Independent lateral launch & gravity clocks. Saturating displacement keeps
            // fast bursts on screen when a slow fall is selected.
            double t = elapsed * Math.Sqrt(motion.Gravity) / (1.02 + c.Depth * .09);
            if (phrase.IsRowExit) t *= 1.35;
            if (t >= 1) return default;
            double spreadTime = elapsed * motion.BurstSpeed;
            double drift = (1 - Math.Exp(-1.34 * spreadTime)) / .738;
            x += size * (-.45 + c.Variation * 1.65) * motion.Spread * drift;
            y += size * (6.8 * t * t - (2.82 + c.Spin * .52) * t);
            z += c.Depth * .19 * t;
            pitch += c.Depth * 1.28 * t;
            yaw += c.Spin * 1.04 * t;
            roll += (c.Variation * 2.92 - .22) * drift;
            shrink = (1 + .12 * Math.Sin(Math.Min(1, t * 3) * Math.PI)) * (1 - Smooth((t - .52) / .48));
            alpha *= 1 - Smooth(phrase.IsRowExit ? (t - .21) / .37 :
                phrase.Raised ? (t - .28) / .39 : (t - .54) / .45);
        }
        return new(x, y, alpha, shrink / (1 - z), pitch, yaw, roll);
    }

    private static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>A critically damped spring, integrated analytically to behave the same at 30 and 60 Hz.</summary>
internal sealed class TiltSpring
{
    private Vector _target, _velocity;
    internal Vector Position { get; private set; }
    internal bool Moving => _target != Position || _velocity.LengthSquared > 0;

    internal void Aim(Vector input)
    {
        if (!double.IsFinite(input.X) || !double.IsFinite(input.Y)) return;
        var p = new Vector(Math.Clamp(input.X, -1, 1), Math.Clamp(input.Y, -1, 1));
        if ((p - _target).LengthSquared > .000005 || p == default) _target = p;
    }

    internal void Reset() => Position = _velocity = _target = default;

    internal void Advance(double dt)
    {
        if (!Moving || dt <= 0) return;
        // Avoid teleporting when the render clock resumes from an idle hold.
        dt = Math.Min(dt, .05);
        const double damping = 18;
        var delta = Position - _target;
        var step = (_velocity + delta * damping) * dt;
        var decay = Math.Exp(-damping * dt);
        Position = _target + (delta + step) * decay;
        _velocity = (_velocity - step * damping) * decay;
        if ((Position - _target).LengthSquared < .000001 && _velocity.LengthSquared < .0001)
        {
            Position = _target;
            _velocity = default;
        }
    }
}

/// <summary>Actual perspective across a shared plane, plus a tangent transform for
/// each character. Positive Z is towards the viewer, positive Y points down.</summary>
internal readonly struct Camera
{
    internal static Camera Flat => default;
    private readonly Matrix4x4 _rotation;
    private readonly double _focal;
    private readonly Vector _shift;
    internal Camera(Vector tilt, double width, double em)
    {
        _rotation = Matrix4x4.CreateFromYawPitchRoll((float)(-.34 * tilt.X),
            (float)(.27 * tilt.Y), (float)(.047 * tilt.X * tilt.Y));
        _focal = Math.Max(width * 1.5, em * 17);
        _shift = new Vector(.18 * em * tilt.X, .16 * em * tilt.Y);
    }

    internal Point Project(double x, double y)
    {
        if (_focal == 0) return new Point(x, y);
        var center = Vector3.Transform(new Vector3((float)x, (float)y, 0), _rotation);
        double factor = _focal / (_focal - center.Z);
        return new Point(center.X * factor, center.Y * factor) + _shift;
    }

    internal ProjectedGlyph Project(GlyphPose pose)
    {
        if (_focal == 0)
        {
            var cos = Math.Cos(pose.Roll) * pose.Scale;
            var sin = Math.Sin(pose.Roll) * pose.Scale;
            return new(new Matrix(cos, sin, -sin, cos, pose.X, pose.Y), default, 0);
        }
        var center = Vector3.Transform(new Vector3((float)pose.X, (float)pose.Y, 0), _rotation);
        var axes = Matrix4x4.CreateFromYawPitchRoll((float)pose.Yaw, (float)pose.Pitch,
            (float)pose.Roll) * _rotation;
        double distance = _focal - center.Z, scale = _focal / distance;
        // Derivative of the projection at each glyph center avoids seams and overlap
        // near the edges of a long tilted word.
        double dx = center.X / distance, dy = center.Y / distance;
        double k = pose.Scale * scale;
        var basis = new Matrix(k * (axes.M11 + dx * axes.M13), k * (axes.M12 + dy * axes.M13),
            k * (axes.M21 + dx * axes.M23), k * (axes.M22 + dy * axes.M23),
            center.X * scale + _shift.X, center.Y * scale + _shift.Y);
        var depth = new Vector(.028 - .16 * (axes.M31 + dx * axes.M33),
            .077 - .16 * (axes.M32 + dy * axes.M33)) * k;
        double light = Math.Clamp(.28 - .5 * axes.M31 - .38 * axes.M32, .05, .65);
        return new(basis, depth, light);
    }
}

internal readonly record struct ProjectedGlyph(Matrix Basis, Vector Depth, double Light);
