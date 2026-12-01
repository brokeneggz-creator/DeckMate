namespace DeckMate.Core;

/// <summary>
/// Scans folders for MP3s and keeps the library database in sync. Shared by the Scanner CLI
/// (one-shot and continuous watch modes) and the Playout app's Settings > Library > Scan Now button.
/// </summary>
public class LibraryScanner
{
    private static readonly string[] SupportedExtensions = { ".mp3" };

    private readonly IMusicLibraryRepository _repository;

    public LibraryScanner(IMusicLibraryRepository repository)
    {
        _repository = repository;
    }

    public static bool IsSupportedFile(string filePath) =>
        SupportedExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);

    /// <summary>Recursively scans a folder, extracting tags (falling back to filename parsing) and upserting each track.</summary>
    public async Task<int> ScanFolderAsync(string folderPath, CancellationToken ct = default)
    {
        if (!Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"Scan folder not found: {folderPath}");

        var files = Directory.EnumerateFiles(folderPath, "*.*", SearchOption.AllDirectories)
            .Where(IsSupportedFile);

        var count = 0;
        foreach (var filePath in files)
        {
            ct.ThrowIfCancellationRequested();
            await ScanFileAsync(filePath, ct);
            count++;
        }
        return count;
    }

    /// <summary>Reads and upserts a single file — used both by the folder scan above and the watch mode's per-file updates.</summary>
    public async Task ScanFileAsync(string filePath, CancellationToken ct = default)
    {
        var track = TrackFileReader.ReadFromFile(filePath);
        await _repository.UpsertAsync(track, ct);
    }

    /// <summary>Removes a track from the library — used by the watch mode when a file is deleted or renamed away.</summary>
    public Task RemoveFileAsync(string filePath, CancellationToken ct = default) =>
        _repository.DeleteByFilePathAsync(filePath, ct);
}
