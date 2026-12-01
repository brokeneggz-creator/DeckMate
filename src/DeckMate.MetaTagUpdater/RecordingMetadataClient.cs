using System.Net.Http;
using System.Text.Json;

namespace DeckMate.MetaTagUpdater;

public record RecordingMetadata(string? Title, string[] Artists, string[] Genres);

public static class RecordingMetadataClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime NextRequest = DateTime.MinValue;

    public static async Task<RecordingMetadata> LookupAsync(string id, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out _)) throw new InvalidOperationException("Invalid MusicBrainz recording ID.");
        await Gate.WaitAsync(ct);
        try
        {
            var delay = NextRequest - DateTime.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            NextRequest = DateTime.UtcNow.AddMilliseconds(1100);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://musicbrainz.org/ws/2/recording/{id}?inc=artist-credits+genres&fmt=json");
            request.Headers.UserAgent.ParseAdd("DeckMate-MetaTagUpdater/1.0 (Windows desktop music library tagger)");
            using var response = await Http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync(ct));
        }
        finally { Gate.Release(); }
    }

    public static RecordingMetadata Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
        var artists = root.TryGetProperty("artist-credit", out var credits)
            ? credits.EnumerateArray().Where(x => x.TryGetProperty("name", out _))
                .Select(x => x.GetProperty("name").GetString()!).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray()
            : Array.Empty<string>();
        var genres = root.TryGetProperty("genres", out var g)
            ? g.EnumerateArray().Where(x => x.TryGetProperty("count", out var c) && c.GetInt32() > 0)
                .OrderByDescending(x => x.GetProperty("count").GetInt32())
                .ThenBy(x => x.GetProperty("name").GetString(), StringComparer.OrdinalIgnoreCase)
                .Select(x => x.GetProperty("name").GetString()!).Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<string>();
        return new(title, artists, genres);
    }
}
