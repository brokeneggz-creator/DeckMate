using System.Text.RegularExpressions;

namespace DeckMate.Core;

/// <summary>Reads trailing station markers and the ARTIST - TITLE filename fallback.</summary>
public static class TrackMetadataParser
{
    private static readonly Regex TrailingMarker = new(
        @"\s*(?:\(\s*(?<marker>a|e|explicit|explcit|explict)\s*\)|\[\s*(?<marker>a|e|explicit|explcit|explict)\s*\])\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static (string Name, bool Australian, bool Explicit) ReadMarkers(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var australian = false;
        var explicitTrack = false;
        while (true)
        {
            var match = TrailingMarker.Match(name);
            if (!match.Success) break;
            if (match.Groups["marker"].Value.Equals("a", StringComparison.OrdinalIgnoreCase)) australian = true;
            else explicitTrack = true;
            name = name[..match.Index];
        }
        return (name, australian, explicitTrack);
    }

    public static bool HasAustralianMarker(string fileName) => ReadMarkers(fileName).Australian;
    public static bool HasExplicitMarker(string fileName) => ReadMarkers(fileName).Explicit;

    public static bool TryParseFileName(string fileName, out string? artist, out string? title)
    {
        artist = title = null;
        var name = ReadMarkers(fileName).Name;
        var separator = name.IndexOf(" - ", StringComparison.Ordinal);
        if (separator <= 0 || separator >= name.Length - 3) return false;
        artist = name[..separator].Trim();
        title = name[(separator + 3)..].Trim();
        return artist.Length > 0 && title.Length > 0;
    }
}
