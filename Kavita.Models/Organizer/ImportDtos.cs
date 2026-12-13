using System.Collections.Generic;

namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: the organizer's settings
/// </summary>
public sealed record OrganizerSettingsDto
{
    /// <summary>
    /// The main folder holding Import and one folder per library
    /// </summary>
    public string? BooksFolder { get; init; }
    /// <summary>
    /// The Import folder inside the Books folder (read-only, worked out from BooksFolder)
    /// </summary>
    public string? ImportFolder { get; init; }
}

/// <summary>
/// Kavita-mod: what is waiting in the Import folder
/// </summary>
public sealed record ImportListingDto
{
    public string? BooksFolder { get; init; }
    public string? ImportFolder { get; init; }
    /// <summary>
    /// Why the listing could not be made, e.g. no Books folder set
    /// </summary>
    public string? Error { get; init; }
    public IList<ImportItemDto> Items { get; init; } = [];
}

/// <summary>
/// Kavita-mod: one file waiting in the Import folder, and what Kavita makes of it
/// </summary>
public sealed record ImportItemDto
{
    /// <summary>Path relative to the Import folder</summary>
    public required string RelativePath { get; init; }
    public required string FileName { get; init; }
    public long Bytes { get; init; }
    public string Extension { get; init; } = string.Empty;
    /// <summary>epub, archive, pdf, image or unsupported</summary>
    public string Format { get; init; } = string.Empty;
    /// <summary>True when Kavita can open this file at all</summary>
    public bool KavitaCanRead { get; init; }
    /// <summary>True when the file carries its own metadata (EPUB package data or ComicInfo.xml)</summary>
    public bool HasMetadata { get; init; }
    public int Pages { get; init; }

    // What Kavita reads from it, the same way a scan would
    public string? Series { get; init; }
    public string? Title { get; init; }
    public string? Volume { get; init; }
    public string? Number { get; init; }
    public bool IsSpecial { get; init; }
    public string? Writers { get; init; }
    public string? Publisher { get; init; }
    public int? Year { get; init; }
    public string? Language { get; init; }
    public string? Isbn { get; init; }

    public string? FileCrc32 { get; init; }
    public string? ContentFingerprint { get; init; }

    /// <summary>Books and series already in the libraries that this file matches</summary>
    public IList<ImportLibraryMatchDto> Matches { get; init; } = [];
    /// <summary>Things to look at before importing, in plain words</summary>
    public IList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Kavita-mod: a library book or series an Import file matches
/// </summary>
public sealed record ImportLibraryMatchDto
{
    /// <summary>
    /// identical-file (same bytes), same-content (same book, metadata differs) or series-name (a series with the same name)
    /// </summary>
    public required string Kind { get; init; }
    public int SeriesId { get; init; }
    public string SeriesName { get; init; } = string.Empty;
    public int LibraryId { get; init; }
    public string LibraryName { get; init; } = string.Empty;
    public string? FilePath { get; init; }
}
