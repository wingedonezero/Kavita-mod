using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.Models.Entities;
using Kavita.Models.Entities.ReadingLists;
using Kavita.Models.Entities.Progress;
using Kavita.Models.Entities.User;
using Kavita.Database.Extensions;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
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

    public async Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
    {
        return await context.OrganizerSetting
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
    }

    public async Task SetSettingAsync(string key, string? value, CancellationToken ct = default)
    {
        var setting = await context.OrganizerSetting.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (setting == null)
        {
            context.OrganizerSetting.Add(new OrganizerSetting { Key = key, Value = value });
            return;
        }

        setting.Value = value;
    }

    public async Task<IList<(ImportLibraryMatchDto Match, string? FileSha256)>> GetFilesByFingerprintAsync(string contentFingerprint, CancellationToken ct = default)
    {
        var rows = await context.MangaFile
            .Where(f => f.ContentFingerprint == contentFingerprint)
            .Select(f => new
            {
                f.FilePath, f.FileSha256, SeriesId = f.Chapter.Volume.Series.Id, SeriesName = f.Chapter.Volume.Series.Name,
                LibraryId = f.Chapter.Volume.Series.LibraryId, LibraryName = f.Chapter.Volume.Series.Library.Name,
            })
            .AsNoTracking()
            .ToListAsync(ct);

        return rows.Select(r => (new ImportLibraryMatchDto
        {
            Kind = "same-content", SeriesId = r.SeriesId, SeriesName = r.SeriesName, LibraryId = r.LibraryId,
            LibraryName = r.LibraryName, FilePath = r.FilePath,
        }, r.FileSha256)).ToList();
    }

    public async Task<IList<ImportLibraryMatchDto>> GetSeriesByNormalizedNameAsync(string normalizedName, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(normalizedName)) return [];

        return await context.Series
            .Where(s => s.NormalizedName == normalizedName || s.NormalizedLocalizedName == normalizedName ||
                        s.NormalizedOriginalName == normalizedName)
            .Select(s => new ImportLibraryMatchDto
            {
                Kind = "series-name", SeriesId = s.Id, SeriesName = s.Name, LibraryId = s.LibraryId, LibraryName = s.Library.Name,
            })
            .AsNoTracking()
            .ToListAsync(ct);
    }

    public async Task<ImportDraft?> GetImportDraftAsync(string relativePath, CancellationToken ct = default)
    {
        return await context.ImportDraft.FirstOrDefaultAsync(d => d.RelativePath == relativePath, ct);
    }

    public async Task<IList<string>> GetImportDraftPathsAsync(CancellationToken ct = default)
    {
        return await context.ImportDraft.Select(d => d.RelativePath).ToListAsync(ct);
    }

    public void AddImportDraft(ImportDraft draft)
    {
        context.ImportDraft.Add(draft);
    }

    public void RemoveImportDraft(ImportDraft draft)
    {
        context.ImportDraft.Remove(draft);
    }

    public async Task<BookRecord?> GetBookRecordByPathAsync(string filePath, CancellationToken ct = default)
    {
        return await context.BookRecord.FirstOrDefaultAsync(r => r.FilePath == filePath, ct);
    }

    public async Task<IList<BookRecord>> GetBookRecordsByFingerprintAsync(string contentFingerprint, CancellationToken ct = default)
    {
        return await context.BookRecord.Where(r => r.ContentFingerprint == contentFingerprint).ToListAsync(ct);
    }

    public async Task<IList<(string FilePath, string DetailsJson)>> GetAllBookRecordDetailsAsync(CancellationToken ct = default)
    {
        var rows = await context.BookRecord.AsNoTracking().Select(r => new { r.FilePath, r.DetailsJson }).ToListAsync(ct);
        return rows.Select(r => (r.FilePath, r.DetailsJson)).ToList();
    }

    public async Task<IList<BookRecord>> GetAllBookRecordsAsync(CancellationToken ct = default)
    {
        return await context.BookRecord.ToListAsync(ct);
    }

    public async Task<IList<string>> GetLibraryFolderPathsAsync(CancellationToken ct = default)
    {
        return await context.Library.SelectMany(l => l.Folders).Select(f => f.Path).ToListAsync(ct);
    }

    public void AddBookRecord(BookRecord record)
    {
        context.BookRecord.Add(record);
    }

    public void RemoveBookRecord(BookRecord record)
    {
        context.BookRecord.Remove(record);
    }

    public async Task<Series?> FindSeriesByAnyNameAsync(int libraryId, MangaFormat format, string name, string? localizedName,
        int excludeSeriesId, CancellationToken ct = default)
    {
        return await context.Series
            .Where(s => s.LibraryId == libraryId && s.Format == format && s.Id != excludeSeriesId)
            .WhereSeriesNameMatches(name, localizedName ?? string.Empty)
            .Include(s => s.Volumes).ThenInclude(v => v.Chapters)
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);
    }

    public async Task MoveChapterReferencesAsync(int chapterId, int seriesId, int volumeId, CancellationToken ct = default)
    {
        await context.AppUserProgresses.Where(p => p.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.SeriesId, seriesId).SetProperty(p => p.VolumeId, volumeId), ct);
        await context.AppUserBookmark.Where(b => b.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.SeriesId, seriesId).SetProperty(b => b.VolumeId, volumeId), ct);
        await context.ReadingListItem.Where(i => i.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.SeriesId, seriesId).SetProperty(i => i.VolumeId, volumeId), ct);
        await context.AppUserAnnotation.Where(a => a.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.SeriesId, seriesId).SetProperty(a => a.VolumeId, volumeId), ct);
        await context.AppUserChapterRating.Where(r => r.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.SeriesId, seriesId), ct);
        await context.AppUserReadingSessionActivityData.Where(d => d.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.SeriesId, seriesId).SetProperty(d => d.VolumeId, volumeId), ct);
        await context.AppUserTableOfContent.Where(t => t.ChapterId == chapterId)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.SeriesId, seriesId).SetProperty(t => t.VolumeId, volumeId), ct);
    }

    public void DiscardUnsavedChanges()
    {
        context.ChangeTracker.Clear();
    }

    public async Task DeleteEmptiedAsync(Volume? volume, Series? series, CancellationToken ct = default)
    {
        // Anything loaded that still points at it (e.g. a bookmark from before its move) is forgotten, not deleted
        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            var itself = ReferenceEquals(entry.Entity, volume) || ReferenceEquals(entry.Entity, series);
            var stale = entry.Entity is AppUserBookmark or AppUserProgress or ReadingListItem or AppUserTableOfContent;
            if (itself || stale) entry.State = EntityState.Detached;
        }

        if (volume != null) await context.Volume.Where(v => v.Id == volume.Id).ExecuteDeleteAsync(ct);
        if (series != null) await context.Series.Where(s => s.Id == series.Id).ExecuteDeleteAsync(ct);
    }

    public async Task HandOverSeriesAsync(int fromSeriesId, int toSeriesId, CancellationToken ct = default)
    {
        // Per reader: only where the reader has none for the other series already
        var ratedThere = await context.AppUserRating.Where(r => r.SeriesId == toSeriesId).Select(r => r.AppUserId).ToListAsync(ct);
        await context.AppUserRating.Where(r => r.SeriesId == fromSeriesId && !ratedThere.Contains(r.AppUserId))
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.SeriesId, toSeriesId), ct);

        var wantedThere = await context.Set<AppUserWantToRead>().Where(w => w.SeriesId == toSeriesId).Select(w => w.AppUserId).ToListAsync(ct);
        await context.Set<AppUserWantToRead>().Where(w => w.SeriesId == fromSeriesId && !wantedThere.Contains(w.AppUserId))
            .ExecuteUpdateAsync(u => u.SetProperty(w => w.SeriesId, toSeriesId), ct);

        var removedThere = await context.AppUserOnDeckRemoval.Where(r => r.SeriesId == toSeriesId).Select(r => r.AppUserId).ToListAsync(ct);
        await context.AppUserOnDeckRemoval.Where(r => r.SeriesId == fromSeriesId && !removedThere.Contains(r.AppUserId))
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.SeriesId, toSeriesId), ct);

        // Collections that held the old series hold the new one
        var target = await context.Series.FirstAsync(s => s.Id == toSeriesId, ct);
        foreach (var collection in await context.AppUserCollection.Include(c => c.Items)
                     .Where(c => c.Items.Any(s => s.Id == fromSeriesId)).ToListAsync(ct))
        {
            if (collection.Items.All(s => s.Id != toSeriesId)) collection.Items.Add(target);
        }

        // Related-series links point at the new series, unless that would link it to itself or repeat a link
        foreach (var relation in await context.SeriesRelation
                     .Where(r => r.SeriesId == fromSeriesId || r.TargetSeriesId == fromSeriesId).ToListAsync(ct))
        {
            var from = relation.SeriesId == fromSeriesId ? toSeriesId : relation.SeriesId;
            var to = relation.TargetSeriesId == fromSeriesId ? toSeriesId : relation.TargetSeriesId;
            var exists = await context.SeriesRelation.AnyAsync(r => r.Id != relation.Id && r.SeriesId == from &&
                                                                    r.TargetSeriesId == to && r.RelationKind == relation.RelationKind, ct);
            if (from == to || exists) continue;
            relation.SeriesId = from;
            relation.TargetSeriesId = to;
        }

        await context.SaveChangesAsync(ct);
    }

    public async Task<BookRecord?> GetBookRecordForFileAsync(int mangaFileId, string filePath, CancellationToken ct = default)
    {
        return await context.BookRecord.FirstOrDefaultAsync(r => r.MangaFileId == mangaFileId, ct)
               ?? await context.BookRecord.FirstOrDefaultAsync(r => r.FilePath == filePath, ct);
    }

    public async Task<int> LinkBookRecordsToFilesAsync(CancellationToken ct = default)
    {
        var unlinked = await context.BookRecord.Where(r => r.MangaFileId == null).ToListAsync(ct);
        if (unlinked.Count == 0) return 0;

        var paths = unlinked.Select(r => r.FilePath).ToList();
        var files = await context.MangaFile.Where(f => paths.Contains(f.FilePath))
            .Select(f => new { f.Id, f.FilePath }).ToListAsync(ct);
        var byPath = files.GroupBy(f => f.FilePath).ToDictionary(g => g.Key, g => g.First().Id);

        var linked = 0;
        foreach (var record in unlinked)
        {
            if (!byPath.TryGetValue(record.FilePath, out var fileId)) continue;
            record.MangaFileId = fileId;
            linked++;
        }

        if (linked > 0) await context.SaveChangesAsync(ct);

        return linked;
    }

    public async Task<IList<BookRecord>> GetBookRecordsUnderAsync(string folder, CancellationToken ct = default)
    {
        // SQLite's LIKE ignores case, so the exact check is done here
        var records = await context.BookRecord.Where(r => r.FilePath.StartsWith(folder + "/")).ToListAsync(ct);
        return records.Where(r => r.FilePath.StartsWith(folder + "/", StringComparison.Ordinal)).ToList();
    }

    public async Task<IList<int>> GetSeriesIdsUnderAsync(string folder, CancellationToken ct = default)
    {
        var files = await context.MangaFile.Where(f => f.FilePath.StartsWith(folder + "/"))
            .Select(f => new { f.FilePath, f.Chapter.Volume.SeriesId }).ToListAsync(ct);
        return files.Where(f => f.FilePath.StartsWith(folder + "/", StringComparison.Ordinal)).Select(f => f.SeriesId).Distinct().ToList();
    }

    public async Task MoveSeriesToLibraryAsync(Series series, int libraryId, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        series.LibraryId = libraryId;
        await context.SaveChangesAsync(ct);

        var id = series.Id;
        await context.AppUserProgresses.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, libraryId), ct);
        await context.AppUserAnnotation.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, libraryId), ct);
        await context.AppUserTableOfContent.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, libraryId), ct);
        await context.AppUserReadingSessionActivityData.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, libraryId), ct);
        await context.ScrobbleEvent.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, libraryId), ct);
        await context.ScrobbleError.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, libraryId), ct);
        // Kavita 0.9.2 files each media error under its library and series; the series' scan then puts their paths right
        await context.MediaError.Where(x => x.SeriesId == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.LibraryId, (int?) libraryId), ct);
        await transaction.CommitAsync(ct);

        // What is in memory still has the old library on it
        context.ChangeTracker.Clear();
    }

    public async Task<IList<string>> GetUsersWithoutAccessAsync(int libraryId, int otherLibraryId, CancellationToken ct = default)
    {
        return await context.AppUser
            .Where(u => u.Libraries.Any(l => l.Id == libraryId) && u.Libraries.All(l => l.Id != otherLibraryId))
            .Select(u => u.UserName!).OrderBy(n => n).ToListAsync(ct);
    }

    public async Task<IList<FiledBook>> GetFiledBooksAsync(int? seriesId, CancellationToken ct = default)
    {
        var rows = await context.BookRecord.AsNoTracking()
            .Where(r => r.MangaFile != null && (seriesId == null || r.MangaFile.Chapter.Volume.SeriesId == seriesId))
            .Select(r => new
            {
                Record = r, FileId = r.MangaFile!.Id, r.MangaFile.Chapter.Volume.SeriesId, SeriesName = r.MangaFile.Chapter.Volume.Series.Name,
                r.MangaFile.Chapter.Volume.Series.LibraryId,
            }).ToListAsync(ct);
        var libraries = (await GetLibrariesWithFoldersAsync(ct)).ToDictionary(l => l.Id);

        return rows.Select(r => new FiledBook(r.Record, r.FileId, r.SeriesId, r.SeriesName, libraries[r.LibraryId].Name, libraries[r.LibraryId].Type,
            libraries[r.LibraryId].Folders.Select(f => f.Path).ToList())).ToList();
    }

    public async Task<IList<BookRecord>> GetBookRecordsForLibraryAsync(int libraryId, CancellationToken ct = default)
    {
        return await context.BookRecord.AsNoTracking().Where(r => r.LibraryId == libraryId).ToListAsync(ct);
    }

    public async Task<IList<string>> GetBookRecordPathsAsync(CancellationToken ct = default)
    {
        return await context.BookRecord.Select(r => r.FilePath).ToListAsync(ct);
    }

    public async Task<IList<(Series Series, IList<string> Files)>> GetSeriesFilePathsAsync(int libraryId, CancellationToken ct = default)
    {
        var series = await context.Series.Where(s => s.LibraryId == libraryId).ToListAsync(ct);
        var files = (await context.MangaFile.Where(f => f.Chapter.Volume.Series.LibraryId == libraryId)
            .Select(f => new { f.Chapter.Volume.SeriesId, f.FilePath }).ToListAsync(ct)).ToLookup(f => f.SeriesId, f => f.FilePath);
        return series.Select(s => (s, (IList<string>) files[s.Id].ToList())).ToList();
    }

    public void AddLogEntry(OrganizerLogEntry entry)
    {
        context.OrganizerLog.Add(entry);
    }

    public async Task<IList<OrganizerLogEntryDto>> GetLogAsync(int count, CancellationToken ct = default)
    {
        return await context.OrganizerLog.OrderByDescending(e => e.Id).Take(count)
            .Select(e => new OrganizerLogEntryDto(e.AtUtc, e.LibraryName, e.Action, e.Reason, e.Path, e.NewPath))
            .ToListAsync(ct);
    }

    public async Task DeleteLogBeforeAsync(DateTime utc, CancellationToken ct = default)
    {
        await context.OrganizerLog.Where(e => e.AtUtc < utc).ExecuteDeleteAsync(ct);
    }

    public async Task<IList<Library>> GetLibrariesWithFoldersAsync(CancellationToken ct = default)
    {
        return await context.Library.Include(l => l.Folders).AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct);
    }

    public async Task<Library?> GetLibraryWithFoldersAsync(int libraryId, CancellationToken ct = default)
    {
        return await context.Library
            .Include(l => l.Folders)
            .Include(l => l.LibraryFileTypes)
            .AsSplitQuery()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == libraryId, ct);
    }

    public async Task<string?> GetSeriesFolderAsync(int libraryId, string normalizedName, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(normalizedName)) return null;

        return await context.Series
            .Where(s => s.LibraryId == libraryId &&
                        (s.NormalizedName == normalizedName || s.NormalizedLocalizedName == normalizedName ||
                         s.NormalizedOriginalName == normalizedName))
            .Select(s => s.LowestFolderPath ?? s.FolderPath)
            .FirstOrDefaultAsync(ct);
    }
}
