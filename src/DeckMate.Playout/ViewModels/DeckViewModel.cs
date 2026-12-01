using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeckMate.Audio;
using DeckMate.Core;
using Microsoft.Win32;

namespace DeckMate.Playout.ViewModels;

/// <summary>
/// One deck: wraps a DeckPlayer with the transport UI state, the "(A)rm to follow" queueing
/// behaviour, and the near-end flash warning. Audio device selection is deliberately not exposed
/// here — that lives in the Settings screen and is applied to the underlying DeckPlayer directly.
/// </summary>
public partial class DeckViewModel : ObservableObject, IDisposable
{
    private readonly DeckPlayer _player = new();
    private readonly DispatcherTimer _tickTimer;

    [ObservableProperty]
    private string _trackTitle = "Empty";

    [ObservableProperty]
    private string _trackArtist = "";

    /// <summary>Transient error/info text (e.g. "File not found"). No longer shown as its own UI line — surfaced via TrackTitle when relevant.</summary>
    [ObservableProperty]
    private string _statusText = "Empty";

    [ObservableProperty]
    private string _positionText = "00:00";

    [ObservableProperty]
    private string _timeLeftText = "";

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private bool _isArmed;

    [ObservableProperty]
    private int? _queuePosition;

    [ObservableProperty]
    private bool _isNearEnd;

    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>True once a track is loaded but not currently playing/paused — the Stop button becomes Eject in this state.</summary>
    [ObservableProperty]
    private bool _isIdleLoaded;

    /// <summary>True once this track has played through to the end at least once since being loaded. Cleared by loading a new track or ejecting; a manual Stop mid-track does not set it.</summary>
    [ObservableProperty]
    private bool _hasPlayedToEnd;

    [ObservableProperty]
    private double _levelLeft;

    [ObservableProperty]
    private double _levelRight;

    /// <summary>Whether the scrub bar responds to clicks/drags at all. Settable live from Settings.</summary>
    [ObservableProperty]
    private bool _scrubbingEnabled;

    /// <summary>True while the user has the scrub bar's thumb down — suppresses Tick's normal position/progress updates so the drag isn't fought.</summary>
    [ObservableProperty]
    private bool _isScrubbing;

    /// <summary>True while this deck's track is the one currently playing through the shared preview device.</summary>
    [ObservableProperty]
    private bool _isPreviewing;

    /// <summary>"Intro 0:29" when the loaded track has a known intro length, so the operator knows when vocals start. Empty when unknown.</summary>
    [ObservableProperty]
    private string _introText = "";

    /// <summary>True during the last few seconds of the intro — a "wrap up talking" cue, mirroring the near-end flash but for vocals starting.</summary>
    [ObservableProperty]
    private bool _isApproachingVocals;

    private int? _introMs;

    public int DeckNumber { get; }

    /// <summary>Path of the currently loaded file, if any — needed so the grid coordinator can hand it to the shared preview player.</summary>
    public string? CurrentFilePath { get; private set; }

    /// <summary>Seconds-remaining threshold for the near-end flash. Settable live from Settings.</summary>
    public int NearEndFlashThresholdSeconds { get; set; }

    /// <summary>Output device for this deck. Null means the system default. Set from Settings; applied on the next Load.</summary>
    public string? AssignedDeviceId { get; set; }

    /// <summary>Fade-out length (ms) used by Stop. Settable live from Settings.</summary>
    public int FadeOutMs
    {
        get => _player.FadeOutMs;
        set => _player.FadeOutMs = value;
    }

    /// <summary>When enabled, the near-end flash and countdown are based on where the audio actually ends, not the file length. Applied on the next Load.</summary>
    public bool AutoTrimSilence
    {
        get => _player.AutoTrimSilence;
        set => _player.AutoTrimSilence = value;
    }

    /// <summary>Raised when the user presses Pause on a deck that isn't currently playing — asks the grid coordinator for the next queue slot.</summary>
    public event Action<DeckViewModel>? ArmRequested;

    /// <summary>Raised when this deck's track finishes on its own (not via Stop) — the grid coordinator advances the follow-queue.</summary>
    public event Action<DeckViewModel>? PlaybackFinishedNaturally;

    /// <summary>Raised when the user presses Preview — the grid coordinator owns the single shared preview device and toggles it.</summary>
    public event Action<DeckViewModel>? PreviewRequested;

