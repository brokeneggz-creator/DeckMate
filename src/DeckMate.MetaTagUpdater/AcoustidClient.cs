using System.Net.Http;
using System.Text.Json;

namespace DeckMate.MetaTagUpdater;

public record AcoustidLookupResult(string AcoustId, int? OldestYear, string? RecordingId = null);

/// <summary>Talks to the AcoustID web service directly (not through beets) so this tool can look up a
/// track by an ID already embedded in the file — skipping fingerprinting entirely — and, for tracks with
/// no embedded ID, fingerprint once via fpcalc and record the result.
///
/// One AcoustID fingerprint ID can occasionally be linked to more than one distinct MusicBrainz
/// recording (duplicate/misattributed submissions in AcoustID's database). To avoid pulling in an
/// unrelated recording's release history, only recordings whose title/artist actually match the file's
/// own known title/artist are considered when computing the oldest year — this also means the result
/// never reflects a different song entirely, just this one's own release history.</summary>
public static class AcoustidClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private const int MinPlausibleYear = 1900;

    public static Task<AcoustidLookupResult?> LookupByTrackIdAsync(string apiKey, string trackId, string knownArtist, string knownTitle, CancellationToken ct) =>
        QueryAsync($"https://api.acoustid.org/v2/lookup?client={Uri.EscapeDataString(apiKey.Trim())}&format=json&meta=recordings+releases&trackid={Uri.EscapeDataString(trackId.Trim())}",
            preferredId: trackId.Trim(), knownArtist, knownTitle, ct);

    public static Task<AcoustidLookupResult?> LookupByFingerprintAsync(string apiKey, string fingerprint, int durationSeconds, string knownArtist, string knownTitle, CancellationToken ct) =>
        QueryAsync($"https://api.acoustid.org/v2/lookup?client={Uri.EscapeDataString(apiKey.Trim())}&format=json&meta=recordings+releases&fingerprint={Uri.EscapeDataString(fingerprint)}&duration={durationSeconds}",
            preferredId: null, knownArtist, knownTitle, ct);

    private static async Task<AcoustidLookupResult?> QueryAsync(string url, string? preferredId, string knownArtist, string knownTitle, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"AcoustID returned HTTP {(int)response.StatusCode}: {ExtractErrorMessage(body) ?? body}");

        using var doc = JsonDocument.Parse(body);

        if (doc.RootElement.TryGetProperty("status", out var statusProp) && statusProp.GetString() == "error")
            throw new InvalidOperationException($"AcoustID reported an error: {ExtractErrorMessage(body) ?? body}");

        if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            return null;

        JsonElement? best = null;
        var bestScore = -1.0;
        foreach (var result in results.EnumerateArray())
        {
            if (preferredId is not null)
            {
                if (result.TryGetProperty("id", out var idProp) && idProp.GetString() == preferredId)
                {
                    best = result;
                    break;
                }
                continue;
            }
            var score = result.TryGetProperty("score", out var s) ? s.GetDouble() : 0;
            if (score > bestScore) { bestScore = score; best = result; }
        }
        if (best is null) return null;

        var matchedId = best.Value.TryGetProperty("id", out var midProp) ? midProp.GetString() : preferredId;
        if (matchedId is null) return null;

        int? oldestYear = null;
        var matchedRecordings = new HashSet<string>();
        var maxPlausibleYear = DateTime.UtcNow.Year + 1;
        if (best.Value.TryGetProperty("recordings", out var recordings))
        {
            foreach (var recording in recordings.EnumerateArray())
            {
                var candidateTitle = recording.TryGetProperty("title", out var titleProp) ? titleProp.GetString() : null;
                var candidateArtist = GetFirstArtistName(recording);
                if (!RecordingMatcher.IsLikelyMatch(knownArtist, knownTitle, candidateArtist, candidateTitle))
                    continue;

                if (recording.TryGetProperty("id", out var rid) && rid.GetString() is string recordingId) matchedRecordings.Add(recordingId);
                if (!recording.TryGetProperty("releases", out var releases)) continue;
                foreach (var release in releases.EnumerateArray())
                {
                    if (release.TryGetProperty("date", out var date) &&
                        date.TryGetProperty("year", out var yearProp) &&
                        yearProp.TryGetInt32(out var y) &&
                        y >= MinPlausibleYear && y <= maxPlausibleYear)
                    {
                        if (oldestYear is null || y < oldestYear) oldestYear = y;
                    }
                }
            }
        }

        return new AcoustidLookupResult(matchedId, oldestYear, matchedRecordings.Count == 1 ? matchedRecordings.Single() : null);
    }

    private static string? GetFirstArtistName(JsonElement recording)
    {
        if (!recording.TryGetProperty("artists", out var artists) || artists.GetArrayLength() == 0)
            return null;
        var first = artists[0];
        return first.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
    }

    private static string? ExtractErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("message", out var message))
                return message.GetString();
        }
        catch (JsonException)
        {
            // Body wasn't JSON (e.g. an HTML error page) — fall back to the raw body.
        }
        return null;
    }
}
