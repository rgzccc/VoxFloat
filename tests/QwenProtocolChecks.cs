using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using VoxFloat.Audio;
using VoxFloat.Audio.Cloud;
using VoxFloat.Vocabulary;

internal static class QwenProtocolChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Qwen protocol: " + message);
    }

    internal static void Run()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task.Run(() => Verify(timeout.Token)).GetAwaiter().GetResult();
        Console.WriteLine("PASS: offline Qwen duplex audio, opt-in vocabulary, revisions, usage and safe errors");
    }

    private static async Task Verify(CancellationToken cancel)
    {
        var words = new Lexicon([new WordPack("test", true,
            [new("VoxFloat", ["private-alias"], "private-reading", 2), new("API", []), new("private-local", [], Boost: 0),
             new("private-one two three four five six seven eight", []), new("private-长词超过十五个字符只在本机纠正", [])])],
            accurate: false);
        var options = new SpeechOptions(PauseSeconds: .73, Vocabulary: words, Hotwords: "private-bias",
            Voices: [("private-voice", "private-template")]);
        foreach (bool share in new[] { false, true })
        {
            var socket = new ReplaySocket();
            using var stream = new QwenStream(socket, "current");
            var start = stream.StartAsync(CloudRequest.Create(options, microphone: !share, sendTerms: share), cancel);
            Check(!start.IsCompleted && socket.Sent.Count == 1, "wait for task-started before returning");
            var run = socket.Command(0, "run-task");
            Check(run.GetProperty("model").GetString() == "qwen-audio-3.1-asr-flash-streaming" &&
                run.GetProperty("task_group").GetString() == "audio" && run.GetProperty("task").GetString() == "asr" &&
                run.GetProperty("function").GetString() == "recognition", "model and task");
            var p = run.GetProperty("parameters");
            Check(p.GetProperty("format").GetString() == "pcm" && p.GetProperty("sample_rate").GetInt32() == 16000 &&
                p.GetProperty("heartbeat").GetBoolean() && p.GetProperty("max_sentence_silence").GetInt32() == 730 &&
                p.GetProperty("vad_model").GetString() == (share ? "far_field_meeting_16k" : "near_meeting_16k"),
                "PCM format, pause and source");
            Check(!run.GetRawText().Contains("private-") && p.TryGetProperty("vocabulary", out _) == share,
                "no local-only data, explicit vocabulary consent");
            if (share)
            {
                var terms = p.GetProperty("vocabulary");
                Check(terms.EnumerateObject().Count() == 2 && terms.GetProperty("VoxFloat").GetInt32() == 4 &&
                    terms.GetProperty("API").GetInt32() == 2, "boosted display text and weights");
            }

            socket.Reply("task-started");
            await start;
            List<CloudSentence> updates = [];
            var receive = stream.ReceiveAsync(updates.Add, cancel);
            byte[] pcm = [0, 128, 255, 127, 0, 0];
            await stream.SendAsync(pcm, cancel);
            Check(socket.Sent[1].Type == WebSocketMessageType.Binary && socket.Sent[1].Bytes.SequenceEqual(pcm),
                "raw bytes preserved");
            socket.Reply("result-generated", """{"output":{"sentence":{"heartbeat":true}}}""");
            socket.Reply("result-generated", """
                {"output":{"sentence":{"sentence_id":7,"text":"在"},
                 "output":{"sentence":{"sentence_id":7,"text":"在"}}},"usage":{"input_tokens":5,"output_tokens":1}}
                """);
            await stream.FinishAsync(cancel);
            Check(socket.Sent.Count == 3 && !socket.Command(2, "finish-task").GetProperty("input").EnumerateObject().Any()
                && !receive.IsCompleted, "finish command still awaits final recognition and acknowledgement");
            socket.Reply("result-generated", """
                {"output":{"sentence":{"sentence_id":7,"text":"再见！","sentence_end":true,"stash":{"text":"下一句"},
                 "words":[{"text":"再见","punctuation":"！","fixed":true,"begin_time":60,"end_time":510}]}}}
                """);
            socket.Reply("task-finished", """{"usage":{"input_tokens":9,"output_tokens":3}}""");
            await receive;
            Check(updates is [CloudSentence(7, "在", false, []),
                CloudSentence(7, "再见！", true, [CloudWord("再见！", true, 60, 510)])],
                "canonical revisions only, no heartbeat, duplicate or stash");
            Check(stream.InputTokens == 9 && stream.OutputTokens == 3, "cumulative token counts");
        }

        foreach (var (name, id, code, started) in new[] { ("task-started", "private-other", "", false),
            ("result-generated", "current", "", false), ("task-failed", "current", "InvalidApiKey", false),
            ("task-failed", "current", "private-unknown", true), ("task-finished", "private-other", "", true) })
        {
            var socket = new ReplaySocket();
            using var stream = new QwenStream(socket, "current");
            if (started) socket.Reply("task-started");
            socket.Reply(name, id: id, code: code);
            try
            {
                await stream.StartAsync(CloudRequest.Create(options, true, false), cancel);
                if (started) await stream.ReceiveAsync(_ => throw new Exception("Unexpected revision"), cancel);
                throw new Exception("Unexpected protocol response accepted");
            }
            catch (CloudError error)
            {
                Check(!error.ToString().Contains("private-") && (code != "InvalidApiKey" || error.Message.Contains("鉴权")),
                    "safe protocol errors");
            }
        }
        Check(!CloudError.From(new WebSocketException("private-header")).ToString().Contains("private-"),
            "transport details suppressed");
    }

    private sealed class ReplaySocket : WebSocket
    {
        private readonly Channel<(byte[] Bytes, bool End)> _parts = Channel.CreateUnbounded<(byte[], bool)>();
        public List<(WebSocketMessageType Type, byte[] Bytes)> Sent { get; } = [];

        public JsonElement Command(int index, string action)
        {
            var (type, bytes) = Sent[index];
            var data = JsonSerializer.Deserialize<JsonElement>(bytes);
            var header = data.GetProperty("header");
            Check(type == WebSocketMessageType.Text && header.GetProperty("action").GetString() == action &&
                header.GetProperty("task_id").GetString() == "current" &&
                header.GetProperty("streaming").GetString() == "duplex", action);
            return data.GetProperty("payload");
        }

        public void Reply(string name, string payload = "{}", string id = "current", string code = "")
        {
            var header = JsonSerializer.Serialize(new { @event = name, task_id = id, error_code = code,
                error_message = code == "" ? null : "private-server-message" });
            var data = Encoding.UTF8.GetBytes($"{{\"header\":{header},\"payload\":{payload}}}");
            int split = Array.FindIndex(data, b => b >= 128) + 1; // Split inside a UTF-8 character where possible.
            if (split == 0) split = data.Length / 2;
            _parts.Writer.TryWrite((data[..split], false));
            _parts.Writer.TryWrite((data[split..], true));
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancel)
        {
            var (bytes, end) = await _parts.Reader.ReadAsync(cancel);
            bytes.AsSpan().CopyTo(buffer.AsSpan());
            return new(bytes.Length, WebSocketMessageType.Text, end);
        }

        public override Task SendAsync(ArraySegment<byte> bytes, WebSocketMessageType type, bool end, CancellationToken cancel)
        {
            Check(end, "complete outgoing frame");
            Sent.Add((type, bytes.ToArray()));
            return Task.CompletedTask;
        }

        public override WebSocketState State => WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() => Dispose();
        public override void Dispose() => _parts.Writer.TryComplete();
        public override Task CloseAsync(WebSocketCloseStatus status, string? reason, CancellationToken cancel) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? reason, CancellationToken cancel) => Task.CompletedTask;
    }
}
