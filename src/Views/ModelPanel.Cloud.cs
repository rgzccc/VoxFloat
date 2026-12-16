using System.ComponentModel;
using VoxFloat.Audio;
using VoxFloat.Audio.Cloud;

namespace VoxFloat.Views;

public partial class ModelPanel
{
    private CancellationTokenSource? _testing;
    private bool _transition, _hasKey, _resume;
    internal void CancelResume() => _resume = false;
    private ICloudProvider Selected => (ICloudProvider)Provider.SelectedItem;
    private bool OnlinePage => CloudTab.IsChecked == true;
    internal Func<string, bool> HasKey { get; set; } = CloudCredentials.Exists;
    internal (string Id, CloudUsage Usage)? LastUsage { get; set; }
    internal Func<Task>? StopForSwitch { get; set; }
    internal Action? ResumeAfterSwitch { get; set; }

    private void ClearEntry()
    {
        _testing?.Cancel();
        KeyInput.Clear();
    }

    private void SelectProvider(object sender, SelectionChangedEventArgs e)
    {
        if (Provider.SelectedItem == null) return;
        ClearEntry();
        RenderMode();
        ShowHint();
    }

    private void TabChanged(object sender, RoutedEventArgs e)
    {
        if (Provider.SelectedItem == null) return;
        ClearEntry();
        RenderMode();
        ShowHint();
    }

    private void ShowHint()
    {
        if (Listening()) Message("切换识别方式会先结束当前句，再继续识别。房间共享将关闭。");
        else if (OnlinePage) Message(_hasKey ? "已保存的密钥不会回显。替换时请重新验证。" : "输入对应地域的 API Key，验证通过后才能启用。");
        else Message(_prefs.Cloud != null ? "当前仍使用云端。点「使用本地」切回离线识别。" : "首次下载需要联网，安装后可离线识别。");
    }

    private void RenderMode()
    {
        var current = _prefs.Cloud;
        CurrentEngine.Text = "当前  ·  " + (current == null
            ? "本地  /  " + ModelCatalog.Resolve(_prefs.ModelId).Name
            : "云端  /  " + current.Name);
        LocalPage.Visibility = OnlinePage ? Visibility.Collapsed : Visibility.Visible;
        CloudPage.Visibility = OnlinePage ? Visibility.Visible : Visibility.Collapsed;
        LocalTab.IsEnabled = CloudTab.IsEnabled = Provider.IsEnabled = !Working;
        DoneButton.IsEnabled = !_transition;
        bool change = OnlinePage ? Selected != current : current != null;
        ApplyMode.Visibility = change ? Visibility.Visible : Visibility.Collapsed;
        ApplyMode.Content = (OnlinePage ? "使用云端" : "使用本地") + (Listening() ? "并继续" : "");
        DoneButton.Style = (Style)FindResource(change ? "SoftButton" : "PrimaryButton");
        DoneButton.Content = change ? "返回" : "完成";
        if (!OnlinePage)
        {
            ApplyMode.IsEnabled = !Working && (ModelCatalog.Resolve(_prefs.ModelId).Installed || SpeechDecoder.Installed);
            return;
        }
        Location.Text = Selected.Location;
        UsageNote.Text = "实时转写  ·  按用量计费";
        if (LastUsage is { } last && last.Id == Selected.Id)
        {
            var time = last.Usage.Duration;
            UsageNote.Text = $"上次上传 {(int)time.TotalMinutes} 分 {time.Seconds:D2} 秒";
            if (last.Usage.InputTokens > 0)
                UsageNote.Text += $"  ·  {last.Usage.InputTokens + last.Usage.OutputTokens:N0} Token";
        }
        UsageNote.ToolTip = "仅统计上次识别发送的音频和服务返回的用量。费用以服务商账单为准。";
        Provider.ToolTip = Selected.Id;
        bool vault = true;
        try { _hasKey = HasKey(Selected.CredentialId); }
        catch (Win32Exception) { _hasKey = vault = false; }
        KeyState.Text = !vault ? "凭据不可用" : _hasKey ? "已安全保存" : "未配置";
        KeyHint.Text = _hasKey ? "已配置 · 输入新密钥即可替换" : "粘贴 API Key";
        ForgetKey.Visibility = _hasKey ? Visibility.Visible : Visibility.Collapsed;
        bool active = Listening() && current != null;
        ForgetKey.IsEnabled = !Working && !active;
        KeyInput.IsEnabled = !Working && !active && vault;
        SendTerms.IsEnabled = Fallback.IsEnabled = !Working && !active;
        CloudNotice.Text = $"云端识别会将所选音源（{(_prefs.SystemAudio ? "系统声音" : "麦克风")}）实时发送至{Selected.Location}。"
            + "隐藏字幕或最小化不会停止上传，请用「停止识别」结束。";
        RefreshActions();
    }

