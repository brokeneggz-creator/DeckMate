using System.Text.Json;

namespace DeckMate.Core;

/// <summary>Loads/saves AppSettings as JSON at LibraryPaths.SettingsFilePath.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(LibraryPaths.SettingsFilePath))
            {
                var json = File.ReadAllText(LibraryPaths.SettingsFilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings is not null) return settings;
            }
        }
        catch
        {
            // Corrupt or unreadable settings file — fall back to defaults rather than failing startup.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(LibraryPaths.SettingsFilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(LibraryPaths.SettingsFilePath, json);
    }
}
