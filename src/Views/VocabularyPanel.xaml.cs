using Microsoft.Win32;
using System.Globalization;
using System.Text;
using VoxFloat.Captions;
using VoxFloat.Audio;
using VoxFloat.Vocabulary;

namespace VoxFloat.Views;

public partial class VocabularyPanel : UserControl
{
    private Preferences _prefs = new();
    private WordPack Pack => _prefs.Packs[_index];
    private int _index;
    private bool _creatingPack;
    private bool _fromHistory;
    private Term? _original;
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _time = new();
    internal event Action? Done, Edited;

    public VocabularyPanel()
    {
        InitializeComponent();
        Strength.ItemsSource = new[] { "仅文本纠正", "标准", "加强" };
        TermEffect.ItemsSource = new[] { "跟随样式", "金色高亮", "彩虹波动", "冲击放大" };
        Display.TextChanged += (_, _) => PreviewEntry(false);
        TermEffect.SelectionChanged += (_, _) => PreviewEntry(true);
        _animation.Tick += (_, _) =>
        {
            double seconds = Math.Min(1.1, _time.Elapsed.TotalSeconds);
            TermPreview.Frame(seconds);
            if (seconds >= 1.1 || !IsVisible) _animation.Stop();
        };
    }

    internal void Open(Preferences prefs, string? correction = null)
    {
        _prefs = prefs;
        int index = correction == null ? Math.Clamp(_index, 0, prefs.Packs.Count - 1) : 0;
        if (correction == null && prefs.Packs[index].Entries.Count == 0 && prefs.Packs.Count > 1) index = 1;
        Browse(index);
        if (correction != null)
        {
            var owner = Pack.Entries.FirstOrDefault(x => x.Aliases.Contains(correction, StringComparer.OrdinalIgnoreCase));
            Edit(owner, false);
            _fromHistory = true;
            if (owner == null) Aliases.Text = correction;
            Display.Focus();
        }
    }

    internal bool GoBack()
    {
        if (Editor.Visibility != Visibility.Visible) return false;
        if (Probing) { CancelProbe(); return true; }
        if (Practice.Visibility == Visibility.Visible) { Mode(false); return true; }
        Browse(_index);
        return true;
    }

