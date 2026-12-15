using NAudio.Wave;
using System.Windows.Media.Imaging;
using VoxFloat.Audio;

namespace VoxFloat;

// Runs before the single-instance guard. The smoke test never touches a capture
// device, tray, settings or another running instance, and emits no transcripts.
internal static class ReleaseCheck
{
    internal static int Run(string file)
    {
        int stage = 10;
        try
        {
            var window = new MainWindow(snapshot: true)
            {
                ShowActivated = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000
            };
            window.Show();
            window.UpdateLayout();
            window.Preview.Clear();
            stage = 11;
            using var wav = new WaveFileReader(file);
            var converter = new MonoConverter(wav.WaveFormat);
            bool partial = false, final = false;
            string last = "";
            stage = 12;
            using var decoder = new SpeechDecoder(2, update =>
            {
                if (string.IsNullOrWhiteSpace(update.Text)) return;
                if (update.Final) { final = true; last = update.Text; }
                else partial = true;
            });
            stage = 13;
            var block = new byte[wav.WaveFormat.AverageBytesPerSecond / 20];
            int count;
            while ((count = wav.Read(block, 0, block.Length)) > 0)
                decoder.Feed(converter.ConvertBlock(block, count));
            decoder.Finish();
            if (!partial || !final || !last.Any(char.IsLetterOrDigit)) return stage;
            stage = 14;
            var surface = window.Preview;
            surface.Feed(new(last, true), 0);
            surface.Frame(.86);
            window.UpdateLayout();
            int width = (int)surface.ActualWidth, height = (int)surface.ActualHeight;
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(surface);
            var pixels = new int[width * height];
            bitmap.CopyPixels(pixels, width * 4, 0);
            window.Close();
            return pixels.Count(p => p != 0) >= 50 ? 0 : stage;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"VoxFloat release check {stage}: {ex.GetType().Name} - {ex.Message}");
            return stage;
        }
    }
}
