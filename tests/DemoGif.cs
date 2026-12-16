using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoxFloat.Captions;

internal static class DemoGif
{
    // Sample the product renderer directly at fixed times. WIC supplies LZW compression.
    // Add a loop and explicit frame delays for each stage of the animation.
    public static void Export(FrameworkElement stage, CaptionSurface surface)
    {
        surface.Clear();
        surface.Configure(new() { FollowMouse = true }, 0);
        surface.Feed(new("听，星星在说话。", true), 0);
        var fall = surface.Scene.Phrases.Single().FallAt;
        Encode(stage, "motion", surface.Frame, Frame =>
        {
            Frame(.8, 20, true);
            surface.SetPointer(new Vector(-.86, .70));
            for (int i = 1; i <= 13; ++i) Frame(1 + .04 * i, 4);
            surface.SetPointer(default);
            for (int i = 1; i <= 13; ++i) Frame(1.52 + .04 * i, 4);
            for (int i = 0; i < 37; ++i) Frame(fall + .04 * i, 4);
            Frame(fall + 1.6, 32);
            surface.Feed(new("听，星星在说话。", true), 0);
            for (int i = 0; i < 19; ++i) Frame(.04 * i, 4);
            Frame(.8, 24);
        });
        surface.Configure(new(), 1);
    }

    public static void ExportVolume(FrameworkElement stage, CaptionSurface surface)
    {
        surface.Clear();
        surface.Configure(new() { VoiceSize = true, VoiceGrowth = .40 }, 0);
        surface.Feed(new("听，星星在说话。", false), -1);
        Encode(stage, "volume", surface.Frame, frame =>
        {
            surface.PlayVolume(0);
            frame(0, 22, true);
            for (int i = 1; i <= 63; ++i) frame(i * .04, 4);
            frame(2.6, 24);
        });
        surface.Clear();
    }

    public static void ExportSentences(FrameworkElement stage, CaptionSurface surface)
    {
        surface.Clear();
        double now = 0;
        var speech = new VoxFloat.Audio.SpeechSegmenter(new(), t => surface.Feed(t, now));
        const string first = "你准备好了吗";
        speech.Update(first, [], [], false);
        Encode(stage, "sentences", surface.Frame, frame =>
        {
            frame(.8, 28, true);
            for (int i = 0; i < 53; i++)
            {
                now = 1.08 + i * .04;
                if (i == 0) speech.Update(first + "我们", [], [], false);
                if (i == 8) speech.Update(first + "我们现在", [], [], false);
                if (i == 16) speech.Update(first + "我们现在出发", [], [], false);
                if (i == 26) speech.Finish();
                frame(now, 4);
            }
            frame(3.2, 74);
            double exit = surface.Scene.Phrases.Single().FallAt;
            for (int i = 0; i < 38; i++) frame(exit + .04 * i, 4);
            frame(exit + 1.6, 22);
        });
        surface.Clear();
    }

    public static void ExportRows(FrameworkElement stage, CaptionSurface surface)
    {
        const string first = "第一行会独立散落", second = "第二行会向上移动", third = "第三行会继续出现";
        surface.Clear();
        surface.Configure(new() { MaxChars = 8 }, 0);
        surface.Feed(new(first + second, false), 0);
        Encode(stage, "rows", surface.Frame, frame =>
        {
            frame(1, 90, true);
            VisualChecks.Save(stage, "rows-before");
            for (int i = 0; i <= 34; i++)
            {
                double t = 1.9 + i * .04;
                if (i % 4 == 0 && i < 32)
                    surface.Feed(new(first + second + third[..(i / 4 + 1)], false), t);
                frame(t, 4);
                if (i is 3 or 7 or 10 or 14) VisualChecks.Save(stage, "rows-" + i);
            }
            frame(3.5, 92);
            VisualChecks.Save(stage, "rows-after");
            if (surface.Scene.Phrases.Single().Confirmed != null || surface.Scene.ExitingRows.Count > 0)
                throw new Exception("Scrolling must leave an active, unconfirmed utterance");
            surface.Feed(new(first + second + third, true), 4.42);
            for (int i = 0; i < 38; i++) frame(5.82 + .04 * i, 4);
            frame(7.4, 30);
        });
        surface.Clear();
        surface.Configure(new(), 0);
    }