    private void Browse(int index)
    {
        _animation.Stop();
        TermPreview.Clear();
        _samples.Clear();
        Heard.Text = Outcome.Text = "";
        Heard.ToolTip = Outcome.ToolTip = null;
        Pronounce.Visibility = Visibility.Collapsed;
        _index = index;
        Title.Text = Pack.Name;
        PackActions.Visibility = SearchBar.Visibility = Table.Visibility = FinishButton.Visibility = Visibility.Visible;
        Editor.Visibility = EditorActions.Visibility = Visibility.Collapsed;
        Message.Margin = new Thickness(0, 0, 108, 0);
        Sidebar.IsEnabled = true;
        RemoveLibrary.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        EnabledBox.IsChecked = Pack.Enabled;
        ExportButton.IsEnabled = Pack.Entries.Count > 0;
        Packs.Children.Clear();
        for (int i = 0; i < _prefs.Packs.Count; i++)
        {
            var pack = _prefs.Packs[i];
            var row = new Grid { Width = 119 };
            row.Children.Add(new TextBlock
            {
                Text = pack.Name, MaxWidth = 104, HorizontalAlignment = HorizontalAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis
            });
            row.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7, Height = 7, HorizontalAlignment = HorizontalAlignment.Right,
                Fill = Captions.GlyphCache.ColorBrush(pack.Enabled ? "#24B68E" : "#C6CDE0")
            });
            var button = new Button
            {
                Content = row, Height = 40, Margin = new Thickness(0, 2, 0, 2), Tag = i,
                Background = index == i ? Brushes.White : Brushes.Transparent,
                Foreground = (Brush)FindResource(index == i ? "Accent" : "Ink"),
                FontWeight = index == i ? FontWeights.SemiBold : FontWeights.Normal,
                ToolTip = $"{pack.Name} · {pack.Entries.Count} 词 · {(pack.Enabled ? "已启用" : "已停用")}"
            };
            System.Windows.Automation.AutomationProperties.SetName(button, pack.Name);
            button.Click += (_, _) => Browse((int)button.Tag);
            Packs.Children.Add(button);
        }
        Query.Clear();
        RefreshTable();
        var count = _prefs.Packs.Where(p => p.Enabled).Sum(p => p.Entries.Count);
        bool bias = _prefs.Accurate && ModelCatalog.Resolve(_prefs.ModelId).BuiltIn;
        string hint = bias ? "下次开始识别时生效" : "可用拼音和录音，解码加权需内置模型与多候选";
        try
        {
            if (bias && Audio.SpeechDecoder.Installed && new Lexicon(_prefs.Packs).Skipped is > 0 and var skipped)
                hint = $"{skipped} 条读法不支持或超过增强上限，已保留文本纠正";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { hint = "请检查识别模型文件"; }
        Note(Pack.Enabled ? $"共启用 {count} 词  ·  {hint}" : "当前词库已停用。勾选右上角「启用」后，下次识别时生效。");
    }

    private void Note(string text, bool error = false)
    {
        Message.Text = text;
        Message.ToolTip = text;
        Message.Foreground = error ? Captions.GlyphCache.ColorBrush("#B33836") : (Brush)FindResource("Muted");
    }

    private void Filter(object sender, TextChangedEventArgs e) => RefreshTable();
    private void ClearIssue(object sender, TextChangedEventArgs e)
    {
        if (Message != null && Message.Foreground != FindResource("Muted")) Note("");
    }
    private void RefreshTable()
    {
        var query = Query.Text.Trim();
        var shown = Pack.Entries.Where(t => t.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
            || t.AliasLabel.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        Rows.ItemsSource = shown;
        HeaderEnd.Width = new GridLength(57 + (shown.Length > 5 ? SystemParameters.VerticalScrollBarWidth : 0));
        Empty.Visibility = shown.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = query.Length == 0 ? "收藏常用人名、术语或网络用语\n也可以在本次记录中选词添加" : "没有匹配的词条";
    }

    private void ChangePack(WordPack pack)
    {
        var copy = _prefs.Packs.ToList();
        copy[_index] = pack;
        Commit(copy, _index);
    }

    private void Commit(List<WordPack> copy, int index)
    {
        WordPack.ValidateLibrary(copy);
        if (_prefs.Voices.Count > 0) _prefs.Voices = LocalVoices.Clean(copy, _prefs.Voices);
        _prefs.Packs = copy;
        _prefs.Corrections = "";
        Edited?.Invoke();
        Browse(index);
    }

    private void TogglePack(object sender, RoutedEventArgs e) => ChangePack(Pack with { Enabled = EnabledBox.IsChecked == true });
    private void AddPack(object sender, RoutedEventArgs e) => Edit(null, true);
    private void AddTerm(object sender, RoutedEventArgs e) => Edit(null, false);
    private void EditTerm(object sender, RoutedEventArgs e) => Edit((Term)((Button)sender).DataContext, false);

    private void Edit(Term? term, bool pack)
    {
        _fromHistory = false;
        _creatingPack = pack;
        _original = term;
        Sidebar.IsEnabled = false;
        PackActions.Visibility = SearchBar.Visibility = Table.Visibility = FinishButton.Visibility = Visibility.Collapsed;
        Editor.Visibility = EditorActions.Visibility = Visibility.Visible;
        Reading.Visibility = Details.Visibility = pack ? Visibility.Collapsed : Visibility.Visible;
        RemoveEntry.Visibility = term == null ? Visibility.Collapsed : Visibility.Visible;
        Title.Text = pack ? "新建词库" : (term == null ? "添加词条" : "编辑词条") + "   /   " + Pack.Name;
        NameLabel.Text = pack ? "词库名称" : "显示词";
        Display.Tag = pack ? "例如，游戏术语" : "例如 GitHub";
        Display.MaxLength = pack ? 24 : 48;
        Display.Text = term?.Text ?? "";
        Aliases.Text = term == null ? "" : string.Join(" | ", term.Aliases);
        Spoken.Text = term?.Spoken ?? "";
        Pinyin.Text = term?.Pinyin ?? "";
        Standalone.Text = term?.Standalone ?? "";
        Fuzzy.IsChecked = term?.Fuzzy == true;
        _samples = term == null ? [] : [.._prefs.Voices.GetValueOrDefault(LocalVoices.Key(Pack.Name, term.Text)) ?? []];
        Pronounce.Visibility = pack ? Visibility.Collapsed : Visibility.Visible;
        Mode(false);
        Strength.SelectedIndex = term?.Boost ?? 1;
        TermEffect.SelectedIndex = (int)(term?.Effect ?? WordEffect.None);
        EffectTip.Text = _prefs.WordEffects ? "多种读法用 | 分隔。拼音、录音和仅限独立短句的纠正在「发音与试读」。" :
            "当前仅预览效果。可在「外观与动效」中开启词条与重音效果。";
        PreviewEntry(false);
        Message.Margin = new Thickness(0, 0, 222, 0);
        Note(pack ? "新词库默认启用，所有词条保存在本机。" : Pack.Enabled ? "仅在本机保存，下次开始识别时生效。" : "这个词库已停用，启用后才会生效。");
        Display.Focus();
    }

    private void Replay(object sender, RoutedEventArgs e) => PreviewEntry(true);

    private void PreviewEntry(bool animate)
    {
        if (_creatingPack || Editor.Visibility != Visibility.Visible) return;
        _animation.Stop();
        TermPreview.Clear();
        var settings = new Preferences { StyleId = _prefs.StyleId, Hold = 5, Size = 26 };
        CaptionPaint.From(_prefs).Apply(settings);
        TermPreview.Configure(settings, 0);
        string text = Display.Text.Trim();
        if (!WordPack.Plain(text, 48)) text = "VoxFloat";
        var graphemes = StringInfo.ParseCombiningCharacters(text);
        if (graphemes.Length > 12) text = text[..graphemes[11]] + "…";
        var effect = (WordEffect)Math.Max(0, TermEffect.SelectedIndex);
        TermPreview.Feed(new(text, true, [new(0, text.Length, effect)]), 0);
        if (!animate) { TermPreview.Frame(1.1); return; }
        _time.Restart();
        _animation.Start();
    }

    private void SaveEntry(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_creatingPack)
            {
                Commit([.._prefs.Packs, new WordPack(Display.Text.Trim(), true, [])], _prefs.Packs.Count);
                return;
            }
            if (Probing) return;
            var entry = Draft();
            var entries = Pack.Entries.ToList();
            if (_fromHistory && _original == null && entries.FindIndex(t =>
                t.Text.Equals(entry.Text, StringComparison.OrdinalIgnoreCase)) is >= 0 and var existing)
            {
                // An additional correction must not reset a customized term's effect or weight.
                var term = entries[existing];
                entries[existing] = term.WithAliasesFrom(entry);
                SaveDraft(entries, term.Text, true);
                Note($"已补充「{term.Text}」的别名，保留原有读法和效果。");
                return;
            }
            if (_original == null) entries.Insert(0, entry);
            else entries[entries.IndexOf(_original)] = entry;
            SaveDraft(entries, entry.Text, false);
        }
        catch (InvalidDataException ex) { Note(ex.Message, true); }
    }

    private bool Confirm(string text) => MessageBox.Show(Window.GetWindow(this), text, "浮言 · 词库",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void RemoveTerm(object sender, RoutedEventArgs e)
    {
        if (_original != null && Confirm($"从当前词库中删除「{_original.Text}」？"))
            ChangePack(Pack with { Entries = Pack.Entries.Where(x => x != _original).ToList() });
    }

    private void RemovePack(object sender, RoutedEventArgs e)
    {
        if (_index == 0 || !Confirm($"删除「{Pack.Name}」及其中的全部 {Pack.Entries.Count} 个词条？")) return;
        Commit(_prefs.Packs.Where((_, i) => i != _index).ToList(), 0);
    }

    private void ImportPack(object sender, RoutedEventArgs e)
    {
        var select = new OpenFileDialog { Title = "导入词库", Filter = "词库文件|*.txt;*.csv;*.json" };
        if (select.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var incoming = PackFile.Read(select.FileName);
            var (copy, index) = PackFile.Merge(_prefs.Packs, incoming);
            int added = copy[index].Entries.Count - (index < _prefs.Packs.Count ? _prefs.Packs[index].Entries.Count : 0);
            if (index < _prefs.Packs.Count && !Confirm($"将「{incoming.Name}」合并至同名词库？\n新增 {added} 个词条，已有词条补充别名、拼音和独立短句。")) return;
            Commit(copy, index);
            Note($"已导入「{incoming.Name}」 · 新增 {added} 个词条");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        { Note(ex is InvalidDataException ? ex.Message : "无法读取文件，请检查 UTF-8 编码和权限。", true); }
    }

    private void ExportPack(object sender, RoutedEventArgs e)
    {
        var file = string.Concat(Pack.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        var dialog = new SaveFileDialog { FileName = file + ".json", Title = "导出当前词库", Filter = "VoxFloat 词库|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, PackFile.Export(Pack)); Note("已导出当前词库。"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Note("无法导出词库，请选择可写的目录。", true); }
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        if (Probing) { CancelProbe(); return; }
        Browse(_index);
    }
    private void Finish(object sender, RoutedEventArgs e) => Done?.Invoke();
}
