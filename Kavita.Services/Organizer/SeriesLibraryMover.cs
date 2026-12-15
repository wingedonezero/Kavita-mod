using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Organizer;
using Kavita.API.Services.Scanner;
using Kavita.Common.Extensions;
using Kavita.Models.Entities;
using Kavita.Models.Organizer;
using Kavita.Services.Extensions;
using Kavita.Services.Scanner;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <inheritdoc cref="ISeriesLibraryMover"/>
/// <remarks>
/// Kavita finds a series again by how it reads its files: the series name, volume and chapter. Another type of library
/// may read the same file differently (Comics calls a series "Name (Year)"), which would start a new series without the
/// progress. So every file is read both ways first, and a move that changes anything is refused.
/// </remarks>
public class SeriesLibraryMover(
    ILogger<SeriesLibraryMover> logger,
    IUnitOfWork unitOfWork,
    IReadingItemService readingItemService,
    IDirectoryService directoryService,
    IFolderWatchService libraryWatcher,
    ITaskScheduler taskScheduler,
    IBookRecordIndex? bookRecords = null) : ISeriesLibraryMover
{
    /// <param name="Root">The library folder it is in now</param>
    private sealed record FileMove(string From, string To, string Root);
    private sealed record Plan(Series Series, Library Target, string TargetRoot, string NewFolder, IList<FileMove> Files);

    public async Task<LibraryMoveDto> PreviewAsync(int seriesId, int libraryId, CancellationToken ct = default)
    {
        var (plan, problem) = await PlanAsync(seriesId, libraryId, ct);
        return plan == null
            ? new LibraryMoveDto { Problem = problem }
            : new LibraryMoveDto
            {
                NewFolder = plan.NewFolder, Books = plan.Files.Count,
                LoseAccess = await unitOfWork.OrganizerRepository.GetUsersWithoutAccessAsync(plan.Series.LibraryId, libraryId, ct),
            };
    }

    public async Task<LibraryMoveDto> MoveAsync(int seriesId, int libraryId, CancellationToken ct = default)
    {
        Plan? plan = null;
        await OrganizerLock.Gate.WaitAsync(ct);
        libraryWatcher.StopWatching();
        var moved = new List<FileMove>();
        try
        {
            (plan, var problem) = await PlanAsync(seriesId, libraryId, ct);
            if (plan == null) return new LibraryMoveDto { Problem = problem };

            foreach (var file in plan.Files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.To)!);
                WholeFileMove.Move(file.From, file.To);
                moved.Add(file);
            }

            // From here on it is not cancelled part way: it completes, or is undone
            await UpdateRecordsAsync(plan);
        }
        catch (Exception ex)
        {
            unitOfWork.OrganizerRepository.DiscardUnsavedChanges();
            logger.LogError(ex, "[SeriesLibraryMover] Could not move series {SeriesId} to library {LibraryId}", seriesId, libraryId);
            var stuck = PutBack(moved);
            if (plan != null) foreach (var file in plan.Files) RemoveEmptyFolders(file.To, plan.TargetRoot);
            if (ex is OperationCanceledException && stuck == 0) throw;
            return new LibraryMoveDto
            {
                Problem = stuck == 0
                    ? $"It could not be moved, so everything was put back: {ex.Message}"
                    : $"It could not be moved, and {stuck} files could not be put back; see the log: {ex.Message}",
            };
        }
        finally
        {
            await libraryWatcher.StartWatching();
            OrganizerLock.Gate.Release();
        }

        bookRecords?.Invalidate();
        foreach (var file in plan.Files) RemoveEmptyFolders(file.From, file.Root);
        logger.LogInformation("[SeriesLibraryMover] Moved {Series} ({Count} files) to {Library}", plan.Series.Name, plan.Files.Count, plan.Target.Name);

        try
        {
            await taskScheduler.EnqueueScanSeries(libraryId, seriesId, true);
        }
        catch (InvalidOperationException ex)
        {
            // No job storage (e.g. in tests); the next scheduled scan does it
            logger.LogWarning(ex, "[SeriesLibraryMover] Could not queue a scan of series {SeriesId}", seriesId);
        }

        return new LibraryMoveDto { NewFolder = plan.NewFolder, Books = plan.Files.Count };
    }

    private async Task<(Plan? Plan, string? Problem)> PlanAsync(int seriesId, int libraryId, CancellationToken ct)
    {
        var series = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(seriesId, ct);
        if (series == null) return (null, "The series no longer exists");
        var target = await unitOfWork.OrganizerRepository.GetLibraryWithFoldersAsync(libraryId, ct);
        if (target == null) return (null, "The library no longer exists");
        if (target.Id == series.LibraryId) return (null, $"The series is already in {target.Name}");

        var targetRoot = target.Folders.Select(f => Normalize(f.Path)).FirstOrDefault();
        if (targetRoot == null || !Directory.Exists(targetRoot)) return (null, $"{target.Name}'s folder is not there");
        if (ScanIsRunning(series, target)) return (null, "A scan is running; try again when it finishes");

        var roots = series.Library.Folders.Select(f => Normalize(f.Path)).ToList();
        var paths = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => Normalize(f.FilePath)).ToList();
        if (paths.Count == 0) return (null, "The series has no books");

        // Books filed since the last scan are in the series' folder with a record, but Kavita has no file for them yet
        var folder = Normalize(series.LowestFolderPath ?? series.FolderPath ?? Path.GetDirectoryName(paths[0])!);
        if (!roots.Contains(folder) && (await unitOfWork.OrganizerRepository.GetSeriesIdsUnderAsync(folder, ct)).All(id => id == seriesId))
        {
            var filed = (await unitOfWork.OrganizerRepository.GetBookRecordsUnderAsync(folder, ct)).Select(r => r.FilePath);
            paths = paths.Union(filed.Where(File.Exists)).ToList();
        }

        var files = new List<FileMove>();
        foreach (var path in paths)
        {
            var root = roots.FirstOrDefault(r => path.StartsWith(r + "/", StringComparison.Ordinal));
            if (root == null || !File.Exists(path)) return (null, $"{Path.GetFileName(path)} is not where it should be; scan the library first");
            if (!ImportService.CanRead(target, Path.GetExtension(path)))
            {
                return (null, $"{target.Name} is not set to read {Path.GetExtension(path).TrimStart('.').ToUpperInvariant()} files, so the series would not show up there");
            }
            if (ReadsDifferently(path, root, series.Library, target))
            {
                return (null, $"{target.Name} names or numbers these books differently from {series.Library.Name}, so Kavita would take them for " +
                              "another series and reading progress would be lost. Put them in the Import folder to file them there instead");
            }
            files.Add(new FileMove(path, targetRoot + path[root.Length..], root));
        }

        var same = await unitOfWork.OrganizerRepository.FindSeriesByAnyNameAsync(target.Id, series.Format, series.Name, series.LocalizedName, series.Id, ct);
        if (same != null) return (null, $"{target.Name} already has a series called {same.Name}");
        if (files.Select(f => Path.GetDirectoryName(f.To)!).Distinct()
                .FirstOrDefault(d => Normalize(d) != targetRoot && Directory.Exists(d) && Directory.EnumerateFileSystemEntries(d).Any()) is { } taken)
        {
            return (null, $"{target.Name} already has a folder called {Path.GetFileName(taken)}");
        }

        var newFolder = roots.Where(r => folder.StartsWith(r + "/", StringComparison.Ordinal)).Select(r => targetRoot + folder[r.Length..])
            .FirstOrDefault() ?? targetRoot;
        return (new Plan(series, target, targetRoot, newFolder, files), null);
    }

    private bool ReadsDifferently(string path, string root, Library from, Library to)
    {
        if (from.Type == to.Type) return false;

        var folder = Normalize(Path.GetDirectoryName(path)!);
        // Kavita 0.9.2 returns the reading with any problem beside it; a file that cannot be read counts as different
        var now = readingItemService.ParseFile(path, folder, root, from.Type, true)?.Info;
        var then = readingItemService.ParseFile(path, folder, root, to.Type, true)?.Info;
        return now == null || then == null || now.Series.ToNormalized() != then.Series.ToNormalized() ||
               now.Volumes != then.Volumes || now.Chapters != then.Chapters || now.IsSpecial != then.IsSpecial;
    }

    private async Task UpdateRecordsAsync(Plan plan)
    {
        var newPaths = plan.Files.ToDictionary(f => f.From, f => f.To, StringComparer.Ordinal);
        foreach (var file in plan.Series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files))
        {
            var path = newPaths[Normalize(file.FilePath)];
            var linked = await unitOfWork.OrganizerRepository.GetBookRecordForFileAsync(file.Id, file.FilePath);
            if (linked != null) SetPlace(linked, path, plan.Target.Id);
            file.FilePath = path;
            file.FileName = Parser.RemoveExtensionIfSupported(path);
            // MangaFile.UpdateLastModified is gone in Kavita 0.9.2; the scan that follows must read the file at its new place
            ScanMarks.ReadAgain(file);
        }
        foreach (var file in plan.Files)
        {
            var record = await unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(file.From);
            if (record != null) SetPlace(record, file.To, plan.Target.Id);
        }

        BookFileMover.UpdateSeriesFolders(plan.Series, [plan.TargetRoot], directoryService);
        await unitOfWork.OrganizerRepository.MoveSeriesToLibraryAsync(plan.Series, plan.Target.Id);
    }

    private static void SetPlace(BookRecord record, string path, int libraryId)
    {
        record.FilePath = path;
        record.LibraryId = libraryId;
        record.UpdatedUtc = DateTime.UtcNow;
    }

    /// <returns>How many files could not be put back</returns>
    private int PutBack(List<FileMove> moved)
    {
        var stuck = 0;
        foreach (var (from, to, _) in Enumerable.Reverse(moved))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(from)!);
                WholeFileMove.Move(to, from);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stuck++;
                logger.LogCritical(ex, "[SeriesLibraryMover] {To} could not be put back at {From}", to, from);
            }
        }

        return stuck;
    }

    /// <summary>The folders a file left, up to but never including the library's own</summary>
    private void RemoveEmptyFolders(string file, string root)
    {
        try
        {
            for (var folder = Path.GetDirectoryName(file)!; folder.StartsWith(root + "/", StringComparison.Ordinal); folder = Path.GetDirectoryName(folder)!)
            {
                if (!Directory.Exists(folder)) continue;
                if (Directory.EnumerateFileSystemEntries(folder).Any()) return;
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "[SeriesLibraryMover] Could not remove the empty folder of {File}", file);
        }
    }

    private static bool ScanIsRunning(Series series, Library target)
    {
        try
        {
            // Kavita 0.9.2's scan queue: a scan of either library, of every library, or of this series is queued or reading files
            var jobs = ScanJobQueue.Read().Jobs;
            return jobs.IsLibraryInUse(series.LibraryId, [series.Id]) || jobs.IsLibraryInUse(target.Id, []);
        }
        catch (InvalidOperationException)
        {
            return false; // No job storage (e.g. in tests)
        }
    }

    private static string Normalize(string path) => Parser.NormalizePath(Path.GetFullPath(path)).TrimEnd('/');
}