    private void RefreshActions()
    {
        using var input = KeyInput.SecurePassword;
        bool typed = input.Length != 0;
        KeyHint.Visibility = typed ? Visibility.Collapsed : Visibility.Visible;
        Probe.Content = _testing != null ? "正在验证…" : typed ? "验证并保存" : "测试连接";
        Probe.IsEnabled = KeyInput.IsEnabled && (typed || _hasKey);
        ApplyMode.IsEnabled = !Working && (!OnlinePage || _hasKey && !typed);
    }

    private void KeyChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized && OnlinePage) RefreshActions();
    }

    private void CheckKey(object sender, RoutedEventArgs e)
    {
        if (!Working && Probe.IsEnabled) _operation = ValidateAsync();
    }

    private async Task ValidateAsync()
    {
        using var test = new CancellationTokenSource();
        _testing = test;
        RenderMode();
        Message("正在验证连接与模型权限…");
        try
        {
            var selected = Selected;
            var key = KeyInput.Password;
            bool replace = key.Length != 0;
            key = replace ? key.Trim() : CloudCredentials.Read(selected.CredentialId);
            if (!CloudCredentials.IsValid(key)) { Message("密钥格式不正确，请检查后重新输入。", true); return; }
            await CloudCatalog.ProbeAsync(selected, key, test.Token);
            test.Token.ThrowIfCancellationRequested();
            if (replace) CloudCredentials.Save(selected.CredentialId, key);
            Message(replace ? "连接成功，已保存到 Windows 凭据管理器。" : "连接正常，模型可以使用。");
        }
        catch (Exception e)
        {
            if (!test.IsCancellationRequested) Message(CloudError.From(e).Message, true);
        }
        finally
        {
            KeyInput.Clear();
            _testing = null;
            RenderMode();
        }
    }

    private void Forget(object sender, RoutedEventArgs e)
    {
        if (Working || !ForgetKey.IsEnabled) return;
        if (MessageBox.Show(Window.GetWindow(this), "从 Windows 凭据管理器移除此密钥？对应的云端识别将停用。",
            "浮言 · 移除密钥", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            CloudCredentials.Delete(Selected.CredentialId);
            if (_prefs.Cloud?.CredentialId == Selected.CredentialId) _prefs.CloudModelId = "";
            KeyInput.Clear();
            Changed("已移除本机密钥。");
        }
        catch (Win32Exception) { Message("无法移除凭据，请检查 Windows 账户权限。", true); }
    }

    private void CloudSettingsChanged(object sender, RoutedEventArgs e)
    {
        _prefs.CloudTerms = SendTerms.IsChecked == true;
        _prefs.CloudFallback = Fallback.IsChecked == true;
        Edited?.Invoke();
        Message(sender == Fallback
            ? (_prefs.CloudFallback ? "云端连接失败时，将使用所选本地模型。" : "云端连接失败时，将停止识别。")
            : _prefs.CloudTerms ? "下次云端识别会附带已启用的增强词条，不上传录音模板。" : "词库仅在本机用于文字纠正。");
    }

    private async void UseEngine(object sender, RoutedEventArgs e)
    {
        if (Working || !ApplyMode.IsEnabled || ApplyMode.Visibility != Visibility.Visible) return;
        _transition = true;
        _resume = Listening();
        var nextId = OnlinePage ? Selected.Id : "";
        Render();
        try
        {
            if (_resume && StopForSwitch != null)
            {
                Message("正在收尾，切换后继续识别…");
                await StopForSwitch();
                if (Listening()) return;
            }
            _prefs.CloudModelId = nextId;
            Edited?.Invoke();
            if (_resume) ResumeAfterSwitch?.Invoke();
            Done?.Invoke();
        }
        finally { _transition = false; Render(); }
    }
}
