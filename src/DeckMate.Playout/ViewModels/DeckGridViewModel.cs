using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DeckMate.Audio;
using DeckMate.Core;

namespace DeckMate.Playout.ViewModels;

/// <summary>
/// Owns the 10 decks, the cross-deck follow-queue, and the single shared preview/cue player. Pressing
/// Pause on a non-playing deck arms it to auto-play next, in the order Pause was pressed across decks.
/// A deck reaching the end of its track naturally (not via Stop) triggers the lowest-numbered armed
/// queue slot to play.
/// </summary>
public partial class DeckGridViewModel : ObservableObject, IDisposable
{
    private int _nextQueuePosition = 1;
    private readonly DeckPlayer _previewPlayer = new() { FadeOutMs = 0 };
    private DeckViewModel? _previewingDeck;
    private string? _previewDeviceId;

    public ObservableCollection<DeckViewModel> Decks { get; }

    public DeckGridViewModel()
    {
        var settings = SettingsStore.Load();
        _previewDeviceId = settings.PreviewDeviceId;
        _previewPlayer.PlaybackStopped += (_, _) => ClearPreviewing();

        Decks = new ObservableCollection<DeckViewModel>(
            Enumerable.Range(1, 10).Select(number => CreateDeck(number, settings)));
    }

    private DeckViewModel CreateDeck(int number, AppSettings settings)
    {
        var deck = new DeckViewModel(number, settings.NearEndFlashThresholdSeconds)
        {
            FadeOutMs = settings.FadeOutMs,
            AutoTrimSilence = settings.AutoTrimSilenceEnabled,
            AssignedDeviceId = settings.DeckAudioDeviceAssignments.GetValueOrDefault(number),
            ScrubbingEnabled = settings.ScrubbingEnabled
        };
        deck.ArmRequested += OnArmRequested;
        deck.PlaybackFinishedNaturally += OnPlaybackFinishedNaturally;
        deck.PreviewRequested += OnPreviewRequested;
        deck.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DeckViewModel.IsArmed) && !deck.IsArmed)
                RenumberArmedQueue();
        };
        return deck;
    }

    /// <summary>Applies settings changes live — called after the Settings window saves.</summary>
    public void ApplySettings(AppSettings settings)
    {
        _previewDeviceId = settings.PreviewDeviceId;

        foreach (var deck in Decks)
        {
            deck.NearEndFlashThresholdSeconds = settings.NearEndFlashThresholdSeconds;
            deck.FadeOutMs = settings.FadeOutMs;
            deck.AutoTrimSilence = settings.AutoTrimSilenceEnabled;
            deck.AssignedDeviceId = settings.DeckAudioDeviceAssignments.GetValueOrDefault(deck.DeckNumber);
            deck.ScrubbingEnabled = settings.ScrubbingEnabled;
        }
    }

    /// <summary>File > Refresh: unconditionally clears every deck back to Empty.</summary>
    public void RefreshAll()
    {
        _previewPlayer.Dispose();
        ClearPreviewing();
        foreach (var deck in Decks)
            deck.ForceClear();
        _nextQueuePosition = 1;
    }

    /// <summary>
    /// All 10 decks share one preview/cue device. Pressing Preview on a deck starts (or, if it's
    /// already the one previewing, stops) that deck's track on the shared player; starting a new
    /// preview implicitly stops whichever deck was previewing before.
    /// </summary>
    private void OnPreviewRequested(DeckViewModel deck)
    {
        if (_previewingDeck == deck)
        {
            _previewPlayer.Dispose();
            ClearPreviewing();
            return;
        }

        ClearPreviewing();

        try
        {
            _previewPlayer.Load(deck.CurrentFilePath!, _previewDeviceId);
            _previewPlayer.Play();
            _previewingDeck = deck;
            deck.SetPreviewing(true);
        }
        catch (Exception ex)
        {
            _previewPlayer.Dispose();
            deck.StatusText = $"Cue failed: {ex.Message}";
        }
    }

    private void ClearPreviewing()
    {
        _previewingDeck?.SetPreviewing(false);
        _previewingDeck = null;
    }

    private void OnArmRequested(DeckViewModel deck)
    {
        deck.Arm(_nextQueuePosition++);
        RenumberArmedQueue();
    }

    private void OnPlaybackFinishedNaturally(DeckViewModel finishedDeck)
    {
        finishedDeck.ClearArm();

        var next = Decks
            .Where(d => d.IsArmed && d.QueuePosition.HasValue)
            .OrderBy(d => d.QueuePosition)
            .FirstOrDefault();

        if (next is null) return;

        next.ClearArm();
        next.PlayCommand.Execute(null);
        RenumberArmedQueue();
    }

    /// <summary>Keeps displayed queue numbers as 1,2,3... after one is consumed or cleared, rather than leaving gaps.</summary>
    private void RenumberArmedQueue()
    {
        var armed = Decks.Where(d => d.IsArmed).OrderBy(d => d.QueuePosition).ToList();
        for (var i = 0; i < armed.Count; i++)
            armed[i].Arm(i + 1);

        _nextQueuePosition = armed.Count + 1;
    }

    public void Dispose()
    {
        _previewPlayer.Dispose();
        foreach (var deck in Decks)
            deck.Dispose();
    }
}

