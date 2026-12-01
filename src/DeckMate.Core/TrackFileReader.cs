namespace DeckMate.Core;

/// <summary>
/// Reads a Track's metadata directly from a file on disk (tags, falling back to filename parsing).
/// Shared by the Scanner (building the library DB) and the Playout app's drag-and-drop quick-play,
/// which plays a file straight off disk without requiring it to be in the database first.
/// </summary>
public static class TrackFileReader
{
    public static Track ReadFromFile(string filePath, bool strict = false)
    {
        var fileName = Path.GetFileName(filePath);
        string? title = null;
        string? artist = null;
        string? genre = null;
        var durationMs = 0;
        int? releaseYear = null;
        int? introMs = null;
        int? outroMs = null;
        string? country = null;

        try
        {
            using var tagFile = LibraryTagReader.Open(filePath);
            title = string.IsNullOrWhiteSpace(tagFile.Tag.Title) ? null : tagFile.Tag.Title.Trim();
            artist = string.IsNullOrWhiteSpace(tagFile.Tag.FirstPerformer) ? null : tagFile.Tag.FirstPerformer.Trim();
            genre = string.IsNullOrWhiteSpace(tagFile.Tag.FirstGenre) ? null : tagFile.Tag.FirstGenre.Trim();
            durationMs = (int)tagFile.Properties.Duration.TotalMilliseconds;
            releaseYear = tagFile.Tag.Year == 0 ? null : (int)tagFile.Tag.Year;

            // Radio automation cue point, stored as a plain TXXX "Intro" frame (milliseconds) on
            // tracks processed through the station's Adobe Audition / RCD tagging workflow — verified
            // against a real file rather than assumed. Not every track has one.
            var introText = GetTxxxFrame(tagFile, "Intro");
            if (introText is not null && int.TryParse(introText, out var parsedIntroMs))
                introMs = parsedIntroMs;
            if (int.TryParse(GetTxxxFrame(tagFile, "Outro"), out var parsedOutroMs)) outroMs = parsedOutroMs;
            country = GetTxxxFrame(tagFile, "Country");
        }
        catch (Exception ex) when (!strict && (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException))
        {
            // Missing/corrupt tag block or unreadable file — fall through to filename parsing below.
        }

        if (title is null || artist is null)
        {
            if (TrackMetadataParser.TryParseFileName(fileName, out var parsedArtist, out var parsedTitle))
            {
                artist ??= parsedArtist;
                title ??= parsedTitle;
            }
        }

        return new Track
        {
            FilePath = filePath,
            FileName = fileName,
            Title = title,
            Artist = artist,
            Genre = genre,
            DurationMs = durationMs,
            IntroMs = introMs,
            OutroMs = outroMs,
            Country = country,
            IsAustralian = TrackMetadataParser.HasAustralianMarker(fileName),
            Explicit = TrackMetadataParser.HasExplicitMarker(fileName),
            ReleaseYear = releaseYear,
            ReleaseDecade = releaseYear.HasValue ? releaseYear.Value / 10 * 10 : null,
            LastScanned = DateTime.UtcNow
        };
    }

    /// <summary>Reads a custom TXXX text frame's value by its description (e.g. "Intro"), matched case-insensitively. Returns null if absent or the file has no ID3v2 tag.</summary>
    private static string? GetTxxxFrame(TagLib.File file, string description)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is not TagLib.Id3v2.Tag id3v2) return null;

        foreach (var frame in id3v2)
        {
            if (frame is TagLib.Id3v2.UserTextInformationFrame txxx &&
                string.Equals(txxx.Description, description, StringComparison.OrdinalIgnoreCase))
            {
                return txxx.Text.FirstOrDefault();
            }
        }
        return null;
    }
}

