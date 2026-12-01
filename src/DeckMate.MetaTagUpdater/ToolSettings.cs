using System.IO;
using System.Text.Json;

namespace DeckMate.MetaTagUpdater;

/// <summary>Small settings file for this tool alone (AcoustID key, last-used options) — separate from DeckMate's own AppSettings.json.</summary>
public class ToolSettings
{
    public string? AcoustidApiKey { get; set; }
    public bool UseChroma { get; set; } = true;
    public bool RunBeetsCleanup { get; set; }
    public string? LastFolder { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DeckMate", "MetaTagUpdater", "settings.json");

    public static ToolSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<ToolSettings>(File.ReadAllText(FilePath));
                if (settings is not null) return settings;
            }
        }
        catch
        {
            // Corrupt or unreadable — fall back to defaults.
        }
        return new ToolSettings();
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
