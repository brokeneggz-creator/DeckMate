namespace DeckMate.Core;

/// <summary>
/// Shared default locations so the Scanner and Playout apps agree on where the library database
/// and app settings live without needing matching command-line arguments. The database default is
/// temporary until Phase 6's networked host is built (at which point it points at the shared NAS
/// mapped drive instead) — the Database settings tab can already override it via AppSettings.
/// </summary>
public static class LibraryPaths
{
    private static readonly string AppDataRoot = Environment.GetEnvironmentVariable("DECKMATE_DATA_DIR") ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeckMate");

    public static string DefaultDatabasePath { get; } = Path.Combine(AppDataRoot, "library.db");
    public static string SettingsFilePath { get; } = Path.Combine(AppDataRoot, "settings.json");

    public static string ResolveDatabasePath(AppSettings settings) =>
        string.IsNullOrWhiteSpace(settings.DatabasePath) ? DefaultDatabasePath : settings.DatabasePath;
}

