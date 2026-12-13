using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: renames and moves books inside a library and updates Kavita's own records in the same step, so
/// the file, chapter and series keep their ids and reading progress. Kavita's folder watcher is paused while
/// files move, and nothing moves while a scan of the library or series is running.
/// </summary>
public interface IBookFileMover
{
    /// <summary>
    /// Renames or moves one file
    /// </summary>
    /// <param name="fileId">The file's record id</param>
    /// <param name="newRelativePath">New path relative to the library folder the file is in, e.g. "Series (2013)/Series Vol. 01.epub"</param>
    Task<MoveResult> MoveFileAsync(int fileId, string newRelativePath, CancellationToken ct = default);

    /// <summary>
    /// Renames or moves a series' whole folder
    /// </summary>
    /// <param name="seriesId">The series' id</param>
    /// <param name="newRelativeFolder">New folder relative to the library folder, e.g. "Series (2013)"</param>
    Task<MoveResult> MoveSeriesFolderAsync(int seriesId, string newRelativeFolder, CancellationToken ct = default);
}
