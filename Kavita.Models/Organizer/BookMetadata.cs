using System.Collections.Generic;

namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: metadata to write into a book file. A null field is left as it is in the file. An empty string or
/// empty list removes that field, except Language, which an EPUB must always have.
/// </summary>
public sealed record BookMetadata
{
    public string? Title { get; init; }
    public string? Series { get; init; }
    /// <summary>
    /// Volume number, as text so half numbers and ranges keep their form (e.g. "1", "1.5")
    /// </summary>
    public string? Volume { get; init; }
    /// <summary>
    /// Issue or chapter number, for comics (ComicInfo Number). EPUBs use <see cref="Volume"/>, then this, as the series position.
    /// </summary>
    public string? Number { get; init; }
    public IList<string>? Writers { get; init; }
    public IList<string>? Translators { get; init; }
    public string? Publisher { get; init; }
    /// <summary>
    /// Language code, e.g. "en" or "ja"
    /// </summary>
    public string? Language { get; init; }
    /// <summary>
    /// Release date as "yyyy", "yyyy-MM" or "yyyy-MM-dd"
    /// </summary>
    public string? ReleaseDate { get; init; }
    public string? Summary { get; init; }
    /// <summary>
    /// ISBN-10 or ISBN-13, digits only (an X allowed at the end of an ISBN-10)
    /// </summary>
    public string? Isbn { get; init; }
    public IList<string>? Genres { get; init; }
}

/// <summary>
/// Kavita-mod: what happened when metadata was written into a file
/// </summary>
public sealed record BookMetadataWriteResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public string? Format { get; init; }
    /// <summary>
    /// True when the zip packaging was put right while writing (e.g. the EPUB mimetype entry moved to the front)
    /// </summary>
    public bool PackagingFixed { get; init; }
    public string? ContentFingerprint { get; init; }
    public string? FileCrc32Before { get; init; }
    public string? FileCrc32After { get; init; }
    public string? FileSha256After { get; init; }
    /// <summary>
    /// Where the original file was kept, when a backup was asked for
    /// </summary>
    public string? BackupPath { get; init; }
}

/// <summary>
/// Kavita-mod: what happened when a book or series folder was renamed or moved
/// </summary>
public sealed record MoveResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public string? OldPath { get; init; }
    public string? NewPath { get; init; }

    public static MoveResult Fail(string error, string? oldPath = null) => new() { Success = false, Error = error, OldPath = oldPath };
}
