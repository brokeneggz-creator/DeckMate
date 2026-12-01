using System.Diagnostics;
using System.IO;
using DeckMate.Core;

namespace DeckMate.MetaTagUpdater;

public record AcoustidYearFixSummary(int FilesChecked, int YearsFixed, int IdsSaved, int Failed);
public record TaggingProgress(int Completed, int Total, string FileName);

/// <summary>Dependency seam for testing identity reuse without network calls or fingerprinting.</summary>
public class YearLookupServices
{
    public virtual Task<AcoustidLookupResult?> ById(string key, string id, string artist, string title, CancellationToken ct) =>
        AcoustidClient.LookupByTrackIdAsync(key, id, artist, title, ct);
    public virtual Task<AcoustidLookupResult?> ByFingerprint(string key, FingerprintResult fingerprint, string artist, string title, CancellationToken ct) =>
        AcoustidClient.LookupByFingerprintAsync(key, fingerprint.Fingerprint, fingerprint.DurationSeconds, artist, title, ct);
    public virtual Task<RecordingMetadata> Metadata(string id, CancellationToken ct) => RecordingMetadataClient.LookupAsync(id, ct);
    public virtual Task<FingerprintResult?> Fingerprint(string exe, string path, CancellationToken ct) => FpcalcRunner.ComputeAsync(exe, path, ct);
}

