namespace DeckMate.Core;

/// <summary>Read-only library scans treat artwork as opaque frames, without parsing pictures.</summary>
public static class LibraryTagReader
{
    [ThreadStatic] private static bool _ignorePictures;

    static LibraryTagReader()
    {
        TagLib.Id3v2.FrameFactory.AddFrameCreator((data, offset, header, version) =>
        {
            var id = header.FrameId.ToString();
            return _ignorePictures && (id == "APIC" || id == "PIC")
                ? new TagLib.Id3v2.UnknownFrame(data.Mid(offset), version)
                : null;
        });
    }

    public static TagLib.File Open(string path)
    {
        var previous = _ignorePictures;
        _ignorePictures = true;
        try { return TagLib.File.Create(path); }
        finally { _ignorePictures = previous; }
    }
}
