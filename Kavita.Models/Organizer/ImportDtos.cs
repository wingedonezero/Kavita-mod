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

    /// <summary>The series read from the file name alone, ignoring what is inside the file</summary>
    public string? NameSeries { get; init; }
    /// <summary>The volume number read from the file name alone</summary>
    public string? NameVolume { get; init; }

    public string? FileCrc32 { get; init; }
    public string? ContentFingerprint { get; init; }

    /// <summary>True when details have been entered and saved for this file</summary>
    public bool HasDraft { get; init; }

    /// <summary>A book the organizer or the library already knows, recognised by its content fingerprint</summary>
    public KnownBookDto? Known { get; init; }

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
    /// <summary>True when the library's file is no longer on disk: the book left the library and has come back</summary>
    public bool FileMissing { get; init; }
}

/// <summary>
/// Kavita-mod: a book recognised in Import by its content fingerprint (its pages, whatever its name or details)
/// </summary>
public sealed record KnownBookDto
{
    /// <summary>"record" when the organizer has its full record; "library" when only Kavita knew it</summary>
    public required string Source { get; init; }
    public string? Series { get; init; }
    public string? Volume { get; init; }
    public string? Number { get; init; }
    public int? LibraryId { get; init; }
    public string? LibraryName { get; init; }
    /// <summary>Where the book was before</summary>
    public string? FormerPath { get; init; }
    /// <summary>True when that file is still there: this is a second copy, not the book coming back</summary>
    public bool StillInLibrary { get; init; }
}

/// <summary>
/// Kavita-mod: the details entered for one Import file, kept until Apply
/// </summary>
public sealed record ImportDraftDto
{
    /// <summary>Path relative to the Import folder</summary>
    public required string RelativePath { get; init; }
    public BookMetadata Metadata { get; init; } = new();
    /// <summary>The library the book will go into</summary>
    public int? LibraryId { get; init; }
    public BookKind? Kind { get; init; }
    /// <summary>Year the series began, for its folder name</summary>
    public string? StartYear { get; init; }
    /// <summary>Edition label, only for editions other than the original</summary>
    public string? Edition { get; init; }
    /// <summary>Provider ids of the match chosen, by provider (e.g. "ranobedb" → "12350")</summary>
    public Dictionary<string, string> ProviderIds { get; init; } = [];
    /// <summary>Where each field's value came from, by field name (e.g. "title" → "ranobedb", "series" → "manual")</summary>
    public Dictionary<string, string> Sources { get; init; } = [];
    /// <summary>True when this draft has been saved; false when it is only what the file itself says</summary>
    public bool Saved { get; init; }
    /// <summary>True when the draft comes from the organizer's record of a book that has come back: it can be applied as it is</summary>
    public bool FromRecord { get; init; }
    /// <summary>Set when the draft is for a book already in a library (its file id) rather than one in Import</summary>
    public int? FileId { get; init; }
    /// <summary>What the file itself holds now, and which fields its format can hold; not saved with the draft</summary>
    public FileDetailsDto? File { get; init; }
}

/// <summary>
/// Kavita-mod: the details inside a book file, read when it was last written or changed, and the fields its format
/// can hold (the rest stay in the organizer's record only)
/// </summary>
public sealed record FileDetailsDto
{
    /// <summary>"EPUB 3", "EPUB 2", "ComicInfo", or the file type when it cannot hold details</summary>
    public string Format { get; init; } = string.Empty;
    /// <summary>What the file says now; null when it says nothing</summary>
    public BookMetadata? Current { get; init; }
    /// <summary>The record fields this format can hold, by the names the editor uses (e.g. "title", "writers")</summary>
    public IReadOnlyList<string> Holds { get; init; } = [];
    public string? Note { get; init; }
}

/// <summary>
/// Kavita-mod: a book already in a library, opened in the organizer's editor
/// </summary>
public sealed record LibraryBookDto
{
    /// <summary>Its details: the organizer's record when there is one, otherwise what the file says</summary>
    public required ImportDraftDto Draft { get; init; }
    public required string FilePath { get; init; }
    public int SeriesId { get; init; }
    public string SeriesName { get; init; } = string.Empty;
    public int LibraryId { get; init; }
    public string LibraryName { get; init; } = string.Empty;
    /// <summary>Kavita's chapter and volume the file belongs to (for its cover, reading progress and tasks)</summary>
    public int ChapterId { get; init; }
    public int VolumeId { get; init; }
    public long Bytes { get; init; }
    public string? FileCrc32 { get; init; }
    public string? ContentFingerprint { get; init; }
    /// <summary>True when the organizer has a record of this book</summary>
    public bool HasRecord { get; init; }
    /// <summary>False for formats whose details are kept only in the record (e.g. PDF, CBR)</summary>
    public bool CanHoldMetadata { get; init; }
    /// <summary>"epub", "archive", "pdf", "image"</summary>
    public string Format { get; init; } = string.Empty;
    /// <summary>The volume Kavita has the book under, if it has one</summary>
    public string? KavitaVolume { get; init; }
    /// <summary>The chapter or issue number Kavita has the book under, if it has one</summary>
    public string? KavitaNumber { get; init; }
}

