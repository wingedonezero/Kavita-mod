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

    // The fields below are kept in the organizer's record in full; each file format holds what it can of them

    /// <summary>Title to sort by, e.g. without a leading "The"</summary>
    public string? TitleSort { get; init; }
    /// <summary>The book's title in its original language</summary>
    public string? OriginalTitle { get; init; }
    /// <summary>The language the book was first written in, e.g. "ja"; the language of the original title</summary>
    public string? OriginalLanguage { get; init; }
    public string? SeriesSort { get; init; }
    /// <summary>The series' name in another language or script, e.g. the original Japanese title</summary>
    public string? LocalizedSeries { get; init; }
    /// <summary>How many volumes or issues the series has in all, when it is finished</summary>
    public int? Count { get; init; }
    /// <summary>ongoing, completed, hiatus or cancelled</summary>
    public string? Status { get; init; }
    public string? StoryArc { get; init; }
    public string? StoryArcNumber { get; init; }
    /// <summary>Illustrators of a book (light novel art, cover and inserts)</summary>
    public IList<string>? Illustrators { get; init; }
    public IList<string>? CoverArtists { get; init; }
    public IList<string>? Pencillers { get; init; }
    public IList<string>? Inkers { get; init; }
    public IList<string>? Colorists { get; init; }
    public IList<string>? Letterers { get; init; }
    public IList<string>? Editors { get; init; }
    public string? Imprint { get; init; }
    /// <summary>Tags, kept apart from genres (e.g. "isekai")</summary>
    public IList<string>? Tags { get; init; }
    /// <summary>Age rating, in ComicInfo's terms (e.g. "Teen", "Mature 17+")</summary>
    public string? AgeRating { get; init; }
    public IList<string>? Characters { get; init; }
    public IList<string>? Teams { get; init; }
    public IList<string>? Locations { get; init; }
    public IList<string>? WebLinks { get; init; }
    /// <summary>digital or print: which release the details (ISBN, date) describe</summary>
    public string? ReleaseFormat { get; init; }
    /// <summary>Ids of this book at outside sources, by source (e.g. "ranobedb" → "12350", "anilist" → "86345")</summary>
    public IDictionary<string, string>? Identifiers { get; init; }

    // Added 14 December after auditing what the providers give

    /// <summary>The original title in Latin letters (e.g. romaji: "Death March kara Hajimaru Isekai Kyousoukyoku")</summary>
    public string? RomanizedTitle { get; init; }
    /// <summary>The series' original name in Latin letters</summary>
    public string? RomanizedSeries { get; init; }
    /// <summary>Other names the series is known by (alternate English titles, synonyms)</summary>
    public IList<string>? OtherSeriesNames { get; init; }
    /// <summary>The publisher of the original (e.g. KADOKAWA for a Japanese light novel published in English by Yen Press)</summary>
    public string? OriginalPublisher { get; init; }
    /// <summary>When the book first came out in its original language, as "yyyy", "yyyy-MM" or "yyyy-MM-dd"</summary>
    public string? OriginalReleaseDate { get; init; }
    /// <summary>Printed page count of the release the details describe (not the number of images in the file)</summary>
    public int? PageCount { get; init; }
    /// <summary>Community score from 0 to 100</summary>
    public double? Rating { get; init; }
    /// <summary>rtl (right to left, Japanese manga), ltr, or vertical (webtoon)</summary>
    public string? ReadingDirection { get; init; }
    /// <summary>manga, manhwa, manhua, light-novel, novel, comic, webtoon or oel</summary>
    public string? SeriesType { get; init; }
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