    public DeckViewModel(int deckNumber, int nearEndFlashThresholdSeconds = 7)
    {
        DeckNumber = deckNumber;
        NearEndFlashThresholdSeconds = nearEndFlashThresholdSeconds;

        _player.PlaybackStopped += OnPlayerStopped;
        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _tickTimer.Tick += (_, _) => Tick();
    }

    [RelayCommand]
    private void Browse()
    {
        var dialog = new OpenFileDialog { Filter = "MP3 files (*.mp3)|*.mp3|All files (*.*)|*.*" };
        if (dialog.ShowDialog() == true)
            LoadFile(dialog.FileName);
    }

    /// <summary>Loads a track straight from disk, DB or not — used by Browse, drag-and-drop, and (later) the library search panel.</summary>
    public void LoadFile(string rawPath)
    {
        if (_player.State is PlayerState.Playing or PlayerState.Paused)
        {
            StatusText = "Stop this deck before replacing its track";
            return;
        }
        var path = rawPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            StatusText = $"File not found: \"{path}\"";
            TrackTitle = StatusText;
            TrackArtist = "";
            return;
        }

        try
        {
            if (IsPreviewing) PreviewRequested?.Invoke(this);
            var track = TrackFileReader.ReadFromFile(path);
            _player.Load(path, AssignedDeviceId);
            CurrentFilePath = path;

            TrackTitle = track.Title ?? track.FileName;
            TrackArtist = track.Artist ?? "";
            TimeLeftText = FormatTimeLeft(_player.Duration);
            PositionText = "00:00";
            Progress = 0;
            IsNearEnd = false;
            IsPlaying = false;
            IsIdleLoaded = true;
            HasPlayedToEnd = false;
            _introMs = track.IntroMs;
            IntroText = track.IntroMs is > 0
                ? $"Intro {FormatTime(TimeSpan.FromMilliseconds(track.IntroMs.Value))}"
                : "";
            IsApproachingVocals = false;
            ClearArm();
            StatusText = "Loaded";
            _tickTimer.Start();
        }
        catch (Exception ex)
        {
            ResetToEmpty();
            StatusText = $"Load failed: {ex.Message}";
            TrackTitle = StatusText;
            TrackArtist = "";
        }
    }

    [RelayCommand]
    private void Play()
    {
        if (StopCommand.IsRunning) return;
        if (_player.State == PlayerState.Empty) return;
        ClearArm();
        try
        {
            _player.Play();
            IsPlaying = true;
            IsIdleLoaded = false;
            StatusText = "Playing";
        }
        catch (Exception ex) { StatusText = $"Playback failed: {ex.Message}"; }
    }

    /// <summary>
    /// Dual-purpose per the station's workflow: pausing the deck that's actually playing pauses it;
    /// pressing Pause on any other loaded deck arms/disarms it in the follow-queue instead.
    /// </summary>
    [RelayCommand]
    private void Pause()
    {
        if (_player.State == PlayerState.Playing)
        {
            _player.Pause();
            IsPlaying = false;
            StatusText = "Paused";
            return;
        }

        if (_player.State == PlayerState.Empty) return;

        if (IsArmed)
        {
            ClearArm();
        }
        else
        {
            ArmRequested?.Invoke(this);
        }
    }

    [RelayCommand]
    private async Task Stop()
    {
        if (_player.State == PlayerState.Empty || IsIdleLoaded) return;
        IsPlaying = false;
        StatusText = "Stopping (fade out)";
        await _player.StopAsync();
    }

    /// <summary>Removes the track from the deck entirely, returning it to Empty. Only available once the deck is stopped/idle.</summary>
    [RelayCommand]
    private void Eject()
    {
        if (!IsIdleLoaded) return;
        ResetToEmpty();
    }

    /// <summary>Unconditionally clears the deck regardless of state — used by File > Refresh.</summary>
    public void ForceClear() => ResetToEmpty();

    private void ResetToEmpty()
    {
        // If this deck is the one currently on the shared preview device, ask the coordinator to
        // stop it before we clear CurrentFilePath — otherwise preview audio would keep playing for
        // a track this deck no longer has loaded.
        if (IsPreviewing) PreviewRequested?.Invoke(this);

        _tickTimer.Stop();
        _player.Dispose();

        TrackTitle = "Empty";
        TrackArtist = "";
        StatusText = "Empty";
        PositionText = "00:00";
        TimeLeftText = "";
        Progress = 0;
        IsNearEnd = false;
        IsPlaying = false;
        IsIdleLoaded = false;
        HasPlayedToEnd = false;
        LevelLeft = 0;
        LevelRight = 0;
        CurrentFilePath = null;
        IsPreviewing = false;
        _introMs = null;
        IntroText = "";
        IsApproachingVocals = false;
        ClearArm();
    }

    /// <summary>Asks the grid coordinator to toggle this deck's track on the shared preview device.</summary>
    [RelayCommand]
    private void Preview()
    {
        if (CurrentFilePath is null) return;
        PreviewRequested?.Invoke(this);
    }

    /// <summary>Called by the grid coordinator, which owns the shared preview player, to reflect whether this deck is the one currently previewing.</summary>
    public void SetPreviewing(bool value) => IsPreviewing = value;

    /// <summary>Called when the user presses down on the scrub bar, before any drag has happened.</summary>
    public void BeginScrub()
    {
        if (!ScrubbingEnabled || _player.State == PlayerState.Empty) return;
        IsScrubbing = true;
    }

    /// <summary>Called when the user releases the scrub bar — seeks to wherever they left the thumb (0-100).</summary>
    public void CompleteScrub(double progressPercent)
    {
        if (!IsScrubbing) return;
        IsScrubbing = false;

        if (_player.State == PlayerState.Empty) return;
        var target = TimeSpan.FromSeconds(_player.Duration.TotalSeconds * progressPercent / 100.0);
        _player.Seek(target);

        PositionText = FormatTime(_player.Position);
        Progress = progressPercent;
    }

    /// <summary>Called by the grid coordinator once it has assigned this deck a queue slot.</summary>
    public void Arm(int queuePosition)
    {
        QueuePosition = queuePosition;
        IsArmed = true;
        StatusText = $"Armed (#{queuePosition})";
    }

    public void ClearArm()
    {
        IsArmed = false;
        QueuePosition = null;
    }

    private void OnPlayerStopped(object? sender, PlaybackStoppedEventArgs e)
    {
        StatusText = e.Error is null ? "Stopped" : $"Audio error: {e.Error.Message}";
        IsPlaying = false;
        IsNearEnd = false;
        IsIdleLoaded = true;
        if (!e.WasManualStop)
        {
            HasPlayedToEnd = true;
            PlaybackFinishedNaturally?.Invoke(this);
        }
    }

    private void Tick()
    {
        if (!IsScrubbing)
        {
            PositionText = FormatTime(_player.Position);

            var timeLeft = _player.Duration - _player.Position;
            if (timeLeft < TimeSpan.Zero) timeLeft = TimeSpan.Zero;
            TimeLeftText = FormatTimeLeft(timeLeft);

            Progress = _player.Duration.TotalSeconds > 0
                ? Math.Min(100, _player.Position.TotalSeconds / _player.Duration.TotalSeconds * 100)
                : 0;

            IsNearEnd = _player.State == PlayerState.Playing && timeLeft.TotalSeconds <= NearEndFlashThresholdSeconds;

            if (_introMs.HasValue)
            {
                var introRemaining = TimeSpan.FromMilliseconds(_introMs.Value) - _player.Position;
                if (introRemaining.TotalSeconds > 0)
                {
                    IntroText = $"Intro {FormatTime(introRemaining)}";
                    IsApproachingVocals = _player.State == PlayerState.Playing
                        && introRemaining.TotalSeconds <= NearEndFlashThresholdSeconds;
                }
                else
                {
                    // Vocals have started — nothing left to count down.
                    IntroText = "";
                    IsApproachingVocals = false;
                }
            }
        }

        var targetLeft = Math.Min(1.0, _player.CurrentPeakLeft * 1.6);
        var targetRight = Math.Min(1.0, _player.CurrentPeakRight * 1.6);
        LevelLeft += (targetLeft - LevelLeft) * 0.5;
        LevelRight += (targetRight - LevelRight) * 0.5;
    }

    private static string FormatTime(TimeSpan t) => t.ToString(@"mm\:ss");
    private static string FormatTimeLeft(TimeSpan t) => $"-{FormatTime(t.Duration())}";

    public void Dispose()
    {
        _tickTimer.Stop();
        _player.PlaybackStopped -= OnPlayerStopped;
        _player.Dispose();
    }
}
