using Microsoft.Win32;
using VoxFloat.Audio;
using VoxFloat.Vocabulary;

namespace VoxFloat.Views;

public partial class VocabularyPanel
{
    internal Func<bool> Listening { get; set; } = () => false;
    private List<string> _samples = [];
    private CancellationTokenSource? _recording;
    private bool _discard;
    internal bool Probing { get; private set; }

    private Term Draft() => new(Display.Text.Trim(), PackFile.SplitAliases(Aliases.Text), Spoken.Text.Trim(),
        Strength.SelectedIndex, (WordEffect)TermEffect.SelectedIndex, Pinyin.Text.Trim(), Standalone.Text.Trim(), Fuzzy.IsChecked == true);

    private void SaveDraft(List<Term> entries, string name, bool merge)
    {
        var copy = _prefs.Packs.ToList();
        copy[_index] = Pack with { Entries = entries };
        WordPack.ValidateLibrary(copy);
        var key = LocalVoices.Key(Pack.Name, name);
        var voices = new Dictionary<string, string[]>(_prefs.Voices);
        if (_original != null) voices.Remove(LocalVoices.Key(Pack.Name, _original.Text));
        string[] existing = merge ? voices.GetValueOrDefault(key) ?? [] : [];
        if (existing.Length + _samples.Count > VoiceProfiles.MaxTemplates)
            throw new InvalidDataException("合并后录音超过 5 次，请先移除部分录音。");
        if (existing.Length + _samples.Count > 0) voices[key] = [..existing, .._samples];
        if (voices.Count > VoiceProfiles.MaxWords) throw new InvalidDataException($"最多为 {VoiceProfiles.MaxWords} 个词保存录音。");
        _prefs.Voices = voices;
        Commit(copy, _index);
    }

    private void SwitchMode(object sender, RoutedEventArgs e) => Mode(Practice.Visibility != Visibility.Visible);

    private void Mode(bool practice)
    {
        Practice.Visibility = practice ? Visibility.Visible : Visibility.Collapsed;
        Basic.Visibility = practice ? Visibility.Collapsed : Visibility.Visible;
        Pronounce.Content = practice ? "‹  词条与效果" : "发音与试读  ›";
        if (!practice) return;
        _animation.Stop();
        var model = ModelCatalog.Resolve(_prefs.ModelId);
        ProbeTitle.Text = "试读  ·  " + (Display.Text.Trim() is { Length: > 0 } t ? t : "请先填显示词");
        ModelHint.Text = model.Name + (_prefs.KeywordDetection && ModelCatalog.Kws.Installed ? "  +  关键词" : "  ·  关键词未开启");
        ModelHint.ToolTip = "可在主界面「模型」中选择主模型或开启关键词检测。";
        Result("可以在保存前单独测试这个词，不进入记录和房间。", "试读后会显示原文、字幕和命中方式");
        Controls();
        Note(Listening() ? "请先停止实时识别，再进行录音和试读。" : "使用已选麦克风，最长 4 秒，再点结束。");
    }

    private void Result(string raw, string outcome)
    {
        Heard.ToolTip = Heard.Text = raw;
        Outcome.ToolTip = Outcome.Text = outcome;
    }

    internal void CancelProbe()
    {
        _discard = true;
        _recording?.Cancel();
    }

    private void Controls()
    {
        ProfileCount.Text = $"个人发音    {_samples.Count} / {VoiceProfiles.MaxTemplates}";
        UndoSample.IsEnabled = !Probing && _samples.Count > 0;
        UndoSample.Visibility = _samples.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EnrollButton.IsEnabled = !Probing && _samples.Count < VoiceProfiles.MaxTemplates;
        ReadButton.IsEnabled = ImportWave.IsEnabled = Pronounce.IsEnabled = !Probing;
        SaveButton.IsEnabled = RemoveEntry.IsEnabled = Rules.IsEnabled = Fuzzy.IsEnabled = !Probing;
        EnrollButton.Content = "录制一次";
        ReadButton.Content = "开始试读";
        SoundLevel.Visibility = Visibility.Collapsed;
    }