/// <summary>
/// Kavita-mod: what asking a book's provider again would change; nothing is written until it is saved
/// </summary>
public sealed record BookRefreshDto
{
    public int FileId { get; init; }
    public string RelativePath { get; init; } = string.Empty;
    public string? Provider { get; init; }
    public string? ProviderId { get; init; }
    public IList<BookRefreshChangeDto> Changes { get; init; } = [];
    /// <summary>The book's details with the provider's laid over them, ready to save</summary>
    public ImportDraftDto? Draft { get; init; }
    /// <summary>Why the book could not be refreshed (not matched yet, provider unreachable, …)</summary>
    public string? Error { get; init; }
}

public sealed record BookRefreshChangeDto
{
    public required string Field { get; init; }
    public string Now { get; init; } = string.Empty;
    public string Incoming { get; init; } = string.Empty;
}

/// <summary>
/// Kavita-mod: a series already in a library, with its books, for matching it again as a whole
/// </summary>
public sealed record LibrarySeriesDto
{
    public int SeriesId { get; init; }
    public string SeriesName { get; init; } = string.Empty;
    public int LibraryId { get; init; }
    public string LibraryName { get; init; } = string.Empty;
    public IList<LibraryBookDto> Books { get; init; } = [];
    /// <summary>Files Kavita lists that are not on disk, left out</summary>
    public IList<string> Missing { get; init; } = [];
}

/// <summary>
/// Kavita-mod: where a book would go with its current draft
/// </summary>
public sealed record ImportNamePreviewDto
{
    public string? LibraryFolder { get; init; }
    public string? Folder { get; init; }
    public string? FileName { get; init; }
    /// <summary>The full path the book would get</summary>
    public string? TargetPath { get; init; }
    /// <summary>True when something already exists at that path</summary>
    public bool TargetExists { get; init; }
    /// <summary>True when the series is already in the library and the book goes into its existing folder</summary>
    public bool ExistingSeriesFolder { get; init; }
    /// <summary>What the series sorts by when no sort name is typed</summary>
    public string? SeriesSort { get; init; }
    /// <summary>What the title sorts by when no sort name is typed</summary>
    public string? TitleSort { get; init; }
    /// <summary>Why no name could be made, e.g. a missing series or volume number</summary>
    public string? Error { get; init; }
}

/// <summary>
/// Kavita-mod: a request to file one Import book into its library
/// </summary>
public sealed record ImportApplyRequestDto
{
    public required string RelativePath { get; init; }
    /// <summary>Go ahead despite the warnings returned by an earlier attempt</summary>
    public bool Confirmed { get; init; }
}

/// <summary>
/// Kavita-mod: a request to file several Import books, one after another, with one library scan at the end
/// </summary>
public sealed record ImportApplyBatchRequestDto
{
    public IList<string> RelativePaths { get; init; } = [];
    /// <summary>Go ahead despite warnings that need confirming</summary>
    public bool Confirmed { get; init; }
}

/// <summary>
/// Kavita-mod: what happened to one book of a batch
/// </summary>
public sealed record ImportApplyBatchItemDto
{
    public required string RelativePath { get; init; }
    public required ImportApplyResultDto Result { get; init; }
}

/// <summary>
/// Kavita-mod: what happened when an Import book was applied
/// </summary>
public sealed record ImportApplyResultDto
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    /// <summary>True when nothing was done because the warnings need confirming first</summary>
    public bool NeedsConfirmation { get; init; }
    public IList<string> Warnings { get; init; } = [];
    public string? TargetPath { get; init; }
    /// <summary>The library the book was filed into</summary>
    public int? LibraryId { get; init; }
    public string? FileCrc32 { get; init; }
    /// <summary>True when the details were written into the file; false for formats that cannot hold them</summary>
    public bool MetadataWritten { get; init; }
    public bool PackagingFixed { get; init; }
}
