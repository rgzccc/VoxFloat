namespace VoxFloat.Captions;

// Appearance is stored per design. Classic and floating share the original v2 materials.
internal sealed record CaptionPaint(int Typeface, bool Light, string Fill, string Primary, string Secondary,
    double Blend, string Outline, double Width, bool Backplate)
{
    public static CaptionPaint From(Preferences p) => new(p.Typeface, p.LightFace, p.FillMode, p.PrimaryColor,
        p.SecondaryColor, p.Blend, p.OutlineColor, p.OutlineWidth, p.Backplate);

    internal static CaptionPaint Default(string id) => id switch
    {
        "pulse" => new(0, false, "vertical", "#FFFFFF", "#D8E5FF", .75, "#211A3B", 2.4, false),
        "bubble" => new(0, false, "solid", "#F6FFFF", "#96FFF1", 1, "#0D434A", 0, false),
        "comic" => new(0, false, "solid", "#FFFFFF", "#FF4870", .7, "#181722", 0, false),
        _ => From(new Preferences())
    };

    internal bool Valid => Typeface is >= 0 and < 3 && Fill is "solid" or "vertical" or "horizontal"
        && Preferences.ValidHex(Primary) && Preferences.ValidHex(Secondary) && Preferences.ValidHex(Outline)
        && Blend is >= 0 and <= 1 && Width is >= 0 and <= 5;

    public void Apply(Preferences p)
    {
        p.Typeface = Typeface;
        p.LightFace = Light;
        p.FillMode = Fill;
        p.PrimaryColor = Primary;
        p.SecondaryColor = Secondary;
        p.Blend = Blend;
        p.OutlineColor = Outline;
        p.OutlineWidth = Width;
        p.Backplate = Backplate;
    }
}