    public static void ExportRoom(FrameworkElement stage, CaptionBoard board, CaptionSurface local, Action replay)
    {
        var origin = local.Scene.LastUpdate;
        Encode(stage, "room", t => board.Frame(origin + t), Frame =>
        {
            Frame(1, 95, true);
            for (int i = 0; i < 90; ++i) Frame(1.95 + .04 * i, 4);
            Frame(5.62, 22);
            replay();
            origin = local.Scene.LastUpdate;
            for (int i = 0; i < 25; ++i) Frame(.04 * i, 4);
        });
    }

    private delegate void SampleFrame(double time, ushort delay, bool first = false);

    private static void Encode(FrameworkElement stage, string name, Action<double> draw, Action<SampleFrame> play)
    {
        Directory.CreateDirectory("docs");
        using var writer = new BinaryWriter(File.Create($"docs/{name}.gif"));
        int width = (int)stage.ActualWidth, height = (int)stage.ActualHeight;
        void Render(double t)
        {
            draw(t);
            stage.UpdateLayout();
        }
        BitmapSource Capture()
        {
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var area = new Rect(0, 0, width, height);
                dc.DrawRectangle(Brushes.White, null, area);
                dc.DrawRectangle(new VisualBrush(stage), null, area);
            }
            bitmap.Render(visual);
            return bitmap;
        }
        Render(1);
        var palette = new BitmapPalette(Capture(), 256);
        writer.Write(Encoding.ASCII.GetBytes("GIF89a"));
        writer.Write((ushort)width);
        writer.Write((ushort)height);
        writer.Write(new byte[]{ 0x70, 0, 0, 0x21, 0xff, 11 });
        writer.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        writer.Write(new byte[]{ 3,1,0,0,0 });

        // Store just the region touched by moving letters. Preserve the full sky
        // from frame one instead of compressing it again at every timestamp.
        int[] previous = new int[width * height], current = new int[width * height];
        Int32Rect DirtyRegion(BitmapSource shot, bool first)
        {
            shot.CopyPixels(current, width * 4, 0);
            int left = width, top = height, right = -1, bottom = -1;
            if (!first)
            {
                for (int i = 0; i < current.Length; i++)
                {
                    if (previous[i] == current[i]) continue;
                    int x = i % width, y = i / width;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            (previous, current) = (current, previous);
            if (first) return new(0, 0, width, height);
            if (right < 0) return new(0, 0, 1, 1);
            return new(left, top, right - left + 1, bottom - top + 1);
        }

        void Frame(double t, ushort delay, bool first = false)
        {
            Render(t);
            var shot = Capture();
            var region = DirtyRegion(shot, first);
            var indexed = new CroppedBitmap(new FormatConvertedBitmap(shot, PixelFormats.Indexed8, palette, 0), region);
            var enc = new GifBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(indexed));
            using var buffer = new MemoryStream();
            enc.Save(buffer);
            byte[] gif = buffer.ToArray();
            int table = gif[10] & 7, size = (gif[10] & 128) == 0 ? 0 : 6 << table;
            int offset = 13 + size;
            while (gif[offset] == 0x21)
            {
                offset += 2;
                while (gif[offset] != 0) offset += gif[offset] + 1;
                offset++;
            }
            if (gif[offset] != 0x2C) throw new InvalidDataException("GIF image descriptor missing");
            writer.Write(new byte[]{ 0x21,0xf9,4,4 });
            writer.Write(delay);
            writer.Write(new byte[]{0,0,0x2c});
            writer.Write((ushort)region.X);
            writer.Write((ushort)region.Y);
            writer.Write(gif, offset+5, 4);
            if ((gif[offset+9] & 128) == 0)
            {
                writer.Write((byte)(128 | table));
                writer.Write(gif, 13, size);
            }
            else writer.Write(gif[offset+9]);
            writer.Write(gif, offset+10, gif.Length-offset-11);
        }
        play(Frame);
        writer.Write((byte)0x3b);
    }
}
