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
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: files a book from Import into its library.
/// </summary>
/// <remarks>
/// Order: check (details complete, duplicates, target free), write the details into the file where the format
/// allows (verified by the metadata writer), name it with the CRC32 of the finished file, move it into the library
/// folder, forget the draft, and queue a scan of the library so Kavita adds it. Nothing is changed when a check
/// fails or warnings still need confirming.
/// </remarks>
public class ImportApplyService(
    ILogger<ImportApplyService> logger,
    IUnitOfWork unitOfWork,
    IImportService importService,
    IBookMetadataWriter metadataWriter,
    IBookNamer bookNamer,
    IFolderWatchService libraryWatcher,
    ITaskScheduler taskScheduler,
    IBookRecordIndex? bookRecords = null)
    : IImportApplyService
{
    public async Task<ImportApplyResultDto> ApplyAsync(ImportApplyRequestDto request, CancellationToken ct = default)
    {
        var result = await ApplyOneAsync(request, ct);
        if (result.Success && result.LibraryId != null) await QueueScanAsync(result.LibraryId.Value);

        return result;
    }

    public async Task<IList<ImportApplyBatchItemDto>> ApplyManyAsync(ImportApplyBatchRequestDto request, CancellationToken ct = default)
    {
        var results = new List<ImportApplyBatchItemDto>();
        var libraries = new HashSet<int>();
        foreach (var path in request.RelativePaths.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            var result = await ApplyOneAsync(new ImportApplyRequestDto { RelativePath = path, Confirmed = request.Confirmed }, ct);
            if (result.Success && result.LibraryId != null) libraries.Add(result.LibraryId.Value);
            results.Add(new ImportApplyBatchItemDto { RelativePath = path, Result = result });
        }

        // One scan per library once every book is in place, so a scan never sees half a batch
        foreach (var libraryId in libraries) await QueueScanAsync(libraryId);

        logger.LogInformation("[ImportApply] Batch of {Count}: {Done} filed, {Waiting} need confirming, {Failed} failed",
            results.Count, results.Count(r => r.Result.Success), results.Count(r => r.Result.NeedsConfirmation),
            results.Count(r => !r.Result.Success && !r.Result.NeedsConfirmation));

        return results;
    }

    private async Task<ImportApplyResultDto> ApplyOneAsync(ImportApplyRequestDto request, CancellationToken ct)
    {
        var settings = await importService.GetSettingsAsync(ct);
        if (settings.ImportFolder == null) return Fail("Set the Books folder first");

        ImportDraftDto draft;
        try
        {
            draft = await importService.GetDraftAsync(request.RelativePath, ct);
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            return Fail(ex.Message);
        }
        // A book that has come back can be filed again with the details on its record, as they are
        if (!draft.Saved && !draft.FromRecord) return Fail("Save the book's details first");
        if (draft.LibraryId == null) return Fail("Choose a library first");

        var source = Path.GetFullPath(Path.Join(settings.ImportFolder, draft.RelativePath));
        var library = await unitOfWork.OrganizerRepository.GetLibraryWithFoldersAsync(draft.LibraryId.Value, ct);
        var libraryFolder = library?.Folders.Select(f => f.Path).FirstOrDefault();
        if (library == null || libraryFolder == null) return Fail("The library has no folder");

        var kind = draft.Kind ?? ImportService.DefaultKind(library.Type, draft.Metadata);
        var preview = await importService.PreviewNameAsync(draft with { Kind = kind }, ct);
        if (preview.Error != null) return Fail(preview.Error);

        var canHoldMetadata = CanHoldMetadata(source);
        var warnings = await FindWarningsAsync(source, draft, library.Id, canHoldMetadata, ct);
        var needsConfirming = warnings.Where(w => w.NeedsConfirming).Select(w => w.Text).ToList();
        if (needsConfirming.Count > 0 && !request.Confirmed)
        {
            return new ImportApplyResultDto { NeedsConfirmation = true, Warnings = needsConfirming };
        }

        await OrganizerLock.Gate.WaitAsync(ct);
        libraryWatcher.StopWatching();
        string? converted = null;
        var original = source;
        try
        {
            // 0. A CBR, CB7 or CBT is repacked as a CBZ first, losslessly and checked page by page, so it can hold details
            if (ArchiveConverter.NeedsConversion(source))
            {
                converted = Path.Join(Path.GetDirectoryName(source)!, $".kavitamod-convert-{Guid.NewGuid():N}.cbz");
                var conversion = ArchiveConverter.ToCbz(source, converted);
                if (!conversion.Success)
                {
                    converted = null;
                    return Fail($"Could not repack it as CBZ: {conversion.Error}. Nothing was changed.");
                }
                source = converted;
                warnings.Add(new Warning(
                    $"Repacked from {Path.GetExtension(original).TrimStart('.').ToUpperInvariant()} as CBZ; all {conversion.Files} files checked identical",
                    false));
            }

            // 1. Details into the file, where the format allows; the writer checks the content is untouched
            var crc = FileFingerprint.HashWholeFile(source).Crc32;
            BookMetadataWriteResult? written = null;
            if (canHoldMetadata)
            {
                written = metadataWriter.Write(source, ForWriting(WithProviderIds(draft)));
                if (!written.Success) return Fail($"Could not write the details into the file: {written.Error}");
                crc = written.FileCrc32After!;
            }

            // 2. Its name, with the CRC32 of the finished file
            var (folder, name, _) = await importService.BuildTargetAsync(draft, library, kind, crc, Path.GetExtension(source), ct);
            var target = Path.GetFullPath(Path.Join(folder, name.Folder, name.FileName));
            if (File.Exists(target) || Directory.Exists(target))
            {
                return Fail($"Something already exists at {target}. " +
                            (written != null ? "The details were written into the file; it is still in Import." : "Nothing was changed."));
            }

            // 3. Into the library; a repacked archive's original is removed only once the CBZ is in place
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target, overwrite: false);
            if (converted != null)
            {
                converted = null;
                File.Delete(original);
            }

            // 4. The organizer's record of the book keeps every detail, including what the file cannot hold; then
            //    done with the draft and any folder in Import it leaves empty
            await SaveRecordAsync(draft with { Kind = kind }, library.Id, target, written?.ContentFingerprint, crc, ct);
            var saved = await unitOfWork.OrganizerRepository.GetImportDraftAsync(draft.RelativePath, ct);
            if (saved != null) unitOfWork.OrganizerRepository.RemoveImportDraft(saved);
            await unitOfWork.CommitAsync(ct);
            bookRecords?.Invalidate();
            RemoveEmptyFolders(Path.GetDirectoryName(original)!, settings.ImportFolder);

            logger.LogInformation("[ImportApply] {Source} -> {Target} (CRC32 {Crc}, metadata {Written})",
                original, target, crc, written != null ? "written" : "not writable");

            // 5. The caller has Kavita scan the library
            return new ImportApplyResultDto
            {
                Success = true,
                LibraryId = library.Id,
                TargetPath = Parser.NormalizePath(target),
                FileCrc32 = crc,
                MetadataWritten = written != null,
                PackagingFixed = written?.PackagingFixed ?? false,
                Warnings = warnings.Where(w => !w.NeedsConfirming).Select(w => w.Text).ToList(),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            logger.LogError(ex, "[ImportApply] Could not apply {Source}", source);
            return Fail($"Could not apply: {ex.Message}");
        }
        finally
        {
            // A repacked CBZ that was not filed is thrown away; the original was never touched
            if (converted != null && File.Exists(converted)) File.Delete(converted);
            await libraryWatcher.StartWatching();
            OrganizerLock.Gate.Release();
        }
    }

    private static ImportApplyResultDto Fail(string error) => new() { Success = false, Error = error };

    /// <summary>The draft's details with the ids of the provider matches it used among the book's identifiers</summary>
    private static BookMetadata WithProviderIds(ImportDraftDto draft)
    {
        // The ids the provider gave win (e.g. a series id); the matched entry's id only fills a gap
        var identifiers = new Dictionary<string, string>(draft.Metadata.Identifiers ?? new Dictionary<string, string>());
        foreach (var (source, id) in draft.ProviderIds) identifiers.TryAdd(source, id);

        // One casing rule for genres and tags, whether from a provider, the file or typed by hand
        return draft.Metadata with
        {
            Identifiers = identifiers.Count > 0 ? identifiers : null,
            Genres = MetadataText.FixCase(draft.Metadata.Genres),
            Tags = MetadataText.FixCase(draft.Metadata.Tags),
        };
    }

    /// <summary>
    /// Adds or replaces the organizer's record for the book now at <paramref name="target"/>. Provider ids from the
    /// draft become the book's identifiers.
    /// </summary>
    private async Task SaveRecordAsync(ImportDraftDto draft, int libraryId, string target, string? contentFingerprint,
        string crc, CancellationToken ct)
    {
        var details = WithProviderIds(draft);

        var path = Parser.NormalizePath(target);
        var now = DateTime.UtcNow;
        var record = await unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(path, ct);
        if (record == null)
        {
            record = new BookRecord { FilePath = path, DetailsJson = string.Empty, CreatedUtc = now };
            unitOfWork.OrganizerRepository.AddBookRecord(record);
        }

        record.LibraryId = libraryId;
        record.MangaFileId = null;
        record.Kind = draft.Kind is { } kind ? (int) kind : null;
        record.StartYear = draft.StartYear;
        record.Edition = draft.Edition;
        record.ContentFingerprint = contentFingerprint ?? FileFingerprint.Compute(target).ContentFingerprint;
        record.FileCrc32 = crc;
        record.DetailsJson = System.Text.Json.JsonSerializer.Serialize(details, BookRecordJson.Options);
        record.SourcesJson = draft.Sources.Count > 0
            ? System.Text.Json.JsonSerializer.Serialize(draft.Sources, BookRecordJson.Options)
            : null;
        record.UpdatedUtc = now;

        // Older records of the same book whose files are gone are replaced by this one
        if (record.ContentFingerprint != null)
        {
            foreach (var stale in await unitOfWork.OrganizerRepository.GetBookRecordsByFingerprintAsync(record.ContentFingerprint, ct))
            {
                if (!ReferenceEquals(stale, record) && stale.FilePath != path && !File.Exists(stale.FilePath))
                {
                    unitOfWork.OrganizerRepository.RemoveBookRecord(stale);
                }
            }
        }
    }

    private async Task QueueScanAsync(int libraryId)
    {
        try
        {
            await taskScheduler.EnqueueScanLibrary(libraryId);
        }
        catch (InvalidOperationException ex)
        {
            // No job storage (e.g. in tests); the next scheduled scan adds the book
            logger.LogWarning(ex, "[ImportApply] Could not queue a scan of library {LibraryId}", libraryId);
        }
    }

    /// <summary>
    /// EPUB, and comic archives that are really zips (CBZ), can hold metadata
    /// </summary>
    private static bool CanHoldMetadata(string path)
    {
        var format = Parser.ParseFormat(path);

        // A CBR, CB7 or CBT is repacked as CBZ on Apply, so it can hold them too
        return format is MangaFormat.Epub || format is MangaFormat.Archive && (FileFingerprint.IsZip(path) || ArchiveConverter.NeedsConversion(path));
    }

    private sealed record Warning(string Text, bool NeedsConfirming);

    private async Task<List<Warning>> FindWarningsAsync(string source, ImportDraftDto draft, int libraryId, bool canHoldMetadata,
        CancellationToken ct)
    {
        var warnings = new List<Warning>();

        var sums = FileFingerprint.Compute(source);
        if (sums.ContentFingerprint != null)
        {
            foreach (var (match, sha) in await unitOfWork.OrganizerRepository.GetFilesByFingerprintAsync(sums.ContentFingerprint, ct))
            {
                // Its library file is gone: the book left the library and is coming back, not a second copy
                if (match.FilePath == null || !File.Exists(match.FilePath))
                {
                    warnings.Add(new Warning($"Coming back to {match.LibraryName} ({match.SeriesName}); it used to be at {match.FilePath}", false));
                    continue;
                }

                var what = sha == sums.FileSha256 ? "This exact file" : "The same book (with different details)";
                warnings.Add(new Warning($"{what} is already in {match.LibraryName}: {match.SeriesName}", true));
            }
        }

        if (!string.IsNullOrWhiteSpace(draft.Metadata.Series))
        {
            var sameName = await unitOfWork.OrganizerRepository.GetSeriesByNormalizedNameAsync(draft.Metadata.Series.ToNormalized(), ct);
            foreach (var other in sameName.Where(s => s.LibraryId != libraryId))
            {
                warnings.Add(new Warning($"A series called {other.SeriesName} is already in another library, {other.LibraryName}", true));
            }
        }

        if (!canHoldMetadata)
        {
            warnings.Add(new Warning("This format cannot hold the details; only its name carries them for now", false));
        }

        return warnings;
    }

    /// <summary>
    /// The draft as the file should end up: a field the editor shows and left empty is removed from the file; the
    /// other fields (ids, original title, status, …) are written when known and otherwise left as the file has them
    /// </summary>
    private static BookMetadata ForWriting(BookMetadata m) => m with
    {
        Title = m.Title ?? string.Empty,
        Series = m.Series ?? string.Empty,
        Volume = m.Volume ?? string.Empty,
        Number = m.Number ?? string.Empty,
        Writers = m.Writers ?? [],
        Translators = m.Translators ?? [],
        Illustrators = m.Illustrators ?? [],
        Publisher = m.Publisher ?? string.Empty,
        Language = m.Language ?? string.Empty,
        ReleaseDate = m.ReleaseDate ?? string.Empty,
        Summary = m.Summary ?? string.Empty,
        Isbn = m.Isbn ?? string.Empty,
        Genres = MetadataText.FixCase(m.Genres) ?? [],
        Tags = MetadataText.FixCase(m.Tags) ?? [],
    };

    /// <summary>
    /// Removes folders inside Import left empty, never Import itself
    /// </summary>
    private static void RemoveEmptyFolders(string folder, string importFolder)
    {
        var root = Path.GetFullPath(importFolder).TrimEnd('/');
        var current = Path.GetFullPath(folder).TrimEnd('/');
        while (current.StartsWith(root + "/", StringComparison.Ordinal) && Directory.Exists(current) &&
               !Directory.EnumerateFileSystemEntries(current).Any())
        {
            Directory.Delete(current);
            current = Path.GetDirectoryName(current)!;
        }
    }
}
