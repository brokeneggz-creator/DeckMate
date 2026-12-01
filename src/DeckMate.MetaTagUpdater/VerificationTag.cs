using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DeckMate.MetaTagUpdater;

public static class VerificationTag
{
    public const string Name = "DeckMate Checked";
    private record Stamp(int Version, DateTime VerifiedUtc, string MetadataHash);

    private static string Hash(TagLib.File file) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { file.Tag.Title, file.Tag.Performers, file.Tag.Genres, file.Tag.Year,
            AcoustId = AcoustidTagIO.GetAcoustidId(file) }))));

    public static bool IsCurrent(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is not TagLib.Id3v2.Tag tag) return false;
        var text = tag.OfType<TagLib.Id3v2.UserTextInformationFrame>()
            .FirstOrDefault(x => (x.Description.Equals(Name, StringComparison.OrdinalIgnoreCase) || x.Description.Equals("DeckMate Verified", StringComparison.OrdinalIgnoreCase)))?.Text.FirstOrDefault();
        if (text is null) return false;
        try
        {
            var stamp = JsonSerializer.Deserialize<Stamp>(text);
            return stamp is { Version: 1 } && stamp.MetadataHash == Hash(file);
        }
        catch (JsonException) { return false; }
    }

    public static void Clear(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is not TagLib.Id3v2.Tag tag) return;
        foreach (var frame in tag.OfType<TagLib.Id3v2.UserTextInformationFrame>()
            .Where(x => (x.Description.Equals(Name, StringComparison.OrdinalIgnoreCase) || x.Description.Equals("DeckMate Verified", StringComparison.OrdinalIgnoreCase))).ToArray()) tag.RemoveFrame(frame);
    }

    public static void Mark(TagLib.File file)
    {
        Clear(file);
        var tag = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
        tag.AddFrame(new TagLib.Id3v2.UserTextInformationFrame(Name)
        {
            Text = new[] { JsonSerializer.Serialize(new Stamp(1, DateTime.UtcNow, Hash(file))) }
        });
    }
}
