using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: the Import folder and the organizer's settings. Listing only reads files.
/// </summary>
public interface IImportService
{
    Task<OrganizerSettingsDto> GetSettingsAsync(CancellationToken ct = default);

    /// <summary>
    /// Sets the Books folder. It must exist; its Import folder is created if missing.
    /// </summary>
    /// <exception cref="System.ArgumentException">The folder does not exist</exception>
    Task<OrganizerSettingsDto> SetBooksFolderAsync(string booksFolder, CancellationToken ct = default);

    /// <summary>
    /// Every file in the Import folder, what Kavita reads from it, and what it matches in the libraries
    /// </summary>
    Task<ImportListingDto> ListImportAsync(CancellationToken ct = default);

    /// <summary>
    /// The saved draft for an Import file, or a new one filled in from what the file itself says
    /// </summary>
    /// <exception cref="System.IO.FileNotFoundException">No such file in Import</exception>
    Task<ImportDraftDto> GetDraftAsync(string relativePath, CancellationToken ct = default);

    /// <summary>
    /// A draft filled in from what a file itself says, with its path relative to <paramref name="rootFolder"/>
    /// </summary>
    Task<ImportDraftDto> DraftFromFileAsync(string path, string rootFolder, CancellationToken ct = default);

    /// <summary>
    /// Saves the details entered for an Import file. Nothing is written to the file.
    /// </summary>
    Task<ImportDraftDto> SaveDraftAsync(ImportDraftDto draft, CancellationToken ct = default);

    /// <summary>
    /// Where the book would go with this draft, using the chosen library's folder and naming patterns
    /// </summary>
    Task<ImportNamePreviewDto> PreviewNameAsync(ImportDraftDto draft, CancellationToken ct = default);

    /// <summary>
    /// The folder and file name for a book in a library. When the series is already in that library, the book goes
    /// into the series' existing folder, so a series is never split across two folders.
    /// </summary>
    Task<(string LibraryFolder, Kavita.Models.Organizer.BookName Name, bool ExistingSeriesFolder)> BuildTargetAsync(
        ImportDraftDto draft, Kavita.Models.Entities.Library library, BookKind kind, string crc32, string extension,
        CancellationToken ct = default);
}
