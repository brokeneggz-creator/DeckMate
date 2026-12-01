using DeckMate.Core;
using Microsoft.Data.Sqlite;

namespace DeckMate.Data;

public static class LibraryRebuilder
{
    public static async Task<(int Count, string Backup, int Skipped, string Report)> RebuildAsync(string databasePath,
        IReadOnlyList<string> folders, Action<string> progress, CancellationToken ct = default)
    {
        if (folders.Count == 0) throw new InvalidOperationException("Add a music folder first.");
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"Folder unavailable: {folder}. Existing library retained.");
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(LibraryScanner.IsSupportedFile))
                files.Add(Path.GetFullPath(path));
        }
        if (files.Count == 0) throw new InvalidOperationException("No music files found. Existing library retained.");
        var staging = Path.Combine(Path.GetTempPath(), $"DeckMate-rebuild-{Guid.NewGuid():N}.db");
        var staged = new SqliteMusicLibraryRepository(staging);
        try
        {
            var count = 0;
            var skipped = new List<(string Path, string Error)>();
            foreach (var path in files)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await staged.UpsertAsync(TrackFileReader.ReadFromFile(path, strict: true), ct);
                }
                catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException ||
                    ex is ArgumentException && ex.Message.Contains("picture frame", StringComparison.OrdinalIgnoreCase))
                {
                    skipped.Add((path, ex.Message));
                    progress($"Skipped damaged metadata: {path} � {ex.Message}");
                }
                progress($"Rebuilding {++count}/{files.Count}: {Path.GetFileName(path)}");
            }
            ct.ThrowIfCancellationRequested();
            if (skipped.Count == files.Count) throw new InvalidOperationException($"No readable music files. Existing library retained. First error: {skipped[0].Path}: {skipped[0].Error}");
            _ = new SqliteMusicLibraryRepository(databasePath);
            using var live = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            live.Open();
            var backup = databasePath + $".backup-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db";
            using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString()))
            {
                destination.Open();
                live.BackupDatabase(destination);
            }
            using var attach = live.CreateCommand();
            attach.CommandText = "ATTACH DATABASE @path AS rebuilt";
            attach.Parameters.AddWithValue("@path", staging);
            attach.ExecuteNonQuery();
            using var exclusions = live.CreateCommand();
            exclusions.CommandText = "DROP TABLE IF EXISTS temp.rebuild_skipped; CREATE TEMP TABLE rebuild_skipped (FilePath TEXT PRIMARY KEY)";
            exclusions.ExecuteNonQuery();
            foreach (var entry in skipped)
            {
                using var insert = live.CreateCommand();
                insert.CommandText = "INSERT INTO rebuild_skipped VALUES (@path)";
                insert.Parameters.AddWithValue("@path", entry.Path);
                insert.ExecuteNonQuery();
            }
            var report = backup + ".rebuild-report.txt";
            await File.WriteAllLinesAsync(report, skipped.Select(x => $"{x.Path}: {x.Error} � existing library entry retained, if present; new file omitted."), ct);
            using (var transaction = live.BeginTransaction())
            {
                using var command = live.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO Tracks (FilePath,FileName,Title,Artist,Genre,DurationMs,IntroMs,OutroMs,IsAustralian,Country,Explicit,ReleaseYear,ReleaseDecade,LastScanned)
                    SELECT FilePath,FileName,Title,Artist,Genre,DurationMs,IntroMs,OutroMs,IsAustralian,Country,Explicit,ReleaseYear,ReleaseDecade,LastScanned FROM rebuilt.Tracks WHERE 1
                    ON CONFLICT(FilePath) DO UPDATE SET FileName=excluded.FileName,Title=excluded.Title,Artist=excluded.Artist,
                    Genre=excluded.Genre,DurationMs=excluded.DurationMs,IntroMs=COALESCE(excluded.IntroMs,Tracks.IntroMs),
                    OutroMs=COALESCE(excluded.OutroMs,Tracks.OutroMs),IsAustralian=excluded.IsAustralian,
                    Country=COALESCE(excluded.Country,Tracks.Country),Explicit=excluded.Explicit,
                    ReleaseYear=excluded.ReleaseYear,ReleaseDecade=excluded.ReleaseDecade,LastScanned=excluded.LastScanned;
                    DELETE FROM Tracks WHERE FilePath NOT IN (SELECT FilePath FROM rebuilt.Tracks) AND FilePath COLLATE NOCASE NOT IN (SELECT FilePath FROM rebuild_skipped);
                    """;
                ct.ThrowIfCancellationRequested();
                command.ExecuteNonQuery();
                transaction.Commit();
            }
            using var detach = live.CreateCommand();
            detach.CommandText = "DETACH DATABASE rebuilt; DROP TABLE rebuild_skipped;";
            detach.ExecuteNonQuery();
            return (files.Count - skipped.Count, backup, skipped.Count, report);
        }
        finally
        {
            using var pool = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = staging, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
            SqliteConnection.ClearPool(pool);
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                try { File.Delete(staging + suffix); } catch (IOException) { }
        }
    }
}

