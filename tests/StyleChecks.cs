using System.Windows;
using System.Windows.Media;
using VoxFloat;
using VoxFloat.Captions;

internal static class StyleChecks
{
    private static void Assert(bool condition, string msg)
    {
        if (!condition) throw new InvalidOperationException(msg);
    }

    internal static void Run()
    {
        var p = new Preferences { MaxChars = 8, Hold = 1.4 };
        foreach (string id in new[] { "pulse", "comic", "bubble" })
        {
            p.SelectStyle(id);
            var newStyle = CaptionStyle.From(p);
            Assert(newStyle.Id == id && !p.Animated, "new styles must remain distinct");
            var marked = new CaptionScene();
            marked.Feed(new("彩虹", false, [new(0, 2, VoxFloat.Vocabulary.WordEffect.Rainbow)]), 0, p);
            var updated = marked.Phrases[0];
            Assert(updated.Letters[1].EffectIndex == 1 && double.IsInfinity(updated.FallAt), "mark during update");
            marked.Feed(new("彩虹", true, [new(1, 1, VoxFloat.Vocabulary.WordEffect.Punch)]), 1, p);
            Assert(updated.Letters[0].Effect == VoxFloat.Vocabulary.WordEffect.None && updated.Letters[0].Birth == 0
                && updated.FallAt >= 1.38 + p.Hold && marked.NextFrameAt(1.1, newStyle) == 1.1, "confirm effect lifecycle");
            marked.Prune(5, newStyle);
            Assert(marked.Phrases.Count == 0, "style cleanup");
        }
        p.PrimaryColor = "#abcdea";
        p.SelectStyle("floating");
        Assert(p.PrimaryColor == new Preferences().PrimaryColor, "restore original painting");
        p.SelectStyle("bubble");
        Assert(p.PrimaryColor == "#abcdea", "persist bubble painting");
        p.SelectStyle("floating");
        Assert(CaptionStyle.IsKnown("classic") && CaptionStyle.IsKnown("floating")
            && !CaptionStyle.IsKnown(null) && !CaptionStyle.IsKnown("other"), "invalid style registry");
        p.StyleId = "classic";
        var classic = CaptionStyle.From(p);
        Assert(classic.Id == "classic" && !classic.SupportsPointer && !classic.InterpolatesLayout
            && !p.Animated, "classic style resolution");
        p.StyleId = "unknown";
        Assert(CaptionStyle.From(p) == CaptionStyle.Floating, "invalid style did not fall back");
        p.Animated = true;
        var floating = CaptionStyle.From(p);
        Assert(floating.Id == "floating" && floating.SupportsPointer && floating.InterpolatesLayout,
            "animated style migration");
        var surface = new CaptionSurface();
        p.FollowMouse = true;
        surface.Configure(p, 0);
        surface.Feed(new("停留", false), 0);
        surface.Frame(1);
        Assert(double.IsPositiveInfinity(surface.NextFrameAt(1)), "idle surface did not sleep");
        surface.SetPointer(new Vector(.7, .6));
        Assert(surface.PointerMoving && surface.NextFrameAt(1) == 1, "pointer failed to wake renderer");
        for (int i = 1; i <= 60; i++) surface.Frame(1 + i / 60.0);
        Assert(!surface.PointerMoving && double.IsPositiveInfinity(surface.NextFrameAt(2)),
            "surface kept rendering after the pointer settled");
        p.StyleId = "classic";
        surface.Configure(p, 2);
        surface.SetPointer(new Vector(-1, -1));
        Assert(!surface.PointerMoving, "classic caption follows mouse");
        p.Animated = true;
        var scene = new CaptionScene();
        scene.Feed(new("一二三四五六七八九十", false), 0, p);
        scene.Layout(800, 30, _ => 10, 1, true, p.MaxChars);
        var phrase = scene.Phrases.Single();
        Assert(phrase.Letters[7].Position(2).Y < 0 && phrase.Letters[8].Position(2).Y == 0,
            "character cap ignored");
        scene.Feed(new("一二三四五六七八？！", true), 2, p);
        scene.Layout(800, 30, _ => 10, 2, true, p.MaxChars);
        Assert(phrase.Letters[7].Position(3).Y == 0, "punctuation left on its own");
        scene.Clear();
        scene.Feed(new("组合 e\u0301 Hello world", false), 0, p);
        scene.Layout(60, 30, _ => 10, 1, true, p.MaxChars);
        phrase = scene.Phrases.Single();
        Assert(phrase.Letters.Count == 16 && phrase.Letters[3].Text == "e\u0301", "grapheme was split");
        Assert(phrase.Letters[5].Position(2).Y < 0 && phrase.Letters[11].Position(2).Y == 0, "split word");
        Assert(double.IsPositiveInfinity(scene.NextFrameAt(8, CaptionStyle.Floating)), "idle text did not sleep");

        // The outgoing sentence survives live reflow all the way through launch.
        scene.Clear();
        scene.Feed(new("一二三四五六七八九十一二三四五六七八九十", true), 0, p);
        void Wrap(double at) => scene.Layout(800, 30, _ => 10, at, true, p.MaxChars);
        Wrap(1);
        var old = scene.Phrases.Single();
        Assert(old.Letters.Count(c => c.Visible) == 12, "old rows leaked into view");
        scene.Feed(new("接下来", false), 1, p);
        Wrap(1);
        Assert(old.Letters.Count(c => c.Visible) == 12 && old.Raised && old.FallAt is >= 1 and <= 1.2,
            "handoff skipped the launch or waited for the entire hold");
        double launch = old.FallAt;
        scene.Restyle(p, 1.02);
        scene.Feed(new("接下来看看新句子的效果", false), 1.3, p);
        Wrap(1.3);
        var flying = old.Letters.First(c => c.Visible);
        var pose = floating.Pose(flying, old, flying.Position(1.3), 30, 1.3);
        Assert(old.FallAt == launch && scene.Phrases.Contains(old) && old.Letters.Count(c => c.Visible) == 12
            && pose.Alpha > 0 && pose.Roll != 0 && double.IsInfinity(scene.Phrases[^1].FallAt),
            "live second row interrupted or restarted the previous flight");
        scene.Feed(new("接着说", false), 1.5, p);
        Wrap(1.5);
        Assert(old.FallAt == launch && scene.NextFrameAt(1.5, floating) == 1.5, "flight clock lost on correction");
        scene.Prune(3, floating);
        Wrap(3);
        Assert(scene.Phrases.Single().Text == "接着说" && double.IsInfinity(scene.NextFrameAt(3, floating)),
            "old text reappeared or kept repainting after exit");

        scene.Clear();
        scene.Feed(new("第一句", false), 0, p);
        Wrap(.5);
        scene.Feed(new("第一句。", true), 1, p);
        old = scene.Phrases.Single();
        scene.Feed(new("第二句", false), 1, p);
        Wrap(1.4);
        Assert(old.FallAt >= old.LastBirth + floating.Entrance && old.FallAt < 1.6
            && old.Letters.All(c => c.Visible && c.Position(1.4).Y < 0) && scene.Phrases[^1].Letters[0].Position(1.4).Y == 0,
            "same-frame handoff did not wait for punctuation or make room for live text");

        scene.Clear();
        scene.Feed(new("已经起飞", true), 0, p);
        Wrap(1);
        old = scene.Phrases.Single();
        double arrival = old.FallAt + .06;
        scene.Feed(new("后一句", false), arrival, p);
        Wrap(arrival);
        Assert(old.Visibility(arrival + .12) is > .4 and < .6, "old text overlapped a new sentence in flight");
        scene.Prune(arrival + .25, true);
        Assert(scene.Phrases.Count == 1, "covered flight not retired");

        var soft = (LinearGradientBrush)GlyphCache.CreateFill("vertical", "#AA3322", "#1155FF", 1);
        var hard = (LinearGradientBrush)GlyphCache.CreateFill("horizontal", "#AA3322", "#1155FF", 0);
        Assert(soft.EndPoint.Y == 1 && soft.GradientStops[0].Offset == 0 && soft.GradientStops[1].Offset == 1, "soft fill");
        Assert(hard.EndPoint.X == 1 && hard.GradientStops[0].Offset == hard.GradientStops[1].Offset, "split fill");
        Assert(GlyphCache.CreateFill("solid", "#123456", "#FFFFFF", .4) is SolidColorBrush mono &&
               mono.Color == Color.FromRgb(18, 52, 86), "wrong solid ink");

        var tilt = new TiltSpring();
        tilt.Aim(new Vector(-1, 1));
        tilt.Advance(1.0 / 60);
        Assert(tilt.Moving && tilt.Position.X is > -1 and < 0, "no pointer easing");
        for (int i = 0; i < 80; i++) tilt.Advance(1.0 / 60);
        Assert(!tilt.Moving, "pointer never settles");
        var camera = CaptionStyle.Floating.View(tilt.Position, 1000, 40);
        var left = camera.Project(new GlyphPose(-320, 0, 1));
        var right = camera.Project(new GlyphPose(320, 0, 1));
        Assert(left.Basis.M22 > right.Basis.M22 && left.Basis.OffsetY > right.Basis.OffsetY,
            "lower-left pointer should bring the left edge forward and down");
        Assert(CaptionStyle.Classic.View(tilt.Position, 1000, 40).Project(100, 0) == new Point(100, 0), "tilted classic");

        scene.Clear();
        scene.Feed(new("再见", true), 0, p);
        phrase = scene.Phrases.Single();
        var before = phrase.FallAt;
        Assert(scene.NextFrameAt(1, CaptionStyle.Floating) == before, "incorrect wake time");
        var letter = phrase.Letters[0];
        GlyphPose Pose() => CaptionStyle.Floating.Pose(letter, phrase, new Point(), 40, before + .48);
        var baseline = Pose();
        p.Spread = 2;
        scene.Restyle(p, 1);
        Assert(Math.Abs(Pose().X - baseline.X * 2) < 1e-6 && Pose().Y == baseline.Y, "spread coupling");
        p.Spread = 1; p.BurstSpeed = .3;
        scene.Restyle(p, 1);
        Assert(Math.Abs(Pose().X) < Math.Abs(baseline.X) && Pose().Y == baseline.Y, "launch coupling");
        p.BurstSpeed = 1; p.Gravity = .3;
        scene.Restyle(p, 1);
        Assert(Pose().Y < baseline.Y && Pose().X == baseline.X, "gravity coupling");
        var frozen = Pose();
        p.Gravity = 2;
        scene.Restyle(p, before + .1);
        Assert(Pose() == frozen, "in-flight motion rewound on preference change");
        scene.Prune(before + 1.6, floating);
        Assert(scene.Phrases.Count == 1, "slow fall truncated");
        scene.Prune(before + 3, floating);
        Assert(scene.Phrases.Count == 0, "slow fall leaked");
        Console.WriteLine("PASS: style registry, idle wake, line limits, revisions, two-tone ink, spring perspective, independent flight clocks");
    }
}
