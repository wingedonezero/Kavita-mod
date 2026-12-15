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
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Metadata;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: edits a book already in a library. It stays in its library; moving it to another goes through Import.
/// </summary>
/// <remarks>
/// Save, in order: write the details into the file where the format allows (on a checked copy that replaces the
/// original), update the organizer's record, rename the file through <see cref="IBookFileMover"/> if its name
/// changes (so Kavita keeps the same file, chapter and reading progress), then rescan the series.
/// </remarks>
public class LibraryBookService(
    ILogger<LibraryBookService> logger,
    IUnitOfWork unitOfWork,
    IImportService importService,
    IBookMetadataWriter metadataWriter,
    IBookFileMover bookFileMover,
    IFolderWatchService libraryWatcher,
    ITaskScheduler taskScheduler,
    IBookRecordIndex? bookRecords = null,
    SeriesMover? seriesMover = null,
    SeriesFolderNamer? seriesFolders = null)
    : ILibraryBookService
{
    public async Task<LibraryBookDto> GetAsync(int fileId, CancellationToken ct = default)
    {
        var (series, file, root) = await LoadAsync(fileId, ct);
        return await BuildAsync(series, file, root, true, ct);
    }

    public async Task<LibrarySeriesDto> GetSeriesAsync(int seriesId, CancellationToken ct = default)
    {
        var series = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(seriesId, ct)
                     ?? throw new FileNotFoundException($"No series with id {seriesId}");

        var books = new List<LibraryBookDto>();
        var missing = new List<string>();
        foreach (var file in series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files))
        {
            var root = RootFor(series, file.FilePath);
            if (root == null || !File.Exists(file.FilePath))
            {
                missing.Add(Parser.NormalizePath(file.FilePath));
                continue;
            }

            // No checksums here: a long series would take a while, and pairing does not need them
            books.Add(await BuildAsync(series, file, root, false, ct));
        }

        return new LibrarySeriesDto
        {
            SeriesId = series.Id, SeriesName = series.Name, LibraryId = series.LibraryId, LibraryName = series.Library.Name,
            Books = books.OrderBy(b => b.Draft.RelativePath, StringComparer.OrdinalIgnoreCase).ToList(),
            Missing = missing,
        };
    }

    public async Task<IList<ImportApplyBatchItemDto>> SaveManyAsync(IList<ImportDraftDto> drafts, CancellationToken ct = default)
    {
        var results = new List<ImportApplyBatchItemDto>();
        var scans = new List<(int LibraryId, int? SeriesId)>();
        var moves = new List<SeriesMove>();
        foreach (var draft in drafts)
        {
            ct.ThrowIfCancellationRequested();
            var (result, scan, move) = await SaveOneAsync(draft, ct);
            if (scan != null) scans.Add(scan.Value);
            if (move != null) moves.Add(move);
            results.Add(new ImportApplyBatchItemDto { RelativePath = draft.RelativePath, Result = result });
        }

        // Books that changed series take their Kavita records along before the scan, so progress is kept
        await MoveSeriesAsync(moves, ct);
        if (seriesFolders != null)
        {
            var renamed = await seriesFolders.FollowStartYearsAsync(results.Select(r => r.Result).ToList(), ct);
            results = results.Select((r, i) => r with { Result = renamed[i] }).ToList();
        }

        // One scan once every book is written: the library if any book changed series, otherwise each series
        foreach (var library in scans.GroupBy(s => s.LibraryId))
        {
            if (library.Any(s => s.SeriesId == null)) await QueueScanAsync(library.Key, null);
            else foreach (var seriesId in library.Select(s => s.SeriesId).Distinct()) await QueueScanAsync(library.Key, seriesId);
        }

        logger.LogInformation("[LibraryBook] Batch of {Count}: {Done} saved, {Failed} failed",
            results.Count, results.Count(r => r.Result.Success), results.Count(r => !r.Result.Success));

        return results;
    }

    private async Task<LibraryBookDto> BuildAsync(Series series, MangaFile file, string root, bool withChecksums, CancellationToken ct)
    {
        var relative = Parser.NormalizePath(Path.GetRelativePath(root, file.FilePath));

        var record = await unitOfWork.OrganizerRepository.GetBookRecordForFileAsync(file.Id, file.FilePath, ct);
        var draft = record != null
            ? ImportService.DraftFromRecord(record, relative)
            : await importService.DraftFromFileAsync(file.FilePath, root, ct);

        // A file that says nothing about its series still belongs to the one Kavita put it in
        if (string.IsNullOrWhiteSpace(draft.Metadata.Series)) draft = draft with { Metadata = draft.Metadata with { Series = series.Name } };

        var sums = withChecksums ? FileFingerprint.Compute(file.FilePath) : null;

        // What the file holds: the record's snapshot, read again only when the file has changed since
        FileDetailsDto? fileDetails;
        if (record != null)
        {
            if (sums != null && sums.Error == null && (record.FileFormat == null || record.FileDetailsCrc32 != sums.FileCrc32))
            {
                BookFiling.TakeSnapshot(record, file.FilePath, sums.FileCrc32);
                await unitOfWork.CommitAsync(ct);
            }
            fileDetails = BookFiling.Snapshot(record);
        }
        else
        {
            fileDetails = withChecksums ? Metadata.BookMetadataReader.Read(file.FilePath) : null;
        }
        var chapter = series.Volumes.SelectMany(v => v.Chapters).First(c => c.Files.Contains(file));
        var volume = series.Volumes.First(v => v.Chapters.Contains(chapter));
        return new LibraryBookDto
        {
            Draft = draft with { RelativePath = relative, LibraryId = series.LibraryId, FileId = file.Id, FromRecord = record != null, File = fileDetails },
            FilePath = Parser.NormalizePath(file.FilePath),
            SeriesId = series.Id,
            SeriesName = series.Name,
            LibraryId = series.LibraryId,
            LibraryName = series.Library.Name,
            ChapterId = chapter.Id,
            VolumeId = volume.Id,
            Bytes = sums?.Bytes ?? new FileInfo(file.FilePath).Length,
            FileCrc32 = sums?.FileCrc32,
            ContentFingerprint = sums?.ContentFingerprint,
            HasRecord = record != null,
            CanHoldMetadata = CanHoldMetadataInPlace(file.FilePath),
            Format = Parser.ParseFormat(file.FilePath) switch
            {
                MangaFormat.Epub => "epub",
                MangaFormat.Archive => "archive",
                MangaFormat.Pdf => "pdf",
                MangaFormat.Image => "image",
                _ => "unsupported",
            },
            KavitaVolume = volume.Name == Parser.LooseLeafVolume ? null : volume.Name,
            KavitaNumber = chapter.Range == Parser.DefaultChapter || chapter.IsSpecial ? null : chapter.Range,
        };
    }

    public async Task<ImportNamePreviewDto> PreviewNameAsync(ImportDraftDto draft, CancellationToken ct = default) =>
        await NamePreviewAsync(draft, ct) with
        {
            SeriesSort = SortNames.For(draft.Metadata.Series, draft.Metadata.Language),
            TitleSort = SortNames.For(draft.Metadata.Title, draft.Metadata.Language),
        };

    private async Task<ImportNamePreviewDto> NamePreviewAsync(ImportDraftDto draft, CancellationToken ct)
    {
        if (draft.FileId == null) return new ImportNamePreviewDto { Error = "No book chosen" };

        var (series, file, root) = await LoadAsync(draft.FileId.Value, ct);
        var library = series.Library;
        try
        {
            var kind = draft.Kind ?? ImportService.DefaultKind(library.Type, draft.Metadata);
            var (folder, name, existing) = await importService.BuildTargetAsync(draft with { LibraryId = library.Id }, library, kind,
                "CRC32", Path.GetExtension(file.FilePath), ct);
            if (existing && seriesFolders != null &&
                await seriesFolders.PreviewAsync(Path.Join(folder, name.Folder), file.FilePath, draft.StartYear, ct) is { } renamed)
            {
                name = name with { Folder = renamed };
            }
            var target = Path.Join(folder, name.Folder, name.FileName);

            return new ImportNamePreviewDto
            {
                LibraryFolder = Parser.NormalizePath(folder), Folder = name.Folder, FileName = name.FileName,
                TargetPath = Parser.NormalizePath(target), TargetExists = File.Exists(target) || Directory.Exists(target),
                ExistingSeriesFolder = existing,
            };
        }
        catch (ArgumentException ex)
        {
            return new ImportNamePreviewDto { LibraryFolder = Parser.NormalizePath(root), Error = ex.Message };
        }
    }

    public async Task<ImportApplyResultDto> SaveAsync(ImportDraftDto draft, CancellationToken ct = default)
    {
        var (result, scan, move) = await SaveOneAsync(draft, ct);
        if (move != null) await MoveSeriesAsync([move], ct);
        if (seriesFolders != null) result = (await seriesFolders.FollowStartYearsAsync([result], ct))[0];
        if (scan != null) await QueueScanAsync(scan.Value.LibraryId, scan.Value.SeriesId);

        return result;
    }

    /// <summary>Saves one book; returns what to scan afterwards (the series, or the library when its series changed)</summary>
    private async Task MoveSeriesAsync(IList<SeriesMove> moves, CancellationToken ct)
    {
        if (moves.Count == 0) return;

        await (seriesMover ?? new SeriesMover(Microsoft.Extensions.Logging.Abstractions.NullLogger<SeriesMover>.Instance, unitOfWork))
            .ApplyAsync(moves, ct);
        bookRecords?.Invalidate();
    }

    /// <summary>Saves one book; returns what to scan afterwards, and its series change if it has one</summary>
    private async Task<(ImportApplyResultDto Result, (int LibraryId, int? SeriesId)? Scan, SeriesMove? Move)> SaveOneAsync(ImportDraftDto draft, CancellationToken ct)
    {
        if (draft.FileId == null) return (Fail("No book chosen"), null, null);

        Series series;
        MangaFile file;
        try
        {
            (series, file, _) = await LoadAsync(draft.FileId.Value, ct);
        }
        catch (FileNotFoundException ex)
        {
            return (Fail(ex.Message), null, null);
        }

        var library = series.Library;
        var path = file.FilePath;
        var kind = draft.Kind ?? ImportService.DefaultKind(library.Type, draft.Metadata);
        draft = draft with { Kind = kind, LibraryId = library.Id };

        // The name is worked out before anything is written, so a draft that cannot be named changes nothing
        try
        {
            await importService.BuildTargetAsync(draft, library, kind, "CRC32", Path.GetExtension(path), ct);
        }
        catch (ArgumentException ex)
        {
            return (Fail(ex.Message), null, null);
        }

        var warnings = new System.Collections.Generic.List<string>();
        var canHoldMetadata = CanHoldMetadataInPlace(path);
        string crc;
        BookMetadataWriteResult? written = null;

        await OrganizerLock.Gate.WaitAsync(ct);
        libraryWatcher.StopWatching();
        try
        {
            // 1. Details into the file, where the format allows; the writer checks the content is untouched
            crc = FileFingerprint.HashWholeFile(path).Crc32;
            if (canHoldMetadata)
            {
                written = metadataWriter.Write(path, BookFiling.ForWriting(BookFiling.WithProviderIds(draft)));
                if (!written.Success) return (Fail($"Could not write the details into the file: {written.Error}. Nothing was changed."), null, null);
                crc = written.FileCrc32After!;
            }
            else
            {
                warnings.Add("This format cannot hold the details; they are kept in the organizer's record");
            }
            if (canHoldMetadata && BookFiling.IsbnNotWritten(path, draft.Metadata.Isbn) is { } isbnNote) warnings.Add(isbnNote);

            // 2. The record keeps every detail, linked to Kavita's file
            await BookFiling.SaveRecordAsync(unitOfWork, draft, library.Id, path, written?.ContentFingerprint, crc, ct);
            await unitOfWork.CommitAsync(ct);
            var record = await unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(Parser.NormalizePath(path), ct);
            if (record != null)
            {
                record.MangaFileId = file.Id;
            }
            // The next scan reads this file again even when only its record changed (see ScanMarks)
            ScanMarks.ReadAgain(file);
            await unitOfWork.CommitAsync(ct);
            bookRecords?.Invalidate();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "[LibraryBook] Could not save {Path}", path);
            return (Fail($"Could not save: {ex.Message}"), null, null);
        }
        finally
        {
            await libraryWatcher.StartWatching();
            OrganizerLock.Gate.Release();
        }

        // 3. Its new name (with the CRC32 of the finished file), moved with Kavita's records so nothing is lost
        var target = path;
        var (folder, name, _) = await importService.BuildTargetAsync(draft, library, kind, crc, Path.GetExtension(path), ct);
        var wanted = Path.GetFullPath(Path.Join(folder, name.Folder, name.FileName));
        if (!string.Equals(Path.GetFullPath(path), wanted, StringComparison.Ordinal))
        {
            var moved = await bookFileMover.MoveFileAsync(file.Id, Parser.NormalizePath(Path.Join(name.Folder, name.FileName)), ct);
            if (moved.Success) target = moved.NewPath ?? wanted;
            else warnings.Add($"The details were saved, but the file could not be renamed: {moved.Error}");
        }

        // 4. Kavita reads the new details; a book moved to another series needs the whole library scanned
        var normalized = draft.Metadata.Series?.ToNormalized();
        var sameSeries = normalized == series.NormalizedName || normalized == series.NormalizedLocalizedName ||
                         normalized == series.NormalizedOriginalName;
        logger.LogInformation("[LibraryBook] Saved {Path} -> {Target} (CRC32 {Crc}, metadata {Written})",
            path, target, crc, written != null ? "written" : "record only");

        return (new ImportApplyResultDto
        {
            Success = true,
            LibraryId = library.Id,
            TargetPath = Parser.NormalizePath(target),
            FileCrc32 = crc,
            MetadataWritten = written != null,
            PackagingFixed = written?.PackagingFixed ?? false,
            Warnings = warnings,
        }, (library.Id, sameSeries ? series.Id : null),
            sameSeries || string.IsNullOrWhiteSpace(draft.Metadata.Series)
                ? null
                : new SeriesMove(file.Id, series.Id, draft.Metadata.Series, draft.Metadata.LocalizedSeries));
    }

    /// <summary>
    /// EPUB and zip-based comics; a CBR, CB7 or CBT in a library keeps its format (repacking would change its extension)
    /// </summary>
    private static bool CanHoldMetadataInPlace(string path) => BookFiling.CanHoldMetadata(path) && !ArchiveConverter.NeedsConversion(path);

    private async Task<(Series Series, MangaFile File, string Root)> LoadAsync(int fileId, CancellationToken ct)
    {
        var seriesId = await unitOfWork.OrganizerRepository.GetSeriesIdForFileAsync(fileId, ct)
                       ?? throw new FileNotFoundException($"No file with id {fileId}");
        var series = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(seriesId, ct)
                     ?? throw new FileNotFoundException($"No file with id {fileId}");
        var file = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).First(f => f.Id == fileId);
        if (!File.Exists(file.FilePath)) throw new FileNotFoundException("The file is not on disk; scan the library first", file.FilePath);

        var root = RootFor(series, file.FilePath)
                   ?? throw new FileNotFoundException("The file is not inside any of its library's folders", file.FilePath);

        return (series, file, root);
    }

    /// <summary>The library folder the file is in</summary>
    private static string? RootFor(Series series, string path)
    {
        var full = Parser.NormalizePath(Path.GetFullPath(path));
        return series.Library.Folders
            .Select(f => Parser.NormalizePath(Path.GetFullPath(f.Path)).TrimEnd('/'))
            .FirstOrDefault(r => full.StartsWith(r + "/", StringComparison.Ordinal));
    }

    private async Task QueueScanAsync(int libraryId, int? seriesId)
    {
        try
        {
            if (seriesId != null) await taskScheduler.EnqueueScanSeries(libraryId, seriesId.Value, true);
            else await taskScheduler.EnqueueScanLibrary(libraryId);
        }
        catch (InvalidOperationException ex)
        {
            // No job storage (e.g. in tests); the next scheduled scan picks it up
            logger.LogWarning(ex, "[LibraryBook] Could not queue a scan of library {LibraryId}", libraryId);
        }
    }

    private static ImportApplyResultDto Fail(string error) => new() { Success = false, Error = error };
}
