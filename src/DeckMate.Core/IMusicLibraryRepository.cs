namespace DeckMate.Core;

/// <summary>
/// The only surface Playout depends on for library data. A direct-SQLite implementation
/// (DeckMate.Data) backs this for v1; a future HTTP-backed implementation for multi-station
/// reads can drop in behind the same interface without touching UI or deck logic.
/// </summary>
public interface IMusicLibraryRepository
{
    Task<Track?> GetByIdAsync(int id, CancellationToken ct = default);
    Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Track>> SearchAsync(TrackSearchQuery query, CancellationToken ct = default);

    /// <summary>Insert or update a track keyed by FilePath. Used by the Scanner.</summary>
    Task UpsertAsync(Track track, CancellationToken ct = default);

    /// <summary>Removes a track by its file path — used by the Scanner's watch mode when a file is deleted or renamed away.</summary>
    Task DeleteByFilePathAsync(string filePath, CancellationToken ct = default);
}
