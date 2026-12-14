using NAudio.Dsp;
using NAudio.Wave;

namespace VoxFloat.Audio;

/// <summary>WASAPI mix format to 16 kHz mono with continuous resampler state.</summary>
internal sealed class MonoConverter
{
    private readonly WdlResampler _resampler = new();
    private readonly int _bytes, _channels, _rate;
    private readonly bool _float;
    private long _inputFrames, _outputFrames;

    public MonoConverter(WaveFormat format)
    {
        _bytes = format.BitsPerSample / 8;
        _channels = format.Channels;
        _rate = format.SampleRate;
        _float = format.Encoding == WaveFormatEncoding.IeeeFloat ||
            format is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71");
        if (_float ? _bytes != 4 : _bytes is < 2 or > 4 ||
             format.Encoding is not (WaveFormatEncoding.Pcm or WaveFormatEncoding.Extensible))
            throw new NotSupportedException($"不支持设备音频格式 {format}");
        _resampler.SetMode(true, 2, false);
        _resampler.SetFeedMode(true);
        _resampler.SetRates(_rate, 16000);
    }

    public float[] ConvertBlock(byte[] data, int length)
    {
        int n = length / (_bytes * _channels);
        if (n == 0) return [];
        float[] input;
        int offset = 0;
        if (_rate == 16000) input = new float[n];
        else
        {
            int count = _resampler.ResamplePrepare(n, 1, out input, out offset);
            if (count != n) throw new InvalidDataException("音频采样缓冲区不足");
        }
        int p = 0;
        for (int i = 0; i < n; i++)
        {
            float sum = 0;
            for (int c = 0; c < _channels; c++, p += _bytes)
            {
                sum += _float ? BitConverter.ToSingle(data, p) : _bytes switch
                {
                    2 => BitConverter.ToInt16(data, p) / 32768f,
                    3 => (data[p] << 8 | data[p+1] << 16 | data[p+2] << 24) / 2147483648f,
                    _ => BitConverter.ToInt32(data, p) / 2147483648f
                };
            }
            input[offset+i] = Math.Clamp(sum / _channels, -1, 1);
        }
        if (_rate == 16000) return input;
        // Cap output on the cumulative clock. Rounding each arbitrary packet separately
        // can consume a fraction of the following packet on non-integral ratios.
        _inputFrames += n;
        float[] result = new float[(int)(_inputFrames * 16000 / _rate - _outputFrames)];
        int written = _resampler.ResampleOut(result, 0, n, result.Length, 1);
        _outputFrames += written;
        Array.Resize(ref result, written);
        return result;
    }
}