public static class AcoustidYearFixPass
{
    private static bool SameIdentity(string? first, string? second)
    {
        static string Normalize(string? value) => new((value ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var a = Normalize(first);
        return a.Length > 0 && a == Normalize(second);
    }

    private static readonly TimeSpan RequestSpacing = TimeSpan.FromMilliseconds(350);

    public static async Task<AcoustidYearFixSummary> RunAsync(
        string folder, string apiKey, bool allowFingerprinting, string? fpcalcPath,
        Action<string> onLog, Func<bool> isPaused, CancellationToken ct,
        Action<TaggingProgress>? onProgress = null, YearLookupServices? services = null, bool recheckVerified = false)
    {
        services ??= new YearLookupServices();
        var files = Directory.EnumerateFiles(folder, "*.mp3", SearchOption.AllDirectories).ToArray();
        var cache = new Dictionary<(string Id, string Artist, string Title), AcoustidLookupResult?>();
        var metadataCache = new Dictionary<string, RecordingMetadata>();
        var completed = 0; var fixedCount = 0; var savedIds = 0; var failed = 0;
        foreach (var path in files)
        {
            ct.ThrowIfCancellationRequested();
            while (isPaused()) await Task.Delay(250, ct);
            var name = Path.GetFileName(path);
            var prefix = $"[{completed + 1}/{files.Length}] {name}: ";
            var timer = Stopwatch.StartNew();
            var finished = false;
            onProgress?.Invoke(new(completed, files.Length, name));
            onLog(prefix + $"reading existing metadata from {path}.");
            try
            {
                using var file = TagLib.File.Create(path);
                if (!recheckVerified && VerificationTag.IsCurrent(file))
                {
                    onLog(prefix + "SKIPPED: already checked; no online lookup or fingerprinting.");
                    finished = true; continue;
                }
                if (recheckVerified)
                {
                    VerificationTag.Clear(file);
                    ct.ThrowIfCancellationRequested();
                    file.Save();
                }
                onLog(prefix + $"LOCAL: duration {file.Properties.Duration.TotalSeconds:F1}s; folder {Path.GetFileName(Path.GetDirectoryName(path))}; Explicit={TrackMetadataParser.HasExplicitMarker(name)}; Australian={TrackMetadataParser.HasAustralianMarker(name)} (filename rules). Intro/Outro cues and Country tags preserved; not inferred from online metadata.");
                var embeddedId = AcoustidTagIO.GetAcoustidId(file)?.Trim();
                onLog(prefix + (embeddedId is not null
                    ? $"using existing AcoustID {embeddedId}; fingerprinting skipped."
                    : "no existing AcoustID tag."));
                var title = string.IsNullOrWhiteSpace(file.Tag.Title) ? null : file.Tag.Title.Trim();
                var artist = string.IsNullOrWhiteSpace(file.Tag.FirstPerformer) ? null : file.Tag.FirstPerformer.Trim();
                if (title is null || artist is null)
                {
                    TrackMetadataParser.TryParseFileName(name, out var parsedArtist, out var parsedTitle);
                    title ??= parsedTitle; artist ??= parsedArtist;
                }
                if (title is null) { onLog(prefix + "skipped: no title to validate a recording match; year unchanged."); finished=true; continue; }
                artist ??= "";
                var currentYear = file.Tag.Year == 0 ? (int?)null : (int)file.Tag.Year;
                var oldYear = currentYear?.ToString() ?? "(none)";
                AcoustidLookupResult? result;
                var newlyIdentified = false;
                var stage = Stopwatch.StartNew();
                if (embeddedId is not null)
                {
                    var key = (embeddedId, artist, title);
                    if (cache.TryGetValue(key, out result)) onLog(prefix + "reusing this run's cached lookup.");
                    else
                    {
                        onLog(prefix + "requesting AcoustID metadata…");
                        try { result = await services.ById(apiKey, embeddedId, artist, title, ct); }
                        finally { await Task.Delay(RequestSpacing, ct); }
                        cache[key] = result;
                        onLog(prefix + $"lookup completed in {stage.Elapsed.TotalSeconds:F1}s.");
                    }
                }
                else if (allowFingerprinting && fpcalcPath is not null)
                {
                    onLog(prefix + "generating fingerprint with Chromaprint…");
                    var fingerprint = await services.Fingerprint(fpcalcPath, path, ct);
                    onLog(prefix + $"fingerprint step took {stage.Elapsed.TotalSeconds:F1}s.");
                    if (fingerprint is null) { onLog(prefix + "fingerprint failed; year unchanged."); finished=true; continue; }
                    stage.Restart();
                    onLog(prefix + "looking up generated fingerprint…");
                    try { result = await services.ByFingerprint(apiKey, fingerprint, artist, title, ct); }
                    finally { await Task.Delay(RequestSpacing, ct); }
                    onLog(prefix + $"lookup completed in {stage.Elapsed.TotalSeconds:F1}s.");
                    newlyIdentified = true;
                }
                else
                {
                    onLog(prefix + (allowFingerprinting ? "fpcalc unavailable" : "fingerprinting disabled") + $"; skipped, year remains {oldYear}.");
                    finished=true; continue;
                }
                if (result is null)
                {
                    onLog(prefix + $"No accepted match; year remains {oldYear}. Check completed without a match.");
                    VerificationTag.Mark(file);
                    ct.ThrowIfCancellationRequested();
                    file.Save();
                    using var reopened = TagLib.File.Create(path);
                    if (!VerificationTag.IsCurrent(reopened)) throw new IOException("Checked flag did not persist.");
                    onLog(prefix + "CHECKED: completed without a match; saved checkpoint confirmed by reopening.");
                    finished=true; continue;
                }
                var metadataChanges = new List<string>();
                var requestFailed = false;
                if (result.RecordingId is string recordingId)
                {
                    try
                    {
                        onLog(prefix + $"validating Title, Artist and Genre against MusicBrainz recording {recordingId}�");
                        if (!metadataCache.TryGetValue(recordingId, out var metadata))
                        {
                            metadata = await services.Metadata(recordingId, ct);
                            metadataCache[recordingId] = metadata;
                        }
                        else onLog(prefix + "using cached MusicBrainz metadata.");
                        if (SameIdentity(title, metadata.Title) && SameIdentity(artist, metadata.Artists.FirstOrDefault()))
                        {
                            if (file.Tag.Title != metadata.Title)
                            {
                                metadataChanges.Add($"TITLE SAVED: {file.Tag.Title ?? "(none)"} -> {metadata.Title}");
                                file.Tag.Title = metadata.Title;
                            }
                            else onLog(prefix + "Title validated; unchanged.");
                            if (!file.Tag.Performers.SequenceEqual(metadata.Artists))
                            {
                                metadataChanges.Add($"ARTIST SAVED: {string.Join("; ", file.Tag.Performers)} -> {string.Join("; ", metadata.Artists)}");
                                file.Tag.Performers = metadata.Artists;
                            }
                            else onLog(prefix + "Artist validated; unchanged.");
                            if (file.Tag.Genres.Any(g => !string.IsNullOrWhiteSpace(g)))
                                onLog(prefix + "Genre already present; left unchanged.");
                            else if (metadata.Genres.Length == 0)
                                onLog(prefix + "Genre unavailable for this recording; existing Genre preserved.");
                            else if (!file.Tag.Genres.SequenceEqual(metadata.Genres, StringComparer.OrdinalIgnoreCase))
                            {
                                metadataChanges.Add($"GENRE SAVED: {string.Join("; ", file.Tag.Genres)} -> {string.Join("; ", metadata.Genres)}");
                                file.Tag.Genres = metadata.Genres;
                            }
                            else onLog(prefix + "Genre validated; unchanged.");
                        }
                        else onLog(prefix + "Title/Artist identity differs or is incomplete; Title, Artist and Genre preserved for review.");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        failed++; requestFailed = true;
                        onLog(prefix + $"MusicBrainz validation failed ({ex.Message}); existing Title/Artist/Genre preserved; continuing year update.");
                    }
                }
                else onLog(prefix + "No unique MusicBrainz recording match; Title, Artist and Genre preserved for review.");
                var yearChanged = result.OldestYear is int year && year != currentYear;
                if (newlyIdentified) AcoustidTagIO.SetAcoustidId(file, result.AcoustId);
                if (yearChanged) file.Tag.Year = (uint)result.OldestYear!.Value;
                var fullyVerified = !requestFailed;
                if (fullyVerified) VerificationTag.Mark(file);
                if (newlyIdentified || yearChanged || metadataChanges.Count > 0 || fullyVerified)
                {
                    ct.ThrowIfCancellationRequested();
                    stage.Restart();
                    var expectedTitle = file.Tag.Title;
                    var expectedArtists = file.Tag.Performers;
                    var expectedGenres = file.Tag.Genres;
                    var expectedYear = file.Tag.Year;
                    var expectedId = AcoustidTagIO.GetAcoustidId(file);
                    file.Save();
                    using var saved = TagLib.File.Create(path);
                    if (saved.Tag.Year != expectedYear || saved.Tag.Title != expectedTitle ||
                        !saved.Tag.Performers.SequenceEqual(expectedArtists) ||
                        !saved.Tag.Genres.SequenceEqual(expectedGenres) ||
                        AcoustidTagIO.GetAcoustidId(saved) != expectedId ||
                        (fullyVerified && !VerificationTag.IsCurrent(saved)))
                        throw new IOException($"Save verification failed for {path}: reopened tags differ from intended values. Reopened year={saved.Tag.Year}; expected={expectedYear}. Not confirmed saved.");
                    onLog(prefix + $"SAVE CONFIRMED by reopening file in {stage.Elapsed.TotalSeconds:F1}s: year={saved.Tag.Year}, verification={(VerificationTag.IsCurrent(saved) ? "valid" : "incomplete")}.");

                }
                onLog(prefix + (fullyVerified ? "CHECKED: processing completed; saved checkpoint means future runs will skip this file." : "INCOMPLETE: request failed; not marked checked, eligible for a future retry."));
                foreach (var change in metadataChanges) onLog(prefix + change);
                onLog(prefix + $"Decade derived from saved year: {(file.Tag.Year == 0 ? "(none)" : (file.Tag.Year / 10 * 10).ToString())}.");
                if (newlyIdentified) { savedIds++; onLog(prefix + $"saved new AcoustID {result.AcoustId}; future runs can reuse it."); }
                if (yearChanged) { fixedCount++; onLog(prefix + $"YEAR SAVED: {oldYear} -> {result.OldestYear}."); }
                else if (result.OldestYear is not null) onLog(prefix + $"year unchanged: {oldYear}.");
                else onLog(prefix + $"no usable date for a matching recording; year remains {oldYear}.");
                finished=true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { onLog(prefix + "cancelled."); throw; }
            catch (OperationCanceledException) { failed++; finished=true; onLog(prefix + $"lookup timed out after {timer.Elapsed.TotalSeconds:F1}s; file not saved."); }
            catch (Exception ex) { failed++; finished=true; onLog(prefix + $"failed after {timer.Elapsed.TotalSeconds:F1}s: {ex.Message}"); }
            finally
            {
                if (finished) { completed++; onLog(prefix + $"finished in {timer.Elapsed.TotalSeconds:F1}s."); }
                onProgress?.Invoke(new(completed, files.Length, name));
            }
        }
        return new(completed, fixedCount, savedIds, failed);
    }
}
