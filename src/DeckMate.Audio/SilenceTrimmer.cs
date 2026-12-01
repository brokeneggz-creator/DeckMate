using NAudio.Wave;

namespace DeckMate.Audio;

/// <summary>
/// Scans the tail of a file for trailing silence so playback can treat "finished" as when the audio
/// actually stops, not when the file runs out. Used by DeckPlayer.Duration when auto-trim is enabled.
/// </summary>
internal static class SilenceTrimmer
{
    // Calibrated against a real station track ("Anita Bryant - One Of The Lucky Ones.mp3", 2:09.776
    // total): its fade-out was judged inaudible from 2:06.000, and 0.027 peak amplitude is what
    // lands the detector there (within 22ms) against that file's actual decay curve.
    private const float SilenceThreshold = 0.027f;
    private const int TailScanSeconds = 20;

    public static TimeSpan DetectEffectiveDuration(string filePath, TimeSpan totalDuration)
    {
        try
        {
            using var reader = new AudioFileReader(filePath);

            var scanStart = totalDuration - TimeSpan.FromSeconds(TailScanSeconds);
            if (scanStart < TimeSpan.Zero) scanStart = TimeSpan.Zero;
            reader.CurrentTime = scanStart;

            var samplesPerSecond = reader.WaveFormat.SampleRate * reader.WaveFormat.Channels;
            var buffer = new float[samplesPerSecond];
            var lastNonSilentTime = scanStart;

            int samplesRead;
            while ((samplesRead = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                var chunkStart = reader.CurrentTime - TimeSpan.FromSeconds((double)samplesRead / samplesPerSecond);
                for (var i = 0; i < samplesRead; i++)
                {
                    if (Math.Abs(buffer[i]) <= SilenceThreshold) continue;
                    var sampleTime = chunkStart + TimeSpan.FromSeconds((double)i / samplesPerSecond);
                    if (sampleTime > lastNonSilentTime) lastNonSilentTime = sampleTime;
                }
            }

            return lastNonSilentTime;
        }
        catch
        {
            // Any decode failure just falls back to the file's own reported duration.
            return totalDuration;
        }
    }
}
