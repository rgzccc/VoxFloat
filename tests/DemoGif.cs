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
