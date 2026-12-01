using DeckMate.MetaTagUpdater;
using DeckMate.Core;
using DeckMate.Data;
if (args.Contains("--abba-write-check"))
{
    var copy = Path.Combine(Environment.CurrentDirectory, "test-host", "abba-write-check.mp3");
    using (var f = TagLib.File.Create(copy))
    {
        Console.WriteLine($"Before: year={f.Tag.Year}; verified={VerificationTag.IsCurrent(f)}");
        f.Tag.Year = 1976;
        VerificationTag.Mark(f);
        f.Save();
    }
    using (var f = TagLib.File.Create(copy))
    {
        Console.WriteLine($"Reopened: year={f.Tag.Year}; verified={VerificationTag.IsCurrent(f)}");
        if (f.Tag.Year != 1976 || !VerificationTag.IsCurrent(f)) throw new Exception("ABBA copy did not retain updates");
    }
    return;
}
var source = Directory.EnumerateFiles(@"C:\TestMusic", "*.mp3", SearchOption.AllDirectories).First();
var folder = Path.Combine(Environment.CurrentDirectory, "test-host", "metadata-checks", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
var path = Path.Combine(folder, "Artist - Song (a) [e].mp3");
File.Copy(source, path);
using (var file = TagLib.File.Create(path))
{
    file.Tag.Title = "Song"; file.Tag.Performers = new[] { "Artist" }; file.Tag.Genres = Array.Empty<string>();
    file.Tag.Year = 2022; file.Tag.Album = "Preserve this album";
    AcoustidTagIO.SetAcoustidId(file, "existing-id");
    file.Save();
}
var service = new Fake();
var logs = new List<string>();
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service);
using (var file = TagLib.File.Create(path))
{
    Check(file.Tag.Year == 1976, "year");
    Check(file.Tag.FirstGenre == "pop", "genre updated");
    Check(file.Tag.Album == "Preserve this album", "unrelated tag preserved");
}
Check(service.Fingerprints == 0, "existing ID skips fingerprint");
Check(logs.Any(x => x.Contains("GENRE SAVED")), "genre log");
using (var file = TagLib.File.Create(path)) Check(VerificationTag.IsCurrent(file), "verification persisted");
var lookups = service.Lookups;
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service);
Check(service.Lookups == lookups, "verified file skips network");
Check(logs.Any(x => x.Contains("SKIPPED: already checked")), "skip logged");
using (var file = TagLib.File.Create(path))
{
    file.Tag.Genres = new[] { "changed" };
    Check(!VerificationTag.IsCurrent(file), "metadata edits invalidate marker");
}
service.Genres = Array.Empty<string>();
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service, recheckVerified: true);
using (var file = TagLib.File.Create(path)) Check(VerificationTag.IsCurrent(file), "genre absence does not block year verification");
using (var file = TagLib.File.Create(path)) Check(file.Tag.FirstGenre == "pop", "missing genre preserves value");
service.Title = "Different recording";
service.Genres = new[] { "rock" };
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service, recheckVerified: true);
using (var file = TagLib.File.Create(path)) Check(file.Tag.FirstGenre == "pop", "identity mismatch preserves genre");
service.Title = "Song";
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service, recheckVerified: true);
using (var file = TagLib.File.Create(path)) Check(file.Tag.FirstGenre == "pop", "existing genre not replaced by online rock");
service.RecordingId = null;
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service, recheckVerified: true);
using (var file = TagLib.File.Create(path)) Check(VerificationTag.IsCurrent(file), "multiple recordings do not block successful year check");
service.Year = null;
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service, recheckVerified: true);
using (var file = TagLib.File.Create(path)) Check(VerificationTag.IsCurrent(file), "completed lookup without year is checkpointed");
service.RecordingId = "mock-recording";
service.Year = 1976;
service.FailMetadata = true;
await AcoustidYearFixPass.RunAsync(folder, "fake", true, "fake", logs.Add, () => false, default, services: service, recheckVerified: true);
using (var file = TagLib.File.Create(path)) Check(!VerificationTag.IsCurrent(file), "request failure remains retryable");
service.FailMetadata = false;
Console.WriteLine("PASS: genre fill-only, existing genre preserved, multiple recording year verification, missing year retry.");
var parsed = RecordingMetadataClient.Parse("""{"title":"Song","artist-credit":[{"name":"Artist"}],"genres":[{"name":"rock","count":2},{"name":"pop","count":5},{"name":"noise","count":-1}]}""");
Check(parsed.Genres.SequenceEqual(new[] {"pop","rock"}), "genre vote ordering");
var track = TrackFileReader.ReadFromFile(path);
Check(track.Explicit && track.IsAustralian && track.ReleaseDecade == 1970 && track.DurationMs > 0, "local fields");
var db = Path.Combine(folder, "rebuild-test.db");
var repo = new SqliteMusicLibraryRepository(db);
await repo.UpsertAsync(track);
await repo.UpsertAsync(new Track { FilePath = Path.Combine(folder, "stale.mp3"), FileName = "stale.mp3" });
var originalId = (await repo.GetAllAsync()).Single(x => x.FilePath == path).Id;
var rebuild = await LibraryRebuilder.RebuildAsync(db, new[] { folder }, _ => {});
var rows = await repo.GetAllAsync();
Check(rows.Count == 1 && rows[0].Id == originalId, "rebuild removes stale and retains track ID");
Check(File.Exists(rebuild.Backup), "backup exists");
var backupRepo = new SqliteMusicLibraryRepository(rebuild.Backup);
Check((await backupRepo.GetAllAsync()).Count == 2, "backup retains old library");
try { await LibraryRebuilder.RebuildAsync(db, new[] { Path.Combine(folder, "missing") }, _ => {}); throw new Exception("missing folder accepted"); }
catch (DirectoryNotFoundException) { }
Check((await repo.GetAllAsync()).Count == 1, "missing folder preserves database");
var broken = Path.Combine(folder, "Broken - Artwork.mp3");
var header = new byte[] { 73,68,51,3,0,0,0,0,0,14, 65,80,73,67,0,0,0,4,0,0, 0,0,0,0 };
var originalBytes = File.ReadAllBytes(path);
var tagSize = (originalBytes[6] << 21) | (originalBytes[7] << 14) | (originalBytes[8] << 7) | originalBytes[9];
var newSize = tagSize + 14;
var newHeader = originalBytes.Take(10).ToArray();
for (var i = 0; i < 4; i++) newHeader[9-i] = (byte)((newSize >> (7*i)) & 127);
File.WriteAllBytes(broken, newHeader.Concat(header.Skip(10)).Concat(originalBytes.Skip(10)).ToArray());
var beforeRead = File.ReadAllBytes(broken);
try { using var invalid = TagLib.File.Create(broken); throw new Exception("Fixture did not reproduce corrupt artwork"); }
catch (Exception ex) when (ex.Message.Contains("picture frame", StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("Reproduced: " + ex.Message); }
await repo.UpsertAsync(new Track { FilePath = broken, FileName = Path.GetFileName(broken), Title = "Keep existing title", ReleaseYear = 1980 });
var partial = await LibraryRebuilder.RebuildAsync(db, new[] { folder }, _ => {});
Check(partial.Skipped == 0 && partial.Count == 2, "picture ignored and track scanned");
var recovered = (await repo.GetAllAsync()).Single(x => x.FilePath == broken);
Check(recovered.Title == "Song" && recovered.Genre == "pop" && recovered.ReleaseYear == 1976 && recovered.DurationMs > 0, "metadata and duration recovered despite artwork");
Check(beforeRead.SequenceEqual(File.ReadAllBytes(broken)), "file bytes unchanged");
Check(string.IsNullOrWhiteSpace(File.ReadAllText(partial.Report)), "no picture error reported");
Console.WriteLine("PASS: malformed picture ignored; title, genre, year and duration recovered; file bytes unchanged.");
var filterDb = new SqliteMusicLibraryRepository(Path.Combine(folder, "folder-filter.db"));
foreach (var directory in new[] { "Rock", "Pop", "Rockabilly" })
    await filterDb.UpsertAsync(new Track { FilePath = Path.Combine(folder, directory, "song.mp3"), FileName = "song.mp3", Title = "Song", Genre = "Test" });
var filter = new DeckMate.Playout.ViewModels.LibrarySearchViewModel(filterDb);
await Task.Delay(600);
Check(filter.Results.Count == 3 && filter.Folders.Count == 3, "no selection shows all");
filter.Folders.Single(x => x.Label == "Rock").IsSelected = true;
await Task.Delay(400);
Check(filter.Results.Count == 1 && filter.Results[0].FolderName == "Rock", "exact folder selection");
filter.Folders.Single(x => x.Label == "Pop").IsSelected = true;
await Task.Delay(400);
Check(filter.Results.Count == 2, "multiple folders use OR");
filter.ClearFoldersCommand.Execute(null);
await Task.Delay(400);
Check(filter.Results.Count == 3 && filter.FolderSummary == "All folders", "clear restores all");
Console.WriteLine("PASS: folder dropdown default, exact selection, multiple selection and clear.");
Console.WriteLine("PASS: rebuild, stale removal, stable IDs, readable backup, missing folder protection.");
Console.WriteLine("PASS: verification persistence, network skip, invalidation, forced recheck, incomplete retry, year, genre update/preservation, identity rejection, unrelated tags, ID reuse, logs and local fields. Copies only; no network requests.");
static void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
class Fake : YearLookupServices
{
    public int Fingerprints;
    public int Lookups;
    public bool FailMetadata;
    public int? Year = 1976;
    public string? RecordingId = "mock-recording";
    public string Title = "Song";
    public string[] Genres = new[] { "pop" };
    public override Task<AcoustidLookupResult?> ById(string key, string id, string artist, string title, CancellationToken ct) =>
        Result(id);
    private Task<AcoustidLookupResult?> Result(string id) { Lookups++; return Task.FromResult<AcoustidLookupResult?>(new(id, Year, RecordingId)); }
    public override Task<RecordingMetadata> Metadata(string id, CancellationToken ct) => FailMetadata ? Task.FromException<RecordingMetadata>(new TimeoutException("Test timeout")) : Task.FromResult(new RecordingMetadata(Title, new[] {"Artist"}, Genres));
    public override Task<FingerprintResult?> Fingerprint(string exe, string path, CancellationToken ct) { Fingerprints++; throw new Exception("Should not fingerprint"); }
}
