namespace DeckMate.Core;

public class AppSettings
{
    public List<string> ScanFolders { get; set; } = new();
    public int NearEndFlashThresholdSeconds { get; set; } = 7;
    public int FadeOutMs { get; set; } = 3000;
    public bool AutoTrimSilenceEnabled { get; set; }

    /// <summary>Lets the operator click/drag on a deck's progress bar to seek. Off by default so it can't be triggered accidentally on air.</summary>
    public bool ScrubbingEnabled { get; set; }
    public string? AdminPasswordHash { get; set; }
    public Dictionary<int, string> DeckAudioDeviceAssignments { get; set; } = new();

    /// <summary>Overrides LibraryPaths.DefaultDatabasePath when set — lets the Library settings tab point at a different file or shared host path.</summary>
    public string? DatabasePath { get; set; }

    public LibraryColumnSettings LibraryColumns { get; set; } = new();
    public List<int> LibraryDecades { get; set; } = LibraryDecadeSettings.Defaults.ToList();

    /// <summary>Registers/unregisters a Windows logon task that runs the Scanner in --watch mode continuously.</summary>
    public bool AutoStartScannerOnLogin { get; set; }

    /// <summary>Shared cue/preview output device — all 10 decks' Preview button plays through this one device. Null means system default.</summary>
    public string? PreviewDeviceId { get; set; }
}

/// <summary>Which columns the Library Search results table shows. Defaults match the original Phase 4 layout.</summary>
public class LibraryColumnSettings
{
    public static readonly IReadOnlyList<string> AllColumns =
        Array.AsReadOnly(new[] { "Title", "Artist", "Duration", "Intro", "Year", "Genre", "Folder", "Explicit", "Australian" });
    public List<string>? OrderedColumns { get; set; }
    public bool ShowIntro { get; set; } = true;

    public IReadOnlyList<string> GetVisibleColumns()
    {
        // Older settings only stored visibility flags. Always repair the required first two columns.
        var columns = OrderedColumns ?? new List<string>();
        if (OrderedColumns is null)
        {
            if (ShowDuration) columns.Add("Duration");
            if (ShowIntro) columns.Add("Intro");
            if (ShowYear) columns.Add("Year");
            if (ShowGenre) columns.Add("Genre");
            if (ShowFolder) columns.Add("Folder");
            columns.Add("Explicit");
        }
        return new[] { "Title", "Artist" }.Concat(columns.Where(c =>
            c != "Title" && c != "Artist" && AllColumns.Contains(c))).Distinct().ToArray();
    }
    public bool ShowTitle { get; set; } = true;
    public bool ShowArtist { get; set; } = true;
    public bool ShowDuration { get; set; } = true;
    public bool ShowYear { get; set; } = true;
    public bool ShowGenre { get; set; } = true;
    public bool ShowFolder { get; set; } = true;
}
