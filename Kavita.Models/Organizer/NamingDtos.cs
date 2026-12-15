using System.Collections.Generic;

namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: the naming patterns in use, with what they give
/// </summary>
public sealed record NamingSettingsDto
{
    public NamingPatterns Patterns { get; init; } = new();
    public NamingPatterns Defaults { get; init; } = new();
    /// <summary>Names that can be used between { }</summary>
    public IList<string> Tokens { get; init; } = [];
    public NamingCheckDto Check { get; init; } = new();
}

/// <summary>
/// Kavita-mod: problems and examples of a set of patterns, by pattern name ("volume", "seriesFolder", …)
/// </summary>
public sealed record NamingCheckDto
{
    /// <summary>Only patterns with problems</summary>
    public IDictionary<string, IList<string>> Problems { get; init; } = new Dictionary<string, IList<string>>();
    /// <summary>Only patterns without</summary>
    public IDictionary<string, IList<string>> Examples { get; init; } = new Dictionary<string, IList<string>>();
}

/// <summary>
/// Kavita-mod: what following the patterns would change for one series already in a library
/// </summary>
public sealed record SeriesRenameDto
{
    public int SeriesId { get; init; }
    public required string SeriesName { get; init; }
    public required string LibraryName { get; init; }
    /// <summary>Its folder, inside the library's</summary>
    public required string Folder { get; init; }
    /// <summary>Null when it keeps its name</summary>
    public string? NewFolder { get; init; }
    /// <summary>Only files whose name changes</summary>
    public IList<FileRenameDto> Files { get; init; } = [];
    /// <summary>What cannot be renamed, and why</summary>
    public IList<string> Problems { get; init; } = [];
}

public sealed record FileRenameDto(int FileId, string Name, string NewName);

/// <param name="Renamed">How many files and folders got a new name</param>
/// <param name="Problems">What could not be renamed, and why; those keep their names</param>
public sealed record SeriesRenameResultDto(int Renamed, IList<string> Problems);
