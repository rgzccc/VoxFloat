using System.Collections.Concurrent;
using System.Net;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using VoxFloat;
using VoxFloat.Captions;
using VoxFloat.Desktop;
using VoxFloat.Rooms;
using VoxFloat.Vocabulary;

internal static class RoomUiChecks
{
    internal static int Run()
    {
        var app = VisualChecks.CreateTestApplication();
        var window = new MainWindow(snapshot: true, testDesktop: true)
        {
            Left = -10000, Top = -10000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        window.UpdateLayout();
        var desktop = app.Windows.OfType<OverlayWindow>().Single();
        var pump = new DispatcherFrame();
        int result = 0;
        window.Dispatcher.InvokeAsync(async () =>
        {
            try { await Check(window, desktop).WaitAsync(TimeSpan.FromSeconds(35)); }
            catch (Exception e)
            {
                var view = window.RoomView;
                Console.Error.WriteLine($"{view.Visibility} {view.ActionButton.Content} {view.Notice.Text} {window.RoomTitle.Text}");
                Console.Error.WriteLine(e);
                result = 1;
            }
            finally { pump.Continue = false; }
        });
        Dispatcher.PushFrame(pump);
        app.Shutdown();
        return result;
    }

    private static async Task Check(MainWindow window, OverlayWindow desktop)
    {
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static void Require(bool ok, string label)
        {
            if (!ok) throw new Exception(label);
        }
        static async Task Wait(Func<bool> check, string label)
        {
            using var timeout = new CancellationTokenSource(6000);
            while (!check())
            {
                if (timeout.IsCancellationRequested) throw new Exception("Timeout: " + label);
                await Task.Delay(25);
            }
        }

        var panel = window.RoomView;
        Click(window.RoomButton);
        panel.NameField.Text = "本机";
        Click(panel.ActionButton);
        await Wait(() => panel.RosterList.Children.Count == 1, "create private room");
        Require(!panel.Share.IsChecked.GetValueOrDefault() && panel.CopyButton.Visibility == Visibility.Visible, "no auto-share");
        Click(panel.ActionButton);
        await Wait(() => panel.Lobby.Visibility == Visibility.Visible, "close room");

        var serverLog = new ConcurrentQueue<RoomMessage>();
        await using var host = await RoomSession.Open("星云", IPAddress.Loopback, "", default);
        host.Start(serverLog.Enqueue);
        panel.JoinTab.IsChecked = true;
        panel.InviteField.Text = host.Invitation!;
        Click(panel.ActionButton);
        await Wait(() => panel.RosterList.Children.Count == 2, "join as guest");
        Require(panel.CopyButton.Visibility == Visibility.Collapsed && window.PreviewBoard.Lanes == 2, "guest controls");
        Click(panel.SampleButton);
        await Wait(() => serverLog.Any(x => x.Caption?.Text.Contains("听见") == true), "explicit sample without microphone");
        var look = new Preferences { Hold = .5 };
        look.SelectStyle("bubble");
        host.Send(RoomCaption.Create(1, 1, new("测试 GitHub", false, [new(3, 6, WordEffect.Gold)]), RoomLook.From(look)));
        await Wait(() => desktop.Board.Children.OfType<CaptionSurface>().Any(s => s.Speaker == "星云" && s.HasText), "remote overlay");
        var remote = desktop.Board.Children.OfType<CaptionSurface>().Single(s => s.Speaker == "星云");
        var first = remote.Scene.Phrases.Single().Letters[0];
        host.Send(RoomCaption.Create(1, 2, new("测试 GitHub！", true, [new(3, 6, WordEffect.Gold)]), RoomLook.From(look)));
        await Wait(() => remote.Scene.Phrases.Single().Confirmed.HasValue, "confirmed in place");
        Require(remote.Scene.Phrases.Single().Letters[0] == first, "no replay");
        Click(window.ReplayButton);
        Require(remote.HasText, "preview must not clear incoming speech");
        await Task.Delay(420);
        desktop.UpdateLayout();
        VisualChecks.Save(desktop.Board, "network");
        Require(desktop.IsVisible, "hidden incoming captions");
        host.Clear();
        await Wait(() => !remote.HasText, "remote clear");

        window.Receive(new("开始前", false), microphone: true);
        panel.Share.IsChecked = true;
        Click(panel.Share);
        Require(window.PauseSharing.Visibility == Visibility.Visible, "sharing indicator");
        window.Receive(new("开始前的内容", true), microphone: true);
        window.Receive(new("桌面声音", true), microphone: false);
        window.Receive(new("房间测试", false), microphone: true);
        window.Receive(new("房间测试完成", true), microphone: true);
        await Wait(() => serverLog.Any(x => x.Caption?.Text == "房间测试完成"), "live outgoing");
        Require(!serverLog.Any(x => x.Caption?.Text.Contains("开始前") == true || x.Caption?.Text.Contains("桌面声音") == true),
            "unshared text on wire");
        window.SystemSound.IsChecked = true;
        await Wait(() => serverLog.Any(x => x.Kind == "clear"), "revoke on loopback");
        Require(panel.Share.IsEnabled == false && panel.Share.IsChecked == false && window.PauseSharing.Visibility != Visibility.Visible,
            "loopback share guard");
        window.Microphone.IsChecked = true;
        panel.Rows.IsChecked = true;
        panel.Simple.IsChecked = true;
        Click(panel.Simple);
        Require(desktop.Board.Rows == 2, "stacked layout");
        host.Send(RoomCaption.Create(2, 1, new("简洁显示", false), RoomLook.From(look)));
        await Wait(() => remote.HasText, "render after switching to simple");
        Click(panel.ActionButton);
        await Wait(() => desktop.Board.Lanes == 1 && panel.Lobby.Visibility == Visibility.Visible, "leave");
        Console.WriteLine("PASS: WPF host and join, sample, remote overlay, revision, local-only loopback, consent boundary, leave");
        await Wait(() => host.Roster.People?.Length == 1, "departure acknowledged");
        panel.InviteField.Text = host.Invitation!;
        Click(panel.ActionButton);
        await Wait(() => panel.RosterList.Children.Count == 2 && host.Roster.People?.Length == 2, "second join");
        Click(panel.CloseButton);
        host.Remove(host.Roster.People!.Single(p => p.Name == "本机").Id);
        await Wait(() => window.RoomTitle.Text.Contains("断开") && desktop.Board.Lanes == 1, "closed panel notice");
        Click(window.RoomButton);
        Require(panel.Notice.Text.Contains("移出") && !panel.Share.IsChecked.GetValueOrDefault(), "reason retained");
        Click(panel.CloseButton);

        var library = window.DictionaryPanel;
        foreach (var word in new[] { "诺瓦", "no va" })
        {
            window.Receive(new("我的名字是 " + word, true), true);
            Click(window.HistoryButton);
            Require(!window.LogText.Text.Contains("测试 GitHub"), "no remote history");
            window.LogText.Select(window.LogText.Text.Length - word.Length, word.Length);
            window.Receive(new("记录更新", true), true);
            Require(window.LogText.SelectedText == word && window.CollectWord.IsEnabled, "preserve selection");
            Click(window.CollectWord);
            Require(library.Aliases.Text == word && library.Editor.Visibility == Visibility.Visible, "history selection");
            library.Display.Text = "Nova";
            if (word == "诺瓦") library.TermEffect.SelectedIndex = 2;
            Click(library.SaveButton);
            Require(library.Rows.Items.Count == 1, "additional alias on same term");
            Click(library.FinishButton);
        }
        Require(library.Rows.Items[0] is Term { Text: "Nova", Effect: WordEffect.Rainbow, Aliases.Length: 2 },
            "history correction preserves customizations");
        Console.WriteLine("PASS: notice on hidden panel, local-only history, selection while speaking, merge personalized corrections");
    }
}
