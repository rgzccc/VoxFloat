using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VoxFloat.Audio;

/// <summary>A short, independent microphone sample. No decoder, live session or disk recording.</summary>
internal static class PronunciationProbe
{
    private const int Rate = 16000, CaptureSeconds = 4, FileSeconds = 6;

    // Cancellation means "finish this take". Never pass it to Task.Run as a cancellation token.
    internal static Task<float[]> CaptureAsync(string deviceId, IProgress<double> level, CancellationToken stop) =>
        Task.Run(async () =>
        {
            if (stop.IsCancellationRequested) return Array.Empty<float>();
            try
            {
                using var devices = new MMDeviceEnumerator();
                using var device = new Source(false, deviceId).Open(devices);
                if (device.State != DeviceState.Active || device.DataFlow != DataFlow.Capture)
                    throw new InvalidOperationException("请重新选择可用的麦克风。");

                using var capture = new WasapiCapture(device, false, 60);
                var converter = new MonoConverter(capture.WaveFormat);
                var samples = new float[Rate * CaptureSeconds];
                int used = 0;
                var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var ended = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception? failure = null;
                capture.DataAvailable += (_, args) =>
                {
                    if (requested.Task.IsCompleted) return;
                    try
                    {
                        var block = converter.ConvertBlock(args.Buffer, args.BytesRecorded);
                        int count = Math.Min(block.Length, samples.Length - used);
                        if (count == 0) return;
                        Array.Copy(block, 0, samples, used, count);
                        used += count;
                        float peak = 0;
                        for (int i = 0; i < count; ++i)
                            if (float.IsFinite(block[i])) peak = Math.Max(peak, Math.Abs(block[i]));
                        level.Report(Math.Min(peak, 1));
                        if (used == samples.Length) requested.TrySetResult();
                    }
                    catch (Exception e)
                    {
                        failure = e;
                        requested.TrySetResult();
                    }
                };
                capture.RecordingStopped += (_, args) => ended.TrySetResult(args.Exception);

                // Bound both the sample count and the wall clock if the device stops producing blocks.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                using var registration = deadline.Token.Register(() => requested.TrySetResult());
                if (stop.IsCancellationRequested) return Array.Empty<float>();
                deadline.CancelAfter(TimeSpan.FromSeconds(CaptureSeconds));
                capture.StartRecording();
                await Task.WhenAny(requested.Task, ended.Task);
                if (!ended.Task.IsCompleted) capture.StopRecording();
                var error = await ended.Task.WaitAsync(TimeSpan.FromSeconds(2));
                if (error != null || failure != null || !requested.Task.IsCompleted)
                    throw new InvalidOperationException("录音中断，请检查麦克风连接后重试。", error ?? failure);
                return samples[..used];
            }
            catch (TimeoutException ex)
            {
                throw new InvalidOperationException("麦克风没有响应，请重新连接后重试。", ex);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("录音失败，请检查麦克风连接和系统录音权限。", ex);
            }
        });

    internal static float[] ReadWave(string path)
    {
        static WaveFileReader Open(Stream file)
        {
            try { return new WaveFileReader(file); }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException("WAV 文件头不完整或格式不受支持。", ex);
            }
        }

        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 12 * 1024 * 1024)
                throw new InvalidDataException("录音文件过大，请选择 12 MB 以内的 WAV 文件。");
            using var reader = Open(file);
            var format = reader.WaveFormat;
            if (format is WaveFormatExtensible ext) format = ext.ToStandardWaveFormat();
            bool supported = format.Encoding switch
            {
                WaveFormatEncoding.Pcm => format.BitsPerSample is 16 or 24 or 32,
                WaveFormatEncoding.IeeeFloat => format.BitsPerSample == 32,
                _ => false
            };
            if (!supported || format.Channels is < 1 or > 2 || format.SampleRate is < 8000 or > 192000)
                throw new InvalidDataException("请选择单声道或双声道的 PCM 或 32 位浮点 WAV 文件。");

            int align = format.Channels * format.BitsPerSample / 8;
            if (format.BlockAlign != align || format.AverageBytesPerSecond != format.SampleRate * align ||
                reader.Length <= 0 || reader.Length % align != 0 ||
                reader.Length > file.Length - file.Position)
                throw new InvalidDataException("录音数据不完整，请重新导出 WAV 文件。");
            if (reader.Length / align > FileSeconds * format.SampleRate)
                throw new InvalidDataException("请选择不超过 6 秒的录音。");

            var converter = new MonoConverter(format);
            var block = new byte[align * 4096];
            var samples = new float[FileSeconds * Rate];
            int used = 0;
            while (reader.Position < reader.Length)
            {
                int count = reader.Read(block, 0, block.Length);
                if (count == 0 || count % align != 0) throw new InvalidDataException("录音数据不完整。");
                if (format.Encoding == WaveFormatEncoding.IeeeFloat)
                    for (int i = 0; i < count; i += sizeof(float))
                        if (!float.IsFinite(BitConverter.ToSingle(block, i)))
                            throw new InvalidDataException("录音包含无效采样，请重新导出 WAV 文件。");
                var mono = converter.ConvertBlock(block, count);
                if (used + mono.Length > samples.Length || mono.Any(f => !float.IsFinite(f)))
                    throw new InvalidDataException("录音包含无效采样，请重新导出 WAV 文件。");
                mono.CopyTo(samples, used);
                used += mono.Length;
            }
            if (used == 0) throw new InvalidDataException("录音文件中没有声音数据。");
            return samples[..used];
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidDataException("无法读取录音，请检查文件权限和 WAV 格式。", ex);
        }
    }
}
