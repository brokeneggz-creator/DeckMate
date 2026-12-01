namespace DeckMate.Core;

public class Track
{
    public int Id { get; set; }

    /// <summary>Path relative to a mapped drive letter (e.g. "Z:\Music\Beatles\Help.mp3"), never a UNC path.</summary>
    public required string FilePath { get; set; }

    public required string FileName { get; set; }

    /// <summary>Immediate containing folder name (e.g. "CHRISTMAS"), for the library table's Folder column. Computed from FilePath, not stored.</summary>
    public string FolderName => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(FilePath)) ?? "";

    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Genre { get; set; }

    public int DurationMs { get; set; }
    public int? IntroMs { get; set; }
    public int? OutroMs { get; set; }

    public bool IsAustralian { get; set; }
    public string? Country { get; set; }
    public bool Explicit { get; set; }

    public int? ReleaseYear { get; set; }
    public int? ReleaseDecade { get; set; }

    public DateTime LastScanned { get; set; }
}
