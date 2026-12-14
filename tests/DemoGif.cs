using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoxFloat.Captions;

internal static class DemoGif
{
    // Sample the product renderer directly at fixed times. WIC supplies LZW compression.
    // Add a loop and explicit frame delays so the 2.2 s hold only needs one frame.
    public static void Export(FrameworkElement stage, CaptionSurface surface)
    {
        Directory.CreateDirectory("docs");
        using var writer = new BinaryWriter(File.Create("docs/motion.gif"));
        surface.Clear();
        surface.Feed(new("听，星星在说话。", true), 0);
        var fall = surface.Scene.Phrases.Single().FallAt;
        int width = (int)stage.ActualWidth, height = (int)stage.ActualHeight;
        void Render(double t)
        {
            surface.Frame(t);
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

        void Frame(double t, ushort delay, bool first = false)
        {
            Render(t);
            int left = first ? 0 : 105;
            BitmapSource shot = Capture();
            if (!first) shot = new CroppedBitmap(shot, new Int32Rect(left, 0, width - left*2, height));
            var indexed = new FormatConvertedBitmap(shot, PixelFormats.Indexed8, palette, 0);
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
            writer.Write((ushort)left);
            writer.Write(gif, offset+3, 6);
            if ((gif[offset+9] & 128) == 0)
            {
                writer.Write((byte)(128 | table));
                writer.Write(gif, 13, size);
            }
            else writer.Write(gif[offset+9]);
            writer.Write(gif, offset+10, gif.Length-offset-11);
        }
        Frame(1, 100, true);
        for (int i = 0; i < 37; ++i) Frame(fall + .04 * i, 4);
        Frame(fall + 1.6, 32);
        surface.Feed(new("听，星星在说话。", true), 0);
        for (int i = 0; i < 19; ++i) Frame(.04 * i, 4);
        Frame(.8, 120);
        writer.Write((byte)0x3b);
    }
}
