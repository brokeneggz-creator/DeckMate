using DeckMate.Core;

namespace DeckMate.Scanner;

/// <summary>
/// Watches configured folders for MP3 changes and keeps the library DB in sync incrementally,
/// instead of re-scanning everything. Changes are debounced so a file mid-copy (which fires many
/// rapid Changed events) is only read once it's quiet for a bit.
/// </summary>
public sealed class FolderWatchService : IDisposable
{
    private const int DebounceMs = 3000;

    private readonly LibraryScanner _scanner;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Dictionary<string, Timer> _pendingUpdates = new();
    private readonly object _lock = new();

    public FolderWatchService(LibraryScanner scanner)
    {
        _scanner = scanner;
    }

    public void Watch(string folderPath)
    {
        var watcher = new FileSystemWatcher(folderPath)
        {
            IncludeSubdirectories = true,
            Filter = "*.mp3",
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };

        watcher.Created += (_, e) => ScheduleUpsert(e.FullPath);
        watcher.Changed += (_, e) => ScheduleUpsert(e.FullPath);
        watcher.Deleted += (_, e) => HandleDelete(e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            HandleDelete(e.OldFullPath);
            ScheduleUpsert(e.FullPath);
        };
        watcher.Error += (_, e) =>
            Console.WriteLine($"Watcher error on {folderPath}: {e.GetException().Message}");

        watcher.EnableRaisingEvents = true;
        _watchers.Add(watcher);
        Console.WriteLine($"Watching: {folderPath}");
    }

    private void ScheduleUpsert(string filePath)
    {
        if (!LibraryScanner.IsSupportedFile(filePath)) return;

        lock (_lock)
        {
            if (_pendingUpdates.TryGetValue(filePath, out var existing))
            {
                existing.Change(DebounceMs, Timeout.Infinite);
                return;
            }

            var timer = new Timer(_ => RunUpsert(filePath), null, DebounceMs, Timeout.Infinite);
            _pendingUpdates[filePath] = timer;
        }
    }

    private void RunUpsert(string filePath)
    {
        lock (_lock)
        {
            if (_pendingUpdates.Remove(filePath, out var timer))
                timer.Dispose();
        }

        if (!File.Exists(filePath)) return; // deleted again before the debounce fired

        try
        {
            _scanner.ScanFileAsync(filePath).GetAwaiter().GetResult();
            Console.WriteLine($"Updated: {filePath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to scan {filePath}: {ex.Message}");
        }
    }

    private void HandleDelete(string filePath)
    {
        if (!LibraryScanner.IsSupportedFile(filePath)) return;

        try
        {
            _scanner.RemoveFileAsync(filePath).GetAwaiter().GetResult();
            Console.WriteLine($"Removed: {filePath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to remove {filePath}: {ex.Message}");
        }
    }

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();
        _watchers.Clear();

        lock (_lock)
        {
            foreach (var timer in _pendingUpdates.Values)
                timer.Dispose();
            _pendingUpdates.Clear();
        }
    }
}
