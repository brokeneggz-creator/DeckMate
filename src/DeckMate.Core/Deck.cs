namespace DeckMate.Core;

public enum DeckPlaybackState
{
    Empty,
    Loaded,
    Playing,
    /// <summary>Paused and armed to auto-follow the currently playing deck, per <see cref="Deck.QueuePosition"/>.</summary>
    Paused,
    Stopped
}

public class Deck
{
    public required int DeckNumber { get; init; }
    public Track? Track { get; set; }
    public DeckPlaybackState State { get; set; } = DeckPlaybackState.Empty;

    /// <summary>Order in which Pause was pressed across armed decks; null when not armed to follow.</summary>
    public int? QueuePosition { get; set; }

    public string? AssignedAudioDeviceId { get; set; }
}
