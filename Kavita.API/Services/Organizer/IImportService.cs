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
}
