using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kavita.Database.Repositories;

/// <summary>
/// Kavita-mod: file checksums and their history
/// </summary>
public class FileChecksumRepository(DataContext context) : IFileChecksumRepository
{
    public async Task<IList<MangaFile>> GetFilesForSeriesAsync(int seriesId, CancellationToken ct = default)
    {
        return await context.MangaFile
            .Where(f => f.Chapter.Volume.SeriesId == seriesId)
            .ToListAsync(ct);
    }

    public async Task<IList<int>> GetSeriesIdsForLibraryAsync(int libraryId, CancellationToken ct = default)
    {
        return await context.Series
            .Where(s => s.LibraryId == libraryId)
            .Select(s => s.Id)
            .ToListAsync(ct);
    }

    public void AddHistory(MangaFileChecksum entry)
    {
        context.MangaFileChecksum.Add(entry);
    }

    public async Task<IList<MangaFile>> GetFilesByFingerprintAsync(string contentFingerprint, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(contentFingerprint)) return [];

        return await context.MangaFile
            .Where(f => f.ContentFingerprint == contentFingerprint)
            .AsNoTracking()
            .ToListAsync(ct);
    }
}
