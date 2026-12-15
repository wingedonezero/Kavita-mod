using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: moves a whole series to another library, files and all, as the same series: reading progress, bookmarks,
/// ratings, covers and the organizer's records go with it
/// </summary>
public interface ISeriesLibraryMover
{
    /// <summary>Checks a move without changing anything</summary>
    Task<LibraryMoveDto> PreviewAsync(int seriesId, int libraryId, CancellationToken ct = default);
    /// <summary>Moves the series; when anything goes wrong everything is put back and the problem returned</summary>
    Task<LibraryMoveDto> MoveAsync(int seriesId, int libraryId, CancellationToken ct = default);
}
