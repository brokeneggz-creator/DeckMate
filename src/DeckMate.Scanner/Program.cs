using DeckMate.Core;
using DeckMate.Data;
using DeckMate.Scanner;

if (args.Contains("--refresh-filename-flags"))
{
    var flagsRepository = new SqliteMusicLibraryRepository(LibraryPaths.ResolveDatabasePath(SettingsStore.Load()));
    Console.WriteLine($"Updated filename flags for {flagsRepository.RefreshFilenameFlags()} track(s). Audio files unchanged.");
    return 0;
}

if (args.Contains("--watch"))
    return await RunWatchModeAsync();

if (args.Length < 1)
{
    Console.WriteLine("Usage: DeckMate.Scanner <folder-to-scan> [database-path]");
    Console.WriteLine("   or: DeckMate.Scanner --watch   (continuously watches the folders configured in Settings > Library)");
    return 1;
}

var folderPath = args[0];
var databasePath = args.Length > 1 ? args[1] : LibraryPaths.ResolveDatabasePath(SettingsStore.Load());

Console.WriteLine($"Scanning: {folderPath}");
Console.WriteLine($"Database: {databasePath}");

var repository = new SqliteMusicLibraryRepository(databasePath);
var scanner = new LibraryScanner(repository);

var count = await scanner.ScanFolderAsync(folderPath);

Console.WriteLine($"Scanned {count} track(s).");
return 0;

async Task<int> RunWatchModeAsync()
{
    var settings = SettingsStore.Load();
    if (settings.ScanFolders.Count == 0)
    {
        Console.WriteLine("No scan folders configured in Settings > Library. Nothing to watch.");
        return 1;
    }

    var dbPath = LibraryPaths.ResolveDatabasePath(settings);
    Console.WriteLine($"Database: {dbPath}");

    var repo = new SqliteMusicLibraryRepository(dbPath);
    var libraryScanner = new LibraryScanner(repo);

    foreach (var folder in settings.ScanFolders)
    {
        if (!Directory.Exists(folder))
        {
            Console.WriteLine($"Skipping missing folder: {folder}");
            continue;
        }
        Console.WriteLine($"Initial scan: {folder}");
        var scanned = await libraryScanner.ScanFolderAsync(folder);
        Console.WriteLine($"  {scanned} track(s).");
    }

    using var watchService = new FolderWatchService(libraryScanner);
    foreach (var folder in settings.ScanFolders.Where(Directory.Exists))
        watchService.Watch(folder);

    Console.WriteLine("Watching for changes. Press Ctrl+C to stop.");

    var exitSignal = new TaskCompletionSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        exitSignal.TrySetResult();
    };
    AppDomain.CurrentDomain.ProcessExit += (_, _) => exitSignal.TrySetResult();

    await exitSignal.Task;
    return 0;
}
