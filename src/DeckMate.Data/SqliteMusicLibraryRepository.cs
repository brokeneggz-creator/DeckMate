using DeckMate.Core;
using Microsoft.Data.Sqlite;

namespace DeckMate.Data;

public class SqliteMusicLibraryRepository : IMusicLibraryRepository
{
    /// <summary>Refresh only filename-derived flags; never reads or modifies audio tags.</summary>
    public int RefreshFilenameFlags()
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var rows = new List<(int Id, string FileName)>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT Id, FileName FROM Tracks";
            using var reader = read.ExecuteReader();
            while (reader.Read()) rows.Add((reader.GetInt32(0), reader.GetString(1)));
        }
        var changed = 0;
        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE Tracks SET IsAustralian=@a, Explicit=@e WHERE Id=@id AND (IsAustralian<>@a OR Explicit<>@e)";
        update.Parameters.Add("@a", SqliteType.Integer);
        update.Parameters.Add("@e", SqliteType.Integer);
        update.Parameters.Add("@id", SqliteType.Integer);
        foreach (var row in rows)
        {
            update.Parameters["@id"].Value = row.Id;
            update.Parameters["@a"].Value = TrackMetadataParser.HasAustralianMarker(row.FileName) ? 1 : 0;
            update.Parameters["@e"].Value = TrackMetadataParser.HasExplicitMarker(row.FileName) ? 1 : 0;
            changed += update.ExecuteNonQuery();
        }
        transaction.Commit();
        return changed;
    }
    private readonly string _connectionString;

    public SqliteMusicLibraryRepository(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        EnsureSchema();
    }

    private void EnsureSchema()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;

            CREATE TABLE IF NOT EXISTS Tracks (
                Id             INTEGER PRIMARY KEY AUTOINCREMENT,
                FilePath       TEXT NOT NULL UNIQUE,
                FileName       TEXT NOT NULL,
                Title          TEXT,
                Artist         TEXT,
                Genre          TEXT,
                DurationMs     INTEGER NOT NULL,
                IntroMs        INTEGER,
                OutroMs        INTEGER,
                IsAustralian   INTEGER NOT NULL DEFAULT 0,
                Country        TEXT,
                Explicit       INTEGER NOT NULL DEFAULT 0,
                ReleaseYear    INTEGER,
                ReleaseDecade  INTEGER,
                LastScanned    TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_Tracks_Artist ON Tracks(Artist);
            CREATE INDEX IF NOT EXISTS IX_Tracks_Title ON Tracks(Title);
            CREATE INDEX IF NOT EXISTS IX_Tracks_Genre ON Tracks(Genre);
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    public async Task<Track?> GetByIdAsync(int id, CancellationToken ct = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM Tracks WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);

        using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? ReadTrack(reader) : null;
    }

    public async Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken ct = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM Tracks ORDER BY Artist, Title";

        var results = new List<Track>();
        using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(ReadTrack(reader));
        return results;
    }

    public async Task<IReadOnlyList<Track>> SearchAsync(TrackSearchQuery query, CancellationToken ct = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();

        var conditions = new List<string>();
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            conditions.Add("(Artist LIKE @text OR Title LIKE @text)");
            command.Parameters.AddWithValue("@text", $"%{query.Text}%");
        }
        if (query.DurationSeconds is not null)
        {
            const int toleranceMs = 3000;
            var targetMs = query.DurationSeconds.Value * 1000;
            conditions.Add("DurationMs BETWEEN @durMin AND @durMax");
            command.Parameters.AddWithValue("@durMin", targetMs - toleranceMs);
            command.Parameters.AddWithValue("@durMax", targetMs + toleranceMs);
        }
        if (!string.IsNullOrWhiteSpace(query.Genre))
        {
            conditions.Add("Genre LIKE @genre");
            command.Parameters.AddWithValue("@genre", $"%{query.Genre}%");
        }
        if (query.ReleaseYear is not null)
        {
            conditions.Add("ReleaseYear = @year");
            command.Parameters.AddWithValue("@year", query.ReleaseYear.Value);
        }
        if (query.ReleaseDecade is int decade)
        {
            conditions.Add("ReleaseYear >= @decadeStart AND ReleaseYear < @decadeEnd");
            command.Parameters.AddWithValue("@decadeStart", decade);
            command.Parameters.AddWithValue("@decadeEnd", decade + 10);
        }
        if (query.AustralianOnly == true)
        {
            conditions.Add("IsAustralian = 1");
        }
        if (!string.IsNullOrWhiteSpace(query.Folder))
        {
            // Matches the folder name anywhere in the path, at any depth, without needing a separate stored column.
            conditions.Add("FilePath LIKE @folder");
            command.Parameters.AddWithValue("@folder", $"%\\{query.Folder}\\%");
        }

        var whereClause = conditions.Count > 0 ? $"WHERE {string.Join(" AND ", conditions)}" : "";
        var sortColumn = query.SortBy switch
        {
            TrackSortField.Title => "Title",
            TrackSortField.Duration => "DurationMs",
            TrackSortField.Genre => "Genre",
            TrackSortField.ReleaseYear => "ReleaseYear",
            _ => "Artist"
        };
        var direction = query.SortDescending ? "DESC" : "ASC";

        command.CommandText = $"SELECT * FROM Tracks {whereClause} ORDER BY {sortColumn} {direction}";

        var results = new List<Track>();
        using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            results.Add(ReadTrack(reader));
        return results;
    }

    public async Task UpsertAsync(Track track, CancellationToken ct = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Tracks
                (FilePath, FileName, Title, Artist, Genre, DurationMs, IntroMs, OutroMs,
                 IsAustralian, Country, Explicit, ReleaseYear, ReleaseDecade, LastScanned)
            VALUES
                (@filePath, @fileName, @title, @artist, @genre, @durationMs, @introMs, @outroMs,
                 @isAustralian, @country, @explicit, @releaseYear, @releaseDecade, @lastScanned)
            ON CONFLICT(FilePath) DO UPDATE SET
                FileName = excluded.FileName,
                Title = excluded.Title,
                Artist = excluded.Artist,
                Genre = excluded.Genre,
                DurationMs = excluded.DurationMs,
                IntroMs = excluded.IntroMs,
                OutroMs = COALESCE(excluded.OutroMs, Tracks.OutroMs),
                IsAustralian = excluded.IsAustralian,
                Country = COALESCE(excluded.Country, Tracks.Country),
                Explicit = excluded.Explicit,
                ReleaseYear = excluded.ReleaseYear,
                ReleaseDecade = excluded.ReleaseDecade,
                LastScanned = excluded.LastScanned
            """;

        command.Parameters.AddWithValue("@filePath", track.FilePath);
        command.Parameters.AddWithValue("@fileName", track.FileName);
        command.Parameters.AddWithValue("@title", (object?)track.Title ?? DBNull.Value);
        command.Parameters.AddWithValue("@artist", (object?)track.Artist ?? DBNull.Value);
        command.Parameters.AddWithValue("@genre", (object?)track.Genre ?? DBNull.Value);
        command.Parameters.AddWithValue("@durationMs", track.DurationMs);
        command.Parameters.AddWithValue("@introMs", (object?)track.IntroMs ?? DBNull.Value);
        command.Parameters.AddWithValue("@outroMs", (object?)track.OutroMs ?? DBNull.Value);
        command.Parameters.AddWithValue("@isAustralian", track.IsAustralian ? 1 : 0);
        command.Parameters.AddWithValue("@country", (object?)track.Country ?? DBNull.Value);
        command.Parameters.AddWithValue("@explicit", track.Explicit ? 1 : 0);
        command.Parameters.AddWithValue("@releaseYear", (object?)track.ReleaseYear ?? DBNull.Value);
        command.Parameters.AddWithValue("@releaseDecade", (object?)track.ReleaseDecade ?? DBNull.Value);
        command.Parameters.AddWithValue("@lastScanned", track.LastScanned.ToString("O"));

        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteByFilePathAsync(string filePath, CancellationToken ct = default)
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Tracks WHERE FilePath = @filePath";
        command.Parameters.AddWithValue("@filePath", filePath);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static Track ReadTrack(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt32(reader.GetOrdinal("Id")),
        FilePath = reader.GetString(reader.GetOrdinal("FilePath")),
        FileName = reader.GetString(reader.GetOrdinal("FileName")),
        Title = reader.IsDBNull(reader.GetOrdinal("Title")) ? null : reader.GetString(reader.GetOrdinal("Title")),
        Artist = reader.IsDBNull(reader.GetOrdinal("Artist")) ? null : reader.GetString(reader.GetOrdinal("Artist")),
        Genre = reader.IsDBNull(reader.GetOrdinal("Genre")) ? null : reader.GetString(reader.GetOrdinal("Genre")),
        DurationMs = reader.GetInt32(reader.GetOrdinal("DurationMs")),
        IntroMs = reader.IsDBNull(reader.GetOrdinal("IntroMs")) ? null : reader.GetInt32(reader.GetOrdinal("IntroMs")),
        OutroMs = reader.IsDBNull(reader.GetOrdinal("OutroMs")) ? null : reader.GetInt32(reader.GetOrdinal("OutroMs")),
        IsAustralian = reader.GetInt32(reader.GetOrdinal("IsAustralian")) == 1,
        Country = reader.IsDBNull(reader.GetOrdinal("Country")) ? null : reader.GetString(reader.GetOrdinal("Country")),
        Explicit = reader.GetInt32(reader.GetOrdinal("Explicit")) == 1,
        ReleaseYear = reader.IsDBNull(reader.GetOrdinal("ReleaseYear")) ? null : reader.GetInt32(reader.GetOrdinal("ReleaseYear")),
        ReleaseDecade = reader.IsDBNull(reader.GetOrdinal("ReleaseDecade")) ? null : reader.GetInt32(reader.GetOrdinal("ReleaseDecade")),
        LastScanned = DateTime.Parse(reader.GetString(reader.GetOrdinal("LastScanned")))
    };
}
