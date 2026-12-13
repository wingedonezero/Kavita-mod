using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kavita.Database.Repositories;

/// <summary>
/// Kavita-mod: loads what the organizer needs to rename and move books
/// </summary>
public class OrganizerRepository(DataContext context) : IOrganizerRepository
{
    public async Task<Series?> GetSeriesWithFilesAsync(int seriesId, CancellationToken ct = default)
    {
        return await context.Series
            .Where(s => s.Id == seriesId)
            .Include(s => s.Library)
            .ThenInclude(l => l.Folders)
            .Include(s => s.Volumes)
            .ThenInclude(v => v.Chapters)
            .ThenInclude(c => c.Files)
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);
    }

    public async Task<int?> GetSeriesIdForFileAsync(int fileId, CancellationToken ct = default)
    {
        return await context.MangaFile
            .Where(f => f.Id == fileId)
            .Select(f => (int?) f.Chapter.Volume.SeriesId)
            .FirstOrDefaultAsync(ct);
    }
}
