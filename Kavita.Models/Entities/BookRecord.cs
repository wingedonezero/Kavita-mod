using System;

namespace Kavita.Models.Entities;

/// <summary>
/// Kavita-mod: the organizer's own record of one book file: every detail known about it, where each came from, and
/// the ids it has at outside sources. Kavita reads a book's details from here first; the file holds what its format can.
/// </summary>
public class BookRecord
{
    public int Id { get; set; }
    /// <summary>The book's current full path, normalised the way Kavita stores file paths</summary>
    public required string FilePath { get; set; }
    /// <summary>Kavita's file row, once Kavita has scanned the file in</summary>
    public int? MangaFileId { get; set; }
    public MangaFile? MangaFile { get; set; }
    public int? LibraryId { get; set; }
    /// <summary>Content fingerprint, to recognise the book if it turns up again (e.g. back in Import)</summary>
    public string? ContentFingerprint { get; set; }
    /// <summary>CRC32 of the file as filed</summary>
    public string? FileCrc32 { get; set; }
    /// <summary>How the book was named when filed (BookKind), so it can be filed the same way if it comes back</summary>
    public int? Kind { get; set; }
    /// <summary>Year the series began, as used in its folder name</summary>
    public string? StartYear { get; set; }
    /// <summary>Edition label, if any</summary>
    public string? Edition { get; set; }
    /// <summary>Every detail, as JSON (BookMetadata)</summary>
    public required string DetailsJson { get; set; }
    /// <summary>Where each field came from, as JSON: field name → source (e.g. "ranobedb", "manual", "file")</summary>
    public string? SourcesJson { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}
