using System.Net.Http;
using System.Net.WebSockets;
using VoxFloat.Vocabulary;

namespace VoxFloat.Audio.Cloud;

// Only the selected provider sees the key. Model IDs from settings never become URLs.
internal interface ICloudProvider
{
    string Id { get; }
    string CredentialId { get; }
    string Name { get; }
    string Location { get; }
    Task<ICloudStream> ConnectAsync(string key, CloudRequest request, CancellationToken cancel);
}

internal interface ICloudStream : IDisposable
{
    // Optional cumulative counters, read once after the receiver has stopped.
    long InputTokens => 0;
    long OutputTokens => 0;
    // One sender, one receiver. Receive completes only after the provider acknowledges Finish.
    Task ReceiveAsync(Action<CloudSentence> update, CancellationToken cancel);
    ValueTask SendAsync(ReadOnlyMemory<byte> pcm16, CancellationToken cancel);
    Task FinishAsync(CancellationToken cancel);
}

internal sealed record CloudRequest(int PauseMs, bool NearField, IReadOnlyDictionary<string, int> Hotwords)
{
    internal static CloudRequest Create(SpeechOptions options, bool microphone, bool sendTerms)
    {
        Dictionary<string, int> hotwords = new(StringComparer.OrdinalIgnoreCase);
        if (sendTerms && options.Vocabulary is { } lexicon)
        {
            // Only explicitly boosted display words. Never send corrections, aliases or voice samples.
            foreach (var term in lexicon.Terms.Values.Where(t => t.Boost > 0)
                         .OrderByDescending(t => t.Boost).Take(Lexicon.MaxBoosted))
                hotwords.TryAdd(term.Text, term.Boost);
        }
        return new((int)Math.Round(options.PauseSeconds * 1000), microphone, hotwords);
    }
}

internal sealed record CloudSelection(ICloudProvider Provider, bool SendTerms, bool Fallback);

internal readonly record struct CloudUsage(long Samples, long InputTokens, long OutputTokens)
{
    public TimeSpan Duration => TimeSpan.FromSeconds(Samples / 16000d);
}

internal static class CloudCatalog
{
    public static readonly IReadOnlyList<ICloudProvider> Providers = [new QwenProvider()];
    public static ICloudProvider? Find(string? id) => Providers.FirstOrDefault(p => p.Id == id);

    // Test a real task with a short block of zeroes. No device capture or private vocabulary.
    public static async Task ProbeAsync(ICloudProvider provider, string key, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        using var stream = await provider.ConnectAsync(key, CloudRequest.Create(new(), true, false), ct).ConfigureAwait(false);
        var receive = stream.ReceiveAsync(_ => { }, ct);
        try
        {
            await stream.SendAsync(new byte[3200], ct).ConfigureAwait(false);
            await stream.FinishAsync(ct).ConfigureAwait(false);
            await receive.ConfigureAwait(false);
        }
        finally
        {
            timeout.Cancel();
            try { await receive.ConfigureAwait(false); } catch { /* Observe a secondary disconnect. */ }
        }
    }
}

// Never show exception strings, provider payloads or headers in UI, tray or logs.
internal sealed class CloudError(string message) : Exception(message)
{
    public static CloudError From(Exception e) => e switch
    {
        CloudError known => known,
        OperationCanceledException or TimeoutException => new("云端响应超时，请检查网络。"),
        System.ComponentModel.Win32Exception or InvalidDataException => new("无法访问 Windows 凭据，请检查账户权限或重新保存密钥。"),
        WebSocketException or HttpRequestException => new("无法连接云端，请检查网络和服务地域。"),
        _ => new("云端响应异常，请重试或切回本地。")
    };
}
