using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Entities;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: library folders inside the Books folder only hold what came through Import
/// </summary>
public interface IManagedLibraries
{
    /// <summary>
    /// Clears a library's folders of everything the organizer has no record of, before a scan reads them: files go to
    /// Import, junk and empty folders are deleted. The caller has checked that the folders are connected.
    /// </summary>
    /// <returns>The only files the scan may read, or null when the library is not managed (outside the Books folder)</returns>
    Task<ManagedScan?> TidyAsync(Library library, CancellationToken ct = default);

    /// <summary>
    /// The folder a new library of this name gets inside the Books folder
    /// </summary>
    /// <returns>Null when no Books folder is set</returns>
    Task<NewLibraryFolderDto?> FolderForNewAsync(string? name, CancellationToken ct = default);

    Task<ManagedFoldersDto> GetAsync(CancellationToken ct = default);

    /// <summary>Sets the extra file names and extensions deleted on sight</summary>
    /// <exception cref="System.ArgumentException">An entry is not usable, or would match books</exception>
    Task<ManagedFoldersDto> SetDeleteListAsync(IList<string> entries, CancellationToken ct = default);
}

/// <param name="KnownPaths">Paths (normalised) of every book with a record</param>
/// <param name="Waiting">Files that were still changing and were left for the next scan</param>
/// <param name="MovedOut">Whether files were moved out just now, with every folder of the library there</param>
public sealed record ManagedScan(IReadOnlySet<string> KnownPaths, int Waiting, bool MovedOut);
