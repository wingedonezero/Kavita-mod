using System.Collections.Generic;

namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: a metadata provider the organizer can search
/// </summary>
public sealed record MetadataProviderDto
{
    /// <summary>Short id, e.g. "ranobedb"</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>What it is good for, shown to the user</summary>
    public string Description { get; init; } = string.Empty;
    public bool SupportsIsbn { get; init; }
    /// <summary>True when the provider can list a whole series' books in order (for matching many files at once)</summary>
    public bool SupportsSeries { get; init; }
}

/// <summary>
/// Kavita-mod: a search sent to one provider. Give a query, an ISBN, or both.
/// </summary>
public sealed record MetadataSearchDto
{
    public required string Provider { get; init; }
    public string? Query { get; init; }
    public string? Isbn { get; init; }
    /// <summary>Preferred language for titles and releases, e.g. "en"</summary>
    public string Language { get; init; } = "en";
}

/// <summary>
/// Kavita-mod: one search result, light enough to list; fetch its details to use it
/// </summary>
public sealed record MetadataCandidateDto
{
    public required string Provider { get; init; }
    /// <summary>The provider's own id for this book (or edition)</summary>
    public required string ProviderId { get; init; }
    public required string Title { get; init; }
    public string? Series { get; init; }
    /// <summary>Position in the series, when the provider knows it</summary>
    public string? Volume { get; init; }
    public string? Authors { get; init; }
    public int? Year { get; init; }
    public string? CoverUrl { get; init; }
    /// <summary>e.g. "English digital release" or "Work, 4042 editions"</summary>
    public string? Note { get; init; }
    /// <summary>A release or edition id inside the book, when the search found one (e.g. by ISBN)</summary>
    public string? ReleaseId { get; init; }
    /// <summary>True for a side book of a series (e.g. an "Ex" volume), which has no volume number of its own</summary>
    public bool IsExtra { get; init; }
    /// <summary>Release date in the language asked for ("yyyy", "yyyy-MM" or "yyyy-MM-dd"), when it has one</summary>
    public string? ReleaseDate { get; init; }
    /// <summary>True when the book has a release in the language asked for (possibly still to come)</summary>
    public bool InLanguage { get; init; } = true;
    /// <summary>
    /// True when this result is a whole series whose volumes can be listed (GetSeries) and one picked; false when it
    /// is one book, or a series the provider has no volumes for
    /// </summary>
    public bool HasVolumes { get; init; }
}

/// <summary>
/// Kavita-mod: a series found by a provider, with its books in order
/// </summary>
public sealed record MetadataSeriesDto
{
    public required string Provider { get; init; }
    public required string ProviderId { get; init; }
    public required string Title { get; init; }
    public string? Authors { get; init; }
    /// <summary>Year the series began</summary>
    public int? StartYear { get; init; }
    public string? CoverUrl { get; init; }
    public string? ProviderUrl { get; init; }
    /// <summary>How many books the series has, in all languages</summary>
    public int BookCount { get; init; }
    /// <summary>The series' original language, e.g. "ja"</summary>
    public string? OriginalLanguage { get; init; }
    /// <summary>The original title in Latin letters, which titles of books not out in the asked language often start with</summary>
    public string? OriginalTitleLatin { get; init; }
    /// <summary>manga, manhwa, manhua, light-novel or oel, as in BookMetadata; suggests the library</summary>
    public string? SeriesType { get; init; }
    /// <summary>A short description to tell similar results apart, e.g. "Manhwa · Korea · Finished · 9 volumes"</summary>
    public string? Note { get; init; }
    /// <summary>
    /// True when the provider lists each volume (RanobeDB). False when it only knows the series (AniList): then each
    /// file keeps its own volume number and gets the series' details.
    /// </summary>
    public bool PerVolume { get; init; } = true;
    /// <summary>The series' books in reading order; main volumes carry their volume number. Empty in search results.</summary>
    public IList<MetadataCandidateDto> Books { get; init; } = [];
}

/// <summary>
/// Kavita-mod: everything a provider says about one book, ready to compare with what is there now
/// </summary>
public sealed record MetadataMatchDto
{
    public required string Provider { get; init; }
    public required string ProviderId { get; init; }
    public string? ProviderUrl { get; init; }
    public string? CoverUrl { get; init; }
    public BookMetadata Metadata { get; init; } = new();
    /// <summary>Year the series began</summary>
    public string? StartYear { get; init; }
    /// <summary>Things to know about this match, e.g. which release the ISBN and publisher come from</summary>
    public IList<string> Notes { get; init; } = [];
}

/// <summary>
/// Kavita-mod: a request for one candidate's full details
/// </summary>
public sealed record MetadataDetailsRequestDto
{
    public required string Provider { get; init; }
    public required string ProviderId { get; init; }
    public string? ReleaseId { get; init; }
    public string Language { get; init; } = "en";
}
