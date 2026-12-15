using System;
using System.Collections.Generic;

namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: which libraries are managed, what is deleted on sight, and what was done lately
/// </summary>
public sealed record ManagedFoldersDto
{
    /// <summary>Names of the libraries inside the Books folder</summary>
    public IList<string> Managed { get; init; } = [];
    /// <summary>Names of the libraries that are not, which Kavita scans as usual</summary>
    public IList<string> NotManaged { get; init; } = [];
    /// <summary>Extra file names ("cover.jpg") and extensions (".nfo") deleted on sight</summary>
    public IList<string> DeleteList { get; init; } = [];
    /// <summary>Newest first</summary>
    public IList<OrganizerLogEntryDto> Log { get; init; } = [];
}

/// <param name="Path">The folder, made with the library</param>
/// <param name="HasFiles">Whether the folder is already there with something in it</param>
/// <param name="Problem">Why the name cannot be used, or null</param>
public sealed record NewLibraryFolderDto(string Path, bool HasFiles, string? Problem);

public sealed record OrganizerLogEntryDto(DateTime AtUtc, string LibraryName, string Action, string Reason, string Path, string? NewPath);
