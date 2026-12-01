using NAudio.Wave;

namespace DeckMate.Audio;

/// <summary>Passes audio through unchanged while tracking the peak sample amplitude per channel, for a stereo VU meter. Mono sources report the same value on both channels.</summary>
internal sealed class PeakSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private volatile float _peakLeft;
    private volatile float _peakRight;

    public PeakSampleProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;
    public float CurrentPeakLeft => _peakLeft;
    public float CurrentPeakRight => _peakRight;

    public int Read(float[] buffer, int offset, int count)
    {
        var samplesRead = _source.Read(buffer, offset, count);

        if (_channels >= 2)
        {
            float maxLeft = 0f, maxRight = 0f;
            for (var i = 0; i + 1 < samplesRead; i += _channels)
            {
                var left = Math.Abs(buffer[offset + i]);
                var right = Math.Abs(buffer[offset + i + 1]);
                if (left > maxLeft) maxLeft = left;
                if (right > maxRight) maxRight = right;
            }
            _peakLeft = maxLeft;
            _peakRight = maxRight;
        }
        else
        {
            var max = 0f;
            for (var i = 0; i < samplesRead; i++)
            {
                var abs = Math.Abs(buffer[offset + i]);
                if (abs > max) max = abs;
            }
            _peakLeft = max;
            _peakRight = max;
        }

        return samplesRead;
    }
}
