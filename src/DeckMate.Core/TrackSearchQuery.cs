namespace DeckMate.Core;

public enum TrackSortField
{
    Artist,
    Title,
    Duration,
    Genre,
    ReleaseYear
}

public class TrackSearchQuery
{
    /// <summary>Free-text match against Artist OR Title — the combined search box in the UI.</summary>
    public string? Text { get; set; }

    /// <summary>Matches tracks within a few seconds of this length — set when the search box looks like a mm:ss duration.</summary>
    public int? DurationSeconds { get; set; }

    public string? Genre { get; set; }
    public int? ReleaseYear { get; set; }
    public int? ReleaseDecade { get; set; }
    public bool? AustralianOnly { get; set; }

    /// <summary>Matches anywhere in the file's containing folder path — e.g. "CHRISTMAS" finds tracks under any folder with that name at any depth.</summary>
    public string? Folder { get; set; }

    public TrackSortField SortBy { get; set; } = TrackSortField.Artist;
    public bool SortDescending { get; set; }
}
