using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace VoxFloat.Audio.Cloud;

internal sealed class QwenProvider : ICloudProvider
{
    public const string Model = "qwen-audio-3.1-asr-flash-streaming";
    public string Id => Model;
    public string CredentialId => "aliyun-beijing";
    public string Name => "千问 Audio 3.1 · Flash";
    public string Location => "阿里云百炼 · 北京";
    private static readonly Uri Endpoint = new("wss://dashscope.aliyuncs.com/api-ws/v1/inference");

    public async Task<ICloudStream> ConnectAsync(string key, CloudRequest request, CancellationToken cancel)
    {
        if (!CloudCredentials.IsValid(key)) throw new CloudError("请在「模型」中保存有效的 API Key。");
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(10);
        socket.Options.SetRequestHeader("Authorization", "Bearer " + key);
        var stream = new QwenStream(socket, Guid.NewGuid().ToString("D"));
        try
        {
            await socket.ConnectAsync(Endpoint, cancel).ConfigureAwait(false);
            await stream.StartAsync(request, cancel).ConfigureAwait(false);
            return stream;
        }
        catch (Exception error)
        {
            var status = socket.HttpStatusCode;
            stream.Dispose();
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw QwenStream.Failure("InvalidApiKey");
            if (status == HttpStatusCode.TooManyRequests) throw QwenStream.Failure("Throttling");
            throw CloudError.From(error);
        }
    }
}

// DashScope duplex protocol. One task per socket keeps late fragments isolated across consent boundaries.
internal sealed class QwenStream(WebSocket socket, string taskId) : ICloudStream
{
    private readonly byte[] _buffer = new byte[8192];
    private const int MaxResponseBytes = 1024 * 1024;
    public long InputTokens { get; private set; }
    public long OutputTokens { get; private set; }

    private ValueTask Command(string action, object payload, CancellationToken cancel)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(new
        {
            header = new { action, task_id = taskId, streaming = "duplex" }, payload
        });
        return socket.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, cancel);
    }

    internal async Task StartAsync(CloudRequest request, CancellationToken cancel)
    {
        var parameters = new Dictionary<string, object>
        {
            ["format"] = "pcm", ["sample_rate"] = 16000, ["heartbeat"] = true,
            ["max_sentence_silence"] = Math.Clamp(request.PauseMs, 200, 6000),
            ["vad_model"] = request.NearField ? "near_meeting_16k" : "far_field_meeting_16k",
            ["multi_threshold_mode_enabled"] = true
        };
        // A long local phrase should never invalidate an entire recognition request.
        var vocabulary = request.Hotwords.Where(t => t.Key.All(char.IsAscii)
                ? t.Key.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 7
                : t.Key.Length <= 15)
            .ToDictionary(t => t.Key, t => t.Value > 1 ? 4 : 2);
        if (vocabulary.Count > 0) parameters["vocabulary"] = vocabulary;
        await Command("run-task", new
        {
            task_group = "audio", task = "asr", function = "recognition", model = QwenProvider.Model,
            parameters, input = new { }
        }, cancel).ConfigureAwait(false);
        using var started = await ReadAsync(cancel).ConfigureAwait(false);
        if (EventName(started) != "task-started") throw Failure(null);
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> pcm16, CancellationToken cancel) =>
        socket.SendAsync(pcm16, WebSocketMessageType.Binary, true, cancel);

    public Task FinishAsync(CancellationToken cancel) =>
        Command("finish-task", new { input = new { } }, cancel).AsTask();

    public async Task ReceiveAsync(Action<CloudSentence> update, CancellationToken cancel)
    {
        // The heartbeat option keeps reporting during silence. Transport pings alone
        // don't establish that the ASR task is still consuming audio.
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        while (true)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(45));
            using var message = await ReadAsync(idle.Token).ConfigureAwait(false);
            var name = EventName(message);
            var payload = message.RootElement.GetProperty("payload");
            // Counts are cumulative within a task; intermediate counts must not be added.
            if (payload.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (usage.TryGetProperty("input_tokens", out var input) && input.TryGetInt64(out var i)) InputTokens = i;
                if (usage.TryGetProperty("output_tokens", out var output) && output.TryGetInt64(out var o)) OutputTokens = o;
            }
            if (name == "task-finished") return;
            if (name != "result-generated") continue;
            var result = payload.GetProperty("output");
            if (result.TryGetProperty("sentence", out var sentence) && Parse(sentence) is { } parsed) update(parsed);
        }
    }

    private async Task<JsonDocument> ReadAsync(CancellationToken cancel)
    {
        using var frame = new MemoryStream();
        while (true)
        {
            var part = await socket.ReceiveAsync(_buffer.AsMemory(), cancel).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close) throw new CloudError("云端连接已中断。");
            if (part.MessageType != WebSocketMessageType.Text || frame.Length + part.Count > MaxResponseBytes)
                throw Failure(null);
            frame.Write(_buffer, 0, part.Count);
            if (part.EndOfMessage) return JsonDocument.Parse(frame.GetBuffer().AsMemory(0, (int)frame.Length));
        }
    }

    private string EventName(JsonDocument message)
    {
        var header = message.RootElement.GetProperty("header");
        var name = header.GetProperty("event").GetString();
        if (name == "task-failed")
            throw Failure(header.TryGetProperty("error_code", out var code) ? code.GetString() : null);
        if (header.GetProperty("task_id").GetString() != taskId) throw Failure(null);
        return name ?? "";
    }

    internal static CloudError Failure(string? code) => code switch
    {
        "InvalidApiKey" or "AccessDenied" or "Forbidden" or "Unauthorized" or "InvalidAccessKeyId" =>
            new("千问鉴权失败，请检查北京地域的密钥和模型权限。"),
        "Throttling" or "Throttling.RateQuota" or "TooManyRequests" =>
            new("千问请求过于频繁，请稍后重试。"),
        "Arrearage" or "AllocationQuota.FreeTierOnly" or "QuotaExhausted" =>
            new("千问额度不足，请检查账户余额和免费额度。"),
        "ModelNotFound" or "ModelAccessDenied" or "InvalidModel" =>
            new("当前业务空间无法使用千问 3.1，请检查模型授权。"),
        "InvalidParameter" or "InvalidParameter.InvalidInput" or "InvalidRequest" =>
            new("千问不接受当前参数，请检查模型支持情况或关闭热词后重试。"),
        _ => new("千问未能完成识别，请检查服务状态和模型权限。")
    };

    // DashScope may return a duplicate compatibility payload and a stash preview of the next
    // sentence. Only the canonical sentence belongs to this revision.
    internal static CloudSentence? Parse(JsonElement s)
    {
        static bool Flag(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        static string Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        static int Ms(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : -1;
        if (Flag(s, "heartbeat")) return null;
        int id = s.GetProperty("sentence_id").GetInt32();
        var words = new List<CloudWord>();
        if (s.TryGetProperty("words", out var tokens) && tokens.ValueKind == JsonValueKind.Array)
            foreach (var word in tokens.EnumerateArray())
                words.Add(new(Text(word, "text") + Text(word, "punctuation"), Flag(word, "fixed"),
                    Ms(word, "begin_time"), Ms(word, "end_time")));
        return new(id, Text(s, "text"), Flag(s, "sentence_end"), words.ToArray());
    }

    public void Dispose() => socket.Dispose();
}
