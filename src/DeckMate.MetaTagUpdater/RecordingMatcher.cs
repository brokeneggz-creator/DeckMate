using System.Text.RegularExpressions;

namespace DeckMate.MetaTagUpdater;

/// <summary>Compares a MusicBrainz recording's title/artist (as returned by AcoustID) against the title/
/// artist already known for the file, so a fingerprint ID that's linked to more than one distinct
/// recording (a real, if uncommon, data-quality issue in the AcoustID database) can't pull an unrelated
/// song's release dates into the year calculation.</summary>
public static class RecordingMatcher
{
    private static readonly Regex NonAlphanumeric = new(@"[^a-z0-9]+", RegexOptions.Compiled);

    public static bool IsLikelyMatch(string knownArtist, string knownTitle, string? candidateArtist, string? candidateTitle)
    {
        var title = Normalize(knownTitle);
        var candTitle = Normalize(candidateTitle);
        if (title.Length == 0 || candTitle.Length == 0) return false;
        if (!title.Contains(candTitle) && !candTitle.Contains(title)) return false;

        var artist = Normalize(knownArtist);
        var candArtist = Normalize(candidateArtist);
        if (artist.Length == 0 || candArtist.Length == 0) return true; // nothing to compare against — don't block on missing data
        return artist.Contains(candArtist) || candArtist.Contains(artist);
    }

    private static string Normalize(string? value) =>
        value is null ? "" : NonAlphanumeric.Replace(value.ToLowerInvariant(), "");
}
