using VoxFloat.Captions;
using VoxFloat.Streaming;

namespace VoxFloat.Views;

public partial class ObsPanel : UserControl
{
    public ObsPanel() => InitializeComponent();

    internal void Refresh(ObsOutput? output, bool busy, bool desktop)
    {
        int viewers = output?.Viewers ?? 0;
        Enable.IsChecked = output != null;
        OnlyObs.IsEnabled = Copy.IsEnabled = output != null;
        OnlyObs.IsChecked = output == null || !desktop;
        Sample.IsEnabled = viewers > 0 && !busy;
        Connection.Text = output == null ? "未开启" : viewers == 0 ? "等待连接" : $"已连接 · {viewers}";
        Pill.Background = GlyphCache.ColorBrush(output == null ? "#F1F3F8" : viewers == 0 ? "#FFF4E5" : "#E5F8F2");
        Connection.Foreground = GlyphCache.ColorBrush(output == null ? "#69738B" : viewers == 0 ? "#92570A" : "#137565");
        Address.Text = output == null ? "开启后即可复制地址" : new Uri(output.Url).GetLeftPart(UriPartial.Authority) + "/#••••••••";
        Note(output == null ? "默认关闭。重启浮言后需重新开启，通常可沿用原地址。" :
            viewers == 0 ? "请先添加浏览器源。若 OBS 已经打开，可在来源属性中刷新页面。" :
            busy ? "正在输出当前音源的字幕。关闭浏览器源即可停止输出。" :
            "已连接。试播仅向 OBS 发送示例，不会开启麦克风。");
    }

    internal void Note(string text, bool error = false)
    {
        Notice.Text = text;
        Notice.Foreground = error ? GlyphCache.ColorBrush("#B54156") : (Brush)FindResource("Muted");
    }
}
