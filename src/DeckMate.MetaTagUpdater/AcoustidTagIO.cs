using System.Linq;

namespace DeckMate.MetaTagUpdater;

/// <summary>Reads/writes the "Acoustid Id" TXXX frame — the same tag Picard writes when it identifies a
/// track via AcoustID, so a track tagged once (by Picard or by this tool) is recognized by the other.</summary>
public static class AcoustidTagIO
{
    private const string FrameDescription = "Acoustid Id";

    public static string? GetAcoustidId(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is not TagLib.Id3v2.Tag id3v2) return null;

        foreach (var frame in id3v2)
        {
            if (frame is TagLib.Id3v2.UserTextInformationFrame txxx &&
                string.Equals(txxx.Description, FrameDescription, StringComparison.OrdinalIgnoreCase))
            {
                var value = txxx.Text.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }
        return null;
    }

    public static void SetAcoustidId(TagLib.File file, string acoustId)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2, true) is not TagLib.Id3v2.Tag id3v2) return;

        var existing = id3v2.Where(f => f is TagLib.Id3v2.UserTextInformationFrame u &&
            string.Equals(u.Description, FrameDescription, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var frame in existing)
            id3v2.RemoveFrame(frame);

        var newFrame = new TagLib.Id3v2.UserTextInformationFrame(FrameDescription) { Text = new[] { acoustId } };
        id3v2.AddFrame(newFrame);
    }
}
