using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DeckMate.Audio;

public enum PlayerState
{
    Empty,
    Loaded,
    Playing,
    Paused
}

public class PlaybackStoppedEventArgs : EventArgs
{
    /// <summary>True when Stop() was called; false when playback ran off the end of the file naturally.</summary>
    public required bool WasManualStop { get; init; }
    public Exception? Error { get; init; }
}

/// <summary>
/// One deck's WASAPI playback path: load a file, play/pause, and a 3-second fade-out on Stop.
/// One instance is routed to exactly one audio output device.
/// </summary>
public sealed class DeckPlayer : IDisposable
{
    private AudioFileReader? _fileReader;
    private FadeInOutSampleProvider? _fader;
    private PeakSampleProvider? _peakTap;
    private WasapiOut? _output;
    private bool _manualStopPending;
    private int _generation;
    private TimeSpan? _effectiveDuration;

    public PlayerState State { get; private set; } = PlayerState.Empty;

    /// <summary>How long Stop()'s fade-out takes. Configurable from Settings; changes apply to the next Stop() call.</summary>
    public int FadeOutMs { get; set; } = 3000;

    /// <summary>
    /// When enabled, Duration reflects where the audio actually stops rather than the file's own length —
    /// detected once at Load() by scanning the tail for trailing silence. Configurable from Settings.
    /// </summary>
    public bool AutoTrimSilence { get; set; }

    /// <summary>Fires when playback stops, distinguishing a manual Stop() from reaching the end of the track naturally.</summary>
    public event EventHandler<PlaybackStoppedEventArgs>? PlaybackStopped;

    /// <summary>Peak sample amplitude (0-1) per channel from the most recent audio buffer read, for a stereo VU meter. 0 when not playing.</summary>
    public float CurrentPeakLeft => State == PlayerState.Playing ? _peakTap?.CurrentPeakLeft ?? 0f : 0f;
    public float CurrentPeakRight => State == PlayerState.Playing ? _peakTap?.CurrentPeakRight ?? 0f : 0f;

    public void Load(string filePath, string? outputDeviceId)
    {
        Dispose();

        _fileReader = new AudioFileReader(filePath);
        _fader = new FadeInOutSampleProvider(_fileReader, initiallySilent: false);
        _peakTap = new PeakSampleProvider(_fader);

        _effectiveDuration = AutoTrimSilence
            ? SilenceTrimmer.DetectEffectiveDuration(filePath, _fileReader.TotalTime)
            : null;

        var device = ResolveDevice(outputDeviceId);
        _output = new WasapiOut(device, AudioClientShareMode.Shared, true, 100);
        _output.Init(_peakTap);
        _output.PlaybackStopped += OnPlaybackStopped;

        State = PlayerState.Loaded;
    }

    public void Play()
    {
        if (_output is null || _manualStopPending) return;
        _output.Play();
        State = PlayerState.Playing;
    }

    public void Pause()
    {
        if (_output is null) return;
        _output.Pause();
        State = PlayerState.Paused;
    }

    /// <summary>Fades out over 3 seconds, then stops. Does not raise an auto-follow-queue advance.</summary>
    public async Task StopAsync()
    {
        if (_output is null || _fader is null || _manualStopPending) return;
        var output = _output;
        var generation = _generation;
        _manualStopPending = true;
        var fade = State == PlayerState.Playing ? Math.Max(0, FadeOutMs) : 0;
        _fader.BeginFadeOut(fade);
        await Task.Delay(fade);
        if (generation == _generation && ReferenceEquals(output, _output)) output.Stop();
    }
    public TimeSpan Position => _fileReader?.CurrentTime ?? TimeSpan.Zero;
    public TimeSpan Duration => _effectiveDuration ?? _fileReader?.TotalTime ?? TimeSpan.Zero;

    /// <summary>Moves the play head, clamped to the file's actual length. Used by the deck scrubber.</summary>
    public void Seek(TimeSpan position)
    {
        if (_fileReader is null) return;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (position > _fileReader.TotalTime) position = _fileReader.TotalTime;
        _fileReader.CurrentTime = position;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, _output)) return;
        _generation++;
        State = PlayerState.Loaded;

        // Rewind to the start and restore full volume so the next Play() starts the track fresh,
        // regardless of whether this stop was a manual fade-out or reaching the end naturally.
        if (_fileReader is not null) _fileReader.Position = 0;
        _fader?.BeginFadeIn(0);

        var wasManual = _manualStopPending;
        _manualStopPending = false;
        PlaybackStopped?.Invoke(this, new PlaybackStoppedEventArgs { WasManualStop = wasManual || e.Exception is not null, Error = e.Exception });
    }

    private static MMDevice ResolveDevice(string? deviceId)
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!string.IsNullOrEmpty(deviceId))
        {
            var match = enumerator
                .EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                .FirstOrDefault(d => d.ID == deviceId);
            if (match is not null) return match;
            throw new InvalidOperationException("The assigned audio output is unavailable. Choose an output in Settings.");
        }
        return enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }

    public void Dispose()
    {
        _generation++;
        _manualStopPending = false;
        if (_output is not null)
        {
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Dispose();
            _output = null;
        }
        _fileReader?.Dispose();
        _fileReader = null;
        _fader = null;
        _peakTap = null;
        _effectiveDuration = null;
        State = PlayerState.Empty;
    }
}

