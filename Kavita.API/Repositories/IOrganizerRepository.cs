using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Entities;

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
}