    private void Undo(object sender, RoutedEventArgs e)
    {
        if (_samples.Count > 0) _samples.RemoveAt(_samples.Count - 1);
        Controls();
        Result("已移除最近一次录音的特征。", "保存后生效，取消可还原");
    }

    private async void Enroll(object sender, RoutedEventArgs e) => await TryProbe(true);
    private async void ReadAloud(object sender, RoutedEventArgs e) => await TryProbe(false);
    private async void Wave(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "测试本地样音 · 最长 6 秒", Filter = "WAV 文件|*.wav" };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) await TryProbe(false, picker.FileName);
    }

    internal async Task TryProbe(bool enroll, string? file = null)
    {
        if (Probing) { _recording?.Cancel(); return; }
        if (Listening()) { Note("请先停止实时识别，再试读。", true); return; }
        try
        {
            var term = Draft();
            var pack = new WordPack(WordPack.Personal, true, [term]);
            pack.Validate();
            Probing = true;
            _discard = false;
            Controls();
            float[] audio;
            if (file == null)
            {
                using var stop = new CancellationTokenSource();
                _recording = stop;
                var button = enroll ? EnrollButton : ReadButton;
                button.IsEnabled = true;
                button.Content = "结束录音";
                SoundLevel.Value = 0;
                SoundLevel.Visibility = Visibility.Visible;
                Result("正在使用麦克风，最多 4 秒。", $"请自然读一遍「{term.Text}」");
                var progress = new Progress<double>(v => { if (_recording == stop) SoundLevel.Value = Math.Sqrt(v); });
                try { audio = await PronunciationProbe.CaptureAsync(_prefs.InputId, progress, stop.Token); }
                finally { _recording = null; }
            }
            else audio = await Task.Run(() => PronunciationProbe.ReadWave(file));
            if (_discard) return;
            Controls();
            if (enroll)
            {
                var template = VoiceProfiles.Enroll(audio);
                if (_samples.Contains(template)) throw new InvalidDataException("已经录过该样音，请重新读一次。");
                _samples.Add(template);
                Result("已提取发音特征，原始音频不会写入磁盘。", "可以再录一次，或用「开始试读」验证");
            }
            else
            {
                Result("正在本机识别…", "正在比对发音与词库");
                var words = new Lexicon([pack], _prefs.Accurate && ModelCatalog.Resolve(_prefs.ModelId).BuiltIn);
                var options = new SpeechOptions(_prefs.PauseSeconds, _prefs.MaxSeconds, _prefs.Intonation,
                    _prefs.Accurate, words.Hotwords, _prefs.ModelId, _prefs.KeywordDetection, words,
                    _samples.Select(s => (term.Text, s)).ToArray());
                var (raw, output, reason, warning) = await Task.Run(() => Evaluate(audio, options));
                if (_discard) return;
                Result($"原文   {raw}", $"{reason}    ·    {output}");
                if (warning != null) { Note(warning, true); return; }
            }
            Note(Pack.Enabled ? "试读仅验证当前词条。保存后，下次识别生效。" : "当前词库已停用。保存后请在词库页勾选「启用」。");
        }
        catch (Exception ex)
        {
            if (!_discard) { Result("未完成试读", ex.Message); Note(ex.Message, true); }
        }
        finally
        {
            if (_discard) Result("已取消本次录音或试读。", "可以重新开始");
            Probing = false;
            Controls();
        }
    }

    internal static (string Raw, string Text, string Reason, string? Warning) Evaluate(float[] audio, SpeechOptions options)
    {
        List<Transcript> events = [];
        using var decoder = new SpeechDecoder(2, t => { if (t.Final) events.Add(t); }, options);
        decoder.Feed(audio);
        decoder.Finish();
        string raw = string.Join(" ", events.Select(t => t.RawText ?? t.Text));
        string reason = events.FirstOrDefault(t => t.Matched != null).HitReason ?? "未命中";
        return (raw.Length == 0 ? "未识别出文字" : raw, events.Count == 0 ? "无字幕" :
            string.Join(" ", events.Select(t => t.Text)), reason, decoder.Warning);
    }
}
