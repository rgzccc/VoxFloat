using NAudio.Wave;
using System.Windows.Media.Imaging;
using VoxFloat.Audio;
using VoxFloat.Captions;
using VoxFloat.Rooms;
using VoxFloat.Vocabulary;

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
            var example = PackFile.Read(Path.Combine(AppContext.BaseDirectory, "词库示例.csv"));
            var lexicon = new Lexicon([..WordPack.Defaults(), example]);
            if (lexicon.Apply(new("git hub actions", true)).Text != "GitHub Actions") return stage;
            var greeting = new Lexicon([new("demo", true, [WordPack.Greeting])], false);
            if (greeting.Apply(new("恰洛。", true)).Text != "Ciallo～" ||
                greeting.Apply(new("我选伽罗。", true)).Text != "我选伽罗。") return stage;
            using var decoder = new SpeechDecoder(2, update =>
            {
                if (string.IsNullOrWhiteSpace(update.Text)) return;
                if (update.Final) { final = true; last = update.Text; }
                else partial = true;
            }, new SpeechOptions(Hotwords: lexicon.Hotwords, Vocabulary: lexicon));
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
            if (!DrawsText(surface)) return stage;
            // Cover packaged resources and per-speaker rendering without starting a network listener.
            stage = 15;
            var board = window.PreviewBoard;
            board.SetPeople([new(1, "本机"), new(2, "夏"), new(3, "NOVA"), new(4, "星")],
                1, new HashSet<int>(), new(), .86);
            int id = 2;
            foreach (var style in new[] { "pulse", "comic", "bubble" })
            {
                var prefs = new Preferences();
                prefs.SelectStyle(style);
                board.Receive(id++, RoomCaption.Create(1, 1, new("字幕 GitHub！", true,
                    [new(3, 6, WordEffect.Gold)]), RoomLook.From(prefs)), .86);
            }
            board.Frame(1.75);
            window.UpdateLayout();
            if (board.Lanes != 4 || !board.Children.OfType<CaptionSurface>().All(DrawsText)) return stage;
            window.Close();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"VoxFloat release check {stage}: {ex.GetType().Name} - {ex.Message}");
            return stage;
        }
    }

    private static bool DrawsText(CaptionSurface surface)
    {
        int width = (int)surface.ActualWidth, height = (int)surface.ActualHeight;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        // Render with an explicit brush so each arranged lane is checked in its own coordinate space.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new VisualBrush(surface), null, new Rect(0, 0, width, height));
        bitmap.Render(visual);
        var pixels = new int[width * height];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels.Count(p => p != 0) >= 50;
    }
}
