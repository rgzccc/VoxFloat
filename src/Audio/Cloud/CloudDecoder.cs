using System.Buffers.Binary;

namespace VoxFloat.Audio.Cloud;

/// <summary>Runs on LiveSession's consumer thread. Never block a WASAPI callback with network I/O.</summary>
internal sealed class CloudDecoder : ISpeechDecoder
{
    private readonly CloudSelection _selection;
    private readonly SpeechOptions _options;
    private readonly CloudRequest _request;
    private readonly Action<Transcript> _publish;
    private readonly CancellationToken _stop;
    private readonly Func<string> _readKey;
    private readonly Func<ISpeechDecoder> _localFactory;
    private readonly byte[] _packet = new byte[3200]; // 100 ms at 16 kHz, PCM16 mono
    private int _bytes, _epoch;
    private double _maxSeconds;
    private ICloudStream? _stream;
    private CloudCaptions? _captions;
    private CancellationTokenSource? _reading;
    private Task? _receiver;
    private ISpeechDecoder? _local;
    private bool _finished;
    internal CloudUsage Usage { get; private set; }
    public string? Warning { get; private set; }

    public CloudDecoder(CloudSelection selection, SpeechOptions options, bool microphone,
        Action<Transcript> publish, CancellationToken stop, Func<string> readKey, Func<ISpeechDecoder> localFactory)
    {
        _selection = selection;
        _options = options;
        _request = CloudRequest.Create(options, microphone, selection.SendTerms);
        _publish = publish;
        _stop = stop;
        _readKey = readKey;
        _localFactory = localFactory;
        _maxSeconds = options.MaxSeconds;
        try { Open(0); }
        catch (Exception ex) { Recover(ex); }
    }

    private void Open(int epoch)
    {
        // A stop during connection cancels immediately. After startup the reader stays
        // alive through finish-task so that a final revision isn't lost on normal stop.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        // Keep transitions plus local model cold-start within the eight-second capture queue.
        timeout.CancelAfter(TimeSpan.FromSeconds(epoch == 0 ? 4.5 : 3));
        _stream = _selection.Provider.ConnectAsync(_readKey(), _request, timeout.Token).GetAwaiter().GetResult();
        _epoch = epoch;
        _captions = new(_options, t => _publish(t with { CaptureEpoch = epoch }));
        _captions.SetMaxSeconds(_maxSeconds);
        _reading = new();
        _receiver = _stream.ReceiveAsync(_captions.Update, _reading.Token);
    }

    public void SetMaxSeconds(double seconds)
    {
        _maxSeconds = seconds;
        _captions?.SetMaxSeconds(seconds);
        _local?.SetMaxSeconds(seconds);
    }

    public void Feed(float[] samples) => FeedCaptured(samples, _epoch);

    public void FeedCaptured(float[] samples, int epoch)
    {
        if (_finished) return;
        if (_local == null)
        {
            int pending = epoch == _epoch ? _bytes / 2 : 0;
            int sent = 0;
            try
            {
                if (_epoch != epoch)
                {
                    // Never allow stale audio/context into a newly shared room utterance.
                    Drain(2);
                    CloseStream();
                    Open(epoch);
                }
                if (_receiver!.IsCompleted)
                {
                    _receiver.GetAwaiter().GetResult();
                    throw new CloudError("云端提前结束了识别。");
                }
                for (int i = 0; i < samples.Length; i++)
                {
                    short pcm = (short)Math.Clamp((int)MathF.Round(samples[i] * 32768), -32768, 32767);
                    BinaryPrimitives.WriteInt16LittleEndian(_packet.AsSpan(_bytes), pcm);
                    _bytes += 2;
                    if (_bytes != _packet.Length) continue;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    SendPacket(timeout.Token);
                    sent = i + 1;
                    pending = 0;
                }
                return;
            }
            catch (Exception ex)
            {
                // Replay only unsent samples from this epoch, including an incomplete
                // packet carried over from the previous callback.
                Recover(ex);
                if (pending != 0 || sent != 0)
                {
                    var remaining = new float[pending + samples.Length - sent];
                    for (int i = 0; i < pending; i++)
                        remaining[i] = BinaryPrimitives.ReadInt16LittleEndian(_packet.AsSpan(i * 2)) / 32768f;
                    samples.AsSpan(sent).CopyTo(remaining.AsSpan(pending));
                    samples = remaining;
                }
            }
        }
        _epoch = epoch;
        _local!.FeedCaptured(samples, epoch);
    }

    private void SendPacket(CancellationToken cancel)
    {
        var send = _stream!.SendAsync(_packet.AsMemory(0, _bytes), cancel);
        if (send.IsCompletedSuccessfully) send.GetAwaiter().GetResult();
        else send.AsTask().GetAwaiter().GetResult();
        Usage = Usage with { Samples = Usage.Samples + _bytes / 2 };
        _bytes = 0;
    }

    private void Drain(int seconds)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        if (_bytes > 0) SendPacket(timeout.Token);
        _stream!.FinishAsync(timeout.Token).GetAwaiter().GetResult();
        _receiver!.WaitAsync(timeout.Token).GetAwaiter().GetResult();
    }

    private void Recover(Exception ex)
    {
        CloseStream();
        _stop.ThrowIfCancellationRequested();
        var error = CloudError.From(ex);
        if (!_selection.Fallback) throw error;
        _local = _localFactory();
        _local.SetMaxSeconds(_maxSeconds);
        Warning = "已转本地 · " + error.Message;
    }

    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        if (_local != null) { _local.Finish(); return; }
        try { Drain(4); }
        catch (Exception ex) { throw CloudError.From(ex); }
        finally { CloseStream(); }
    }

    private void CloseStream()
    {
        _reading?.Cancel();
        _stream?.Dispose();
        // Join the single writer before flushing the provisional tail or changing epoch.
        try { _receiver?.GetAwaiter().GetResult(); } catch { /* Handled by the consumer. */ }
        if (_stream != null)
            Usage = new(Usage.Samples, Usage.InputTokens + _stream.InputTokens, Usage.OutputTokens + _stream.OutputTokens);
        _reading?.Dispose();
        _reading = null;
        _receiver = null;
        _stream = null;
        _bytes = 0;
        _captions?.Finish();
        _captions = null;
    }

    public void Dispose()
    {
        CloseStream();
        _local?.Dispose();
        Array.Clear(_packet);
    }
}
