using System.Collections.Generic;
using System.ComponentModel;

namespace Kavita.Models.Entities.Enums;

public enum MediaErrorReason
{
    [Description("Unknown")]
    Unknown = 0,
    [Description("Parse Failed")]
    ParseFailed = 1,
    [Description("No Series Name")]
    NoSeriesName = 2,
    [Description("Unreadable Archive")]
    UnreadableArchive = 3,
    [Description("Corrupt Epub")]
    CorruptEpub = 5,
    [Description("No Pages")]
    NoPages = 6,
    [Description("Cover Failed")]
    CoverFailed = 7,
    [Description("Word Count Failed")]
    WordCountFailed = 8,
    [Description("I/O Error")]
    IoError = 9,
    [Description("Metadata Unreadable")]
    MetadataUnreadable = 10,
    [Description("Epub Not Strict")]
    EpubNotStrict = 11,
    [Description("Ambiguous Series")]
    AmbiguousSeries = 12,
    [Description("Kepub Conversion Failed")]
    KepubConversionFailed = 13,
    // Kavita-mod: the organizer's reasons, kept well away from upstream's range (0.9.2 replaced free-text messages with reasons)
    /// <summary>
    /// Kavita-mod: the file could not be read to checksum it
    /// </summary>
    [Description("Checksum Failed")]
    ChecksumFailed = 100,
    /// <summary>
    /// Kavita-mod: the content fingerprint could not be worked out (the file is not the zip its extension says)
    /// </summary>
    [Description("Fingerprint Failed")]
    FingerprintFailed = 101,
    /// <summary>
    /// Kavita-mod: a file that does not belong in a managed library folder could not be moved to Import or removed
    /// </summary>
    [Description("Out Of Place")]
    OutOfPlace = 102,
}

public static class MediaErrorReasons
{
    /// <summary>
    /// The scanner still imported a file with one of these, so it is not a file that "could not be read"
    /// </summary>
    public static readonly HashSet<MediaErrorReason> Imported = [MediaErrorReason.MetadataUnreadable, MediaErrorReason.EpubNotStrict];
}
