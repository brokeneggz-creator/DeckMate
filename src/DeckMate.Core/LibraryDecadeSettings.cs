namespace DeckMate.Core;

public static class LibraryDecadeSettings
{
    public static IReadOnlyList<int> Defaults { get; } = Array.AsReadOnly(new[]
        { 1950, 1960, 1970, 1980, 1990, 2000, 2010, 2020 });

    public static int[] Normalize(IEnumerable<int>? decades) => (decades ?? Defaults)
        .Where(d => d >= 1000 && d <= 9990 && d % 10 == 0).Distinct().Order().ToArray();
}
