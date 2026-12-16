using System.Windows;
using VoxFloat;
using VoxFloat.Captions;

internal static class VolumeChecks
{
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException("Voice size: " + message);
    }

    internal static void Run()
    {
        static double Attack(int rate)
        {
            var motion = new VolumeMotion();
            motion.Start(0, 0);
            motion.Listen(.8);
            for (int i = 0; i <= rate / 10; i++) motion.Advance((double)i / rate, true, false);
            Check(motion.Lift(.1, 0) > .5 && motion.Lift(.1, 1) == 0, "a single lift travels across the line");
            return motion.Level;
        }
        double regular = Attack(60), saver = Attack(30);
        Check(regular > .70 && Math.Abs(regular - saver) < .02, $"response at 100 ms (60 Hz {regular}, 30 Hz {saver})");
        var surface = new CaptionSurface();
        var p = new Preferences();
        surface.Configure(p, 0);
        surface.Feed(new("轻声", false), 0, .9);
        Check(!surface.SetVoice(1) && surface.VoicePower == 0, "default off");
        p.VoiceSize = true;
        surface.Configure(p, 1);
        Check(surface.SetVoice(.8) && surface.NextFrameAt(1) == 1, "input wakes a resting line");
        for (int i = 1; i <= 60; i++) surface.AdvanceIfDue(1 + i / 60.0);
        Check(surface.VoicePower == .8 && !surface.SetVoice(.805) && double.IsInfinity(surface.NextFrameAt(2)),
            "stable voice sleeps through small fluctuations");
        surface.Feed(new("轻声。", true), 2, 1);
        var first = surface.Scene.Phrases.Single();
        Check(!surface.SetVoice(1), "confirmed line ignores further live changes");
        surface.Feed(new("重读", false), 2.01, 1);
        for (int i = 1; i <= 6; i++) surface.Frame(2.01 + i / 60.0);
        Check(surface.VoicePower > .9 && first.Voice?.Level < .6, "delayed first accent and independent release");
        for (int i = 1; i <= 60; i++) surface.Frame(2.11 + i / 60.0);
        Check(surface.VoicePower == 0, "accent releases");
        surface.Feed(new("重读！", true), 3.2, 1);
        surface.Frame(3.3);
        Check(surface.VoicePower == 0, "final punctuation never repeats an accent");
        surface.Clear();
        surface.Feed(new("试播", false), 4);
        surface.PlayVolume(4);
        for (int i = 1; i <= 180; ++i) surface.AdvanceIfDue(4 + i / 60.0);
        Check(surface.VoicePower == 0 && double.IsInfinity(surface.NextFrameAt(7)), "demo returns to idle");
        var m = VolumeMotion.Fit(new Rect(-380, -105, 760, 149), new Size(812, 284), 106, .50, 1);
        Check(380 * m.M11 <= 405.01 && m.Transform(new Point(0, -105)).Y + 106 >= .99, "safe zoom near edges");
        Console.WriteLine("PASS: voice response, stagger, idle, delayed captions, independent release and edge limits");
    }

    internal static void Render()
    {
        foreach (string id in new[] { "classic", "floating", "pulse", "bubble", "comic" })
        {
            var surface = new CaptionSurface { Preview = true };
            var prefs = new Preferences { VoiceSize = true, VoiceGrowth = .5, MaxChars = 8, FollowMouse = true };
            prefs.SelectStyle(id);
            surface.Configure(prefs, 0);
            surface.Measure(new Size(812, 284));
            surface.Arrange(new Rect(0, 0, 812, 284));
            const string two = "第一行会独立散落第二行会向上移动";
            surface.Feed(new(two, false), 0);
            surface.Frame(1);
            surface.UpdateLayout();
            var phrase = surface.Scene.Phrases.Single();
            int revision = surface.Scene.Revision;
            surface.SetPointer(new Vector(-.75, .65));
            surface.SetVoice(1);
            for (int i = 1; i <= 30; i++) surface.Frame(1 + i / 30.0);
            VisualChecks.Save(surface, "volume-" + id);
            Check(phrase.Rows == 2 && phrase.FirstLive == 0 && surface.Scene.Revision == revision &&
                phrase.PaintedScale.M11 is > 1.1 and <= 1.5, id + " stable two-line layout and growth");
            surface.Feed(new(two + "第三行会继续出现", false), 2.1);
            surface.UpdateLayout();
            Check(surface.Scene.ExitingRows.Single().PaintedScale.M11 > 1.1 && phrase.FirstLive == 8,
                id + " retired row keeps last painted scale");
        }
    }
}
