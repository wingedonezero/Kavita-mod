using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Entities;

namespace Kavita.API.Repositories;

/// <summary>
/// Kavita-mod: file checksums and their history
/// </summary>
public interface IFileChecksumRepository
{
    /// <summary>
    /// All files of a series, tracked so their checksum fields can be updated
    /// </summary>
    Task<IList<MangaFile>> GetFilesForSeriesAsync(int seriesId, CancellationToken ct = default);
    Task<IList<int>> GetSeriesIdsForLibraryAsync(int libraryId, CancellationToken ct = default);
    void AddHistory(MangaFileChecksum entry);
    /// <summary>
    /// Files whose current content fingerprint matches, for duplicate checks
    /// </summary>
    Task<IList<MangaFile>> GetFilesByFingerprintAsync(string contentFingerprint, CancellationToken ct = default);
}
