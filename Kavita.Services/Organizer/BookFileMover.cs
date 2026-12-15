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
using Kavita.Services.Organizer.Naming;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: renames and moves books inside a library and updates Kavita's records in the same step.
/// </summary>
/// <remarks>
/// Kavita's scanner matches files by path. Left to itself, a renamed file gets a brand-new file record (losing its
/// checksum history), and a renamed series folder followed by Scan Series deletes the series with its reading
/// progress. Updating the records here, with the same ids, avoids both.
/// </remarks>
public class BookFileMover(
    ILogger<BookFileMover> logger,
    IUnitOfWork unitOfWork,
    IDirectoryService directoryService,
    IFolderWatchService libraryWatcher,
    IBookRecordIndex? bookRecords = null)
    : IBookFileMover
{
    private static SemaphoreSlim Gate => OrganizerLock.Gate;

    public async Task<MoveResult> MoveFileAsync(int fileId, string newRelativePath, CancellationToken ct = default)
    {
        var seriesId = await unitOfWork.OrganizerRepository.GetSeriesIdForFileAsync(fileId, ct);
        if (seriesId == null) return MoveResult.Fail($"No file with id {fileId}");

        var series = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(seriesId.Value, ct);
        var file = series?.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).FirstOrDefault(f => f.Id == fileId);
        if (series == null || file == null) return MoveResult.Fail($"No file with id {fileId}");

        var source = file.FilePath;
        if (!File.Exists(source)) return MoveResult.Fail("The file is not on disk; scan the library first", source);

        var root = LibraryRootFor(source, series.Library);
        if (root == null) return MoveResult.Fail("The file is not inside any of its library's folders", source);

        var (target, problem) = ResolveTarget(root, newRelativePath);
        if (problem != null) return MoveResult.Fail(problem, source);
        if (!string.Equals(Path.GetExtension(source), Path.GetExtension(target), StringComparison.OrdinalIgnoreCase))
        {
            return MoveResult.Fail("A move cannot change the file's extension", source);
        }
        if (SamePath(source, target)) return new MoveResult { Success = true, OldPath = source, NewPath = source };
        if (File.Exists(target) || Directory.Exists(target)) return MoveResult.Fail($"Something already exists at {target}", source);
        if (IsScanRunning(series)) return MoveResult.Fail("A scan of this library or series is running; try again when it finishes", source);

        await Gate.WaitAsync(ct);
        libraryWatcher.StopWatching();
        try
        {
            var size = new FileInfo(source).Length;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target, overwrite: false);
            if (new FileInfo(target).Length != size)
            {
                File.Move(target, source, overwrite: false);
                return MoveResult.Fail("The moved file has a different size; it was moved back", source);
            }

            try
            {
                await UpdateFileRecord(file, target, ct);
                UpdateSeriesFolders(series);
                await unitOfWork.CommitAsync(ct);
                bookRecords?.Invalidate();
            }
            catch (Exception ex)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                File.Move(target, source, overwrite: false);
                logger.LogError(ex, "[BookFileMover] Could not update records after moving {Source}; the file was moved back", source);
                return MoveResult.Fail("Could not update Kavita's records; the file was moved back", source);
            }

            RemoveEmptyFolders(Path.GetDirectoryName(source)!, root);
            logger.LogInformation("[BookFileMover] Moved {Source} -> {Target}", source, target);

            return new MoveResult { Success = true, OldPath = source, NewPath = Parser.NormalizePath(target) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "[BookFileMover] Could not move {Source}", source);
            return MoveResult.Fail($"Could not move the file: {ex.Message}", source);
        }
        finally
        {
            await libraryWatcher.StartWatching();
            Gate.Release();
        }
    }

    public async Task<MoveResult> MoveSeriesFolderAsync(int seriesId, string newRelativeFolder, CancellationToken ct = default)
    {
        var series = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(seriesId, ct);
        if (series == null) return MoveResult.Fail($"No series with id {seriesId}");

        var files = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).ToList();
        var current = series.LowestFolderPath ?? series.FolderPath;
        if (string.IsNullOrEmpty(current) || !Directory.Exists(current)) return MoveResult.Fail("The series folder is not on disk; scan the library first", current);

        var root = LibraryRootFor(current, series.Library);
        if (root == null || SamePath(root, current)) return MoveResult.Fail("The series has no folder of its own inside the library", current);
        if (files.Any(f => !IsInside(f.FilePath, current)))
        {
            return MoveResult.Fail("Some of the series' files are outside its folder; move them one at a time instead", current);
        }

        var folder = Parser.NormalizePath(Path.GetFullPath(current)).TrimEnd('/');
        if ((await unitOfWork.OrganizerRepository.GetSeriesIdsUnderAsync(folder, ct)).Any(id => id != seriesId))
        {
            return MoveResult.Fail("Another series has files in this folder", current);
        }

        var (target, problem) = ResolveTarget(root, newRelativeFolder);
        if (problem != null) return MoveResult.Fail(problem, current);
        if (SamePath(current, target)) return new MoveResult { Success = true, OldPath = current, NewPath = current };
        if (IsInside(target, current)) return MoveResult.Fail("A folder cannot be moved inside itself", current);
        if (File.Exists(target) || Directory.Exists(target)) return MoveResult.Fail($"Something already exists at {target}", current);
        if (IsScanRunning(series)) return MoveResult.Fail("A scan of this library or series is running; try again when it finishes", current);

        await Gate.WaitAsync(ct);
        libraryWatcher.StopWatching();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(current, target);

            var newPaths = files.ToDictionary(f => f, f => Path.Join(target, Path.GetRelativePath(current, f.FilePath)));
            if (newPaths.Values.Any(p => !File.Exists(p)))
            {
                Directory.Move(target, current);
                return MoveResult.Fail("Not every file arrived in the new folder; the folder was moved back", current);
            }

            try
            {
                foreach (var (file, path) in newPaths)
                {
                    await UpdateFileRecord(file, path, ct);
                }
                // Books filed since the last scan have a record but no Kavita file yet
                foreach (var record in (await unitOfWork.OrganizerRepository.GetBookRecordsUnderAsync(folder, ct))
                         .Where(r => r.FilePath.StartsWith(folder + "/", StringComparison.Ordinal)))
                {
                    record.FilePath = Parser.NormalizePath(Path.GetFullPath(target)).TrimEnd('/') + record.FilePath[folder.Length..];
                }
                UpdateSeriesFolders(series);
                await unitOfWork.CommitAsync(ct);
                bookRecords?.Invalidate();
            }
            catch (Exception ex)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                Directory.Move(target, current);
                logger.LogError(ex, "[BookFileMover] Could not update records after moving {Source}; the folder was moved back", current);
                return MoveResult.Fail("Could not update Kavita's records; the folder was moved back", current);
            }

            RemoveEmptyFolders(Path.GetDirectoryName(current)!, root);
            logger.LogInformation("[BookFileMover] Moved series folder {Source} -> {Target}", current, target);

            return new MoveResult { Success = true, OldPath = current, NewPath = Parser.NormalizePath(target) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "[BookFileMover] Could not move {Source}", current);
            return MoveResult.Fail($"Could not move the folder: {ex.Message}", current);
        }
        finally
        {
            await libraryWatcher.StartWatching();
            Gate.Release();
        }
    }

    /// <summary>
    /// Sets the file's path fields exactly as a fresh scan would, so the next scan finds the same record, and moves
    /// the organizer's book record with it
    /// </summary>
    private async Task UpdateFileRecord(MangaFile file, string path, CancellationToken ct)
    {
        var record = await unitOfWork.OrganizerRepository.GetBookRecordForFileAsync(file.Id, file.FilePath, ct);
        if (record != null)
        {
            record.FilePath = Parser.NormalizePath(path);
            record.MangaFileId = file.Id;
            record.UpdatedUtc = DateTime.UtcNow;
        }

        file.FilePath = Parser.NormalizePath(path);
        file.FileName = Parser.RemoveExtensionIfSupported(path);
        file.Extension = Path.GetExtension(path).ToLowerInvariant();
        // MangaFile.UpdateLastModified is gone in Kavita 0.9.2. Its scanner would keep a moved file as it is, since the
        // size and write time still match; the next scan must read it at its new place, as the earlier scanner did
        ScanMarks.ReadAgain(file);
    }

    /// <summary>
    /// Works out the series' folders the same way the scanner does
    /// </summary>
    private void UpdateSeriesFolders(Series series) =>
        UpdateSeriesFolders(series, series.Library.Folders.Select(f => Parser.NormalizePath(f.Path)).ToList(), directoryService);

    internal static void UpdateSeriesFolders(Series series, IList<string> libraryFolders, IDirectoryService directoryService)
    {
        var files = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files)
            .Select(f => Parser.NormalizePath(f.FilePath)).ToList();

        if (files.Count == 0) return;

        // As ProcessSeries.UpdateSeriesFolderPath does it in Kavita 0.9.2
        var highest = directoryService.FindHighestDirectoriesFromFiles(libraryFolders, files);
        if (highest.Keys.Count > 0 && libraryFolders.Any(highest.Keys.First().IsInsideFolder))
        {
            series.FolderPath = highest.Keys.First();
        }

        // Null when the files share no folder below the library root; the scanner clears it then too
        series.LowestFolderPath = directoryService.FindLowestDirectoriesFromFiles(libraryFolders, files);
    }

    private static bool IsScanRunning(Series series)
    {
        try
        {
            // A scan of this library, of every library, or of this series is queued or reading files
            return ScanJobQueue.Read().Jobs.IsLibraryInUse(series.LibraryId, [series.Id]);
        }
        catch (InvalidOperationException)
        {
            return false; // No job storage (e.g. in tests): nothing can be running
        }
    }

    private static string? LibraryRootFor(string path, Library library)
    {
        return library.Folders
            .Select(f => Parser.NormalizePath(f.Path).TrimEnd('/'))
            .Where(root => IsInside(path, root) || SamePath(path, root))
            .OrderByDescending(root => root.Length)
            .FirstOrDefault();
    }

    /// <summary>
    /// The full target path, or why the relative path cannot be used. Every folder and file name must already be a
    /// clean, portable name (see <see cref="NameCleaner"/>), and the target must stay inside the library folder.
    /// </summary>
    private static (string Target, string? Problem) ResolveTarget(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return (string.Empty, "No new path given");
        if (Path.IsPathRooted(relative)) return (string.Empty, "The new path must be relative to the library folder");

        var components = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var component in components)
        {
            if (component is "." or "..") return (string.Empty, "The new path cannot contain '.' or '..'");
            var extension = Path.GetExtension(component);
            var stem = component[..^extension.Length];
            var cleaned = component == components[^1] && extension.Length > 0
                ? NameCleaner.CleanComponent(stem) + extension
                : NameCleaner.CleanComponent(component);
            if (cleaned != component) return (string.Empty, $"'{component}' is not a clean name; it would be '{cleaned}'");
        }

        var target = Path.GetFullPath(Path.Join(root, string.Join('/', components)));

        return IsInside(target, root) ? (target, null) : (string.Empty, "The new path leaves the library folder");
    }

    private static bool IsInside(string path, string folder)
    {
        var p = Parser.NormalizePath(Path.GetFullPath(path)).TrimEnd('/');
        var f = Parser.NormalizePath(Path.GetFullPath(folder)).TrimEnd('/') + "/";

        return p.StartsWith(f, StringComparison.Ordinal);
    }

    private static bool SamePath(string a, string b) =>
        Parser.NormalizePath(Path.GetFullPath(a)).TrimEnd('/') == Parser.NormalizePath(Path.GetFullPath(b)).TrimEnd('/');

    /// <summary>
    /// Removes folders the move left empty, walking up to (but never including) the library folder
    /// </summary>
    private void RemoveEmptyFolders(string folder, string root)
    {
        var current = folder;
        while (IsInside(current, root) && Directory.Exists(current) && !Directory.EnumerateFileSystemEntries(current).Any())
        {
            Directory.Delete(current);
            logger.LogInformation("[BookFileMover] Removed empty folder {Folder}", current);
            current = Path.GetDirectoryName(current)!;
        }
    }
}
