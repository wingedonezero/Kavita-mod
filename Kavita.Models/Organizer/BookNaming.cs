namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: how a book is numbered, which decides which naming pattern applies
/// </summary>
public enum BookKind
{
    /// <summary>A numbered volume of a series (light novels, manga volumes): Vol. 01</summary>
    Volume = 0,
    /// <summary>A chapter, with or without a volume (manhwa, manga chapters): Ch. 001</summary>
    Chapter = 1,
    /// <summary>A comic issue: Series (StartYear) #001</summary>
    Issue = 2,
    /// <summary>A book with no number</summary>
    Single = 3,
    /// <summary>
    /// A novel in a series that is known by its own title (The Lord of the Rings, The Witcher). Named like a
    /// single book, without a number, inside its series folder; the order comes from the series position written
    /// into its metadata.
    /// </summary>
    SeriesBook = 4,
}

/// <summary>
/// Kavita-mod: the details a name is built from. Every token in a pattern reads one of these.
/// </summary>
public sealed record NamingInput
{
    public BookKind Kind { get; init; }
    public string? Series { get; init; }
    public string? Title { get; init; }
    public string? Volume { get; init; }
    /// <summary>Chapter or issue number</summary>
    public string? Number { get; init; }
    /// <summary>Year of this book or edition</summary>
    public string? Year { get; init; }
    /// <summary>Year the series began, used in series folders and comic names</summary>
    public string? StartYear { get; init; }
    public string? Publisher { get; init; }
    /// <summary>The first writer</summary>
    public string? Writer { get; init; }
    /// <summary>"Digital" or "Print"</summary>
    public string? Format { get; init; }
    public string? Language { get; init; }
    /// <summary>Edition label, only for editions other than the original, e.g. "Revised Edition"</summary>
    public string? Edition { get; init; }
    /// <summary>CRC32 of the finished file</summary>
    public string? Crc32 { get; init; }
    /// <summary>File extension without the dot, e.g. "epub"</summary>
    public string? Extension { get; init; }
}

/// <summary>
/// Kavita-mod: the folder and file-name patterns for one library. Folder patterns may contain '/' for nested folders.
/// </summary>
public sealed record NamingPatterns
{
    public string SeriesFolder { get; init; } = Defaults.SeriesFolder;
    public string SingleFolder { get; init; } = Defaults.SingleFolder;
    public string Volume { get; init; } = Defaults.Volume;
    public string Chapter { get; init; } = Defaults.Chapter;
    public string Issue { get; init; } = Defaults.Issue;
    public string Single { get; init; } = Defaults.Single;
    public string SeriesBook { get; init; } = Defaults.SeriesBook;

    /// <summary>
    /// The patterns agreed in the plan. A part inside &lt; &gt; disappears when any token in it is empty.
    /// </summary>
    public static class Defaults
    {
        public const string SeriesFolder = "{Series}< ({StartYear})>< [{Edition}]>";
        public const string SingleFolder = "{Title}< ({Year})>< [{Edition}]>";
        public const string Volume = "{Series} Vol. {Volume:00}< [{Edition}]>< - {DistinctTitle}> -< ({Publisher})>< ({Year})>< ({Crc32})>";
        public const string Chapter = "{Series}< Vol. {Volume:00}> Ch. {Number:000}< [{Edition}]>< - {DistinctTitle}> -< ({Publisher})>< ({Year})>< ({Crc32})>";
        public const string Issue = "{Series}< ({StartYear})> #{Number:000}< [{Edition}]>< - {DistinctTitle}> -< ({Publisher})>< ({Year})>< ({Crc32})>";
        public const string Single = "{Title}< ({Year})>< [{Edition}]> -< ({Publisher})>< ({Crc32})>";
        public const string SeriesBook = Single;
    }
}

/// <summary>
/// Kavita-mod: where a book should live, relative to its library folder
/// </summary>
public sealed record BookName(string Folder, string FileName)
{
    public string RelativePath => string.IsNullOrEmpty(Folder) ? FileName : Folder + "/" + FileName;
}
