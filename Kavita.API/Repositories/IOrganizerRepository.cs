using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Entities;
using Kavita.Models.Organizer;

namespace Kavita.API.Repositories;

/// <summary>
/// Kavita-mod: loads what the organizer needs to rename and move books, tracked so it can be updated
/// </summary>
public interface IOrganizerRepository
{
    /// <summary>
    /// A series with its library folders and every volume, chapter and file
    /// </summary>
    Task<Series?> GetSeriesWithFilesAsync(int seriesId, CancellationToken ct = default);
    /// <summary>
    /// The id of the series a file belongs to
    /// </summary>
    Task<int?> GetSeriesIdForFileAsync(int fileId, CancellationToken ct = default);

    Task<string?> GetSettingAsync(string key, CancellationToken ct = default);
    /// <summary>
    /// Adds or changes a setting; saved on the next commit
    /// </summary>
    Task SetSettingAsync(string key, string? value, CancellationToken ct = default);

    /// <summary>
    /// Library files whose content fingerprint matches, with their series and library
    /// </summary>
    Task<IList<(ImportLibraryMatchDto Match, string? FileSha256)>> GetFilesByFingerprintAsync(string contentFingerprint, CancellationToken ct = default);

    /// <summary>
    /// Series whose name, localized name or original name normalises to the given value
    /// </summary>
    Task<IList<ImportLibraryMatchDto>> GetSeriesByNormalizedNameAsync(string normalizedName, CancellationToken ct = default);
}
