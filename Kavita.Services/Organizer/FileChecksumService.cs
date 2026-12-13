using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Organizer;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: keeps each file's checksums and content fingerprint up to date, and records every change in the
/// file's checksum history. It only reads files.
/// </summary>
public class FileChecksumService(
    ILogger<FileChecksumService> logger,
    IUnitOfWork unitOfWork,
    IMediaErrorService mediaErrorService)
    : IFileChecksumService
{
    public const string ReasonFirstSeen = "first-seen";
    public const string ReasonChanged = "changed";

    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60 * 60)]
    [AutomaticRetry(Attempts = 2, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task ScanLibrary(int libraryId, bool forceUpdate = false, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await LinkBookRecordsAsync(ct);
        var seriesIds = await unitOfWork.FileChecksumRepository.GetSeriesIdsForLibraryAsync(libraryId, ct);
        var updated = 0;

        foreach (var seriesId in seriesIds)
        {
            ct.ThrowIfCancellationRequested();
            updated += await ProcessSeries(seriesId, forceUpdate, ct);
        }

        logger.LogInformation("[FileChecksumService] Checksummed {Count} files in library {LibraryId} in {Elapsed} ms",
            updated, libraryId, sw.ElapsedMilliseconds);
    }

    [AutomaticRetry(Attempts = 2, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task ScanSeries(int libraryId, int seriesId, bool forceUpdate = false, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await LinkBookRecordsAsync(ct);
        var updated = await ProcessSeries(seriesId, forceUpdate, ct);

        logger.LogInformation("[FileChecksumService] Checksummed {Count} files in series {SeriesId} in {Elapsed} ms",
            updated, seriesId, sw.ElapsedMilliseconds);
    }

    /// <summary>
    /// Kavita-mod: links the organizer's book records to the file rows a scan has just made for them
    /// </summary>
    private async Task LinkBookRecordsAsync(CancellationToken ct)
    {
        var linked = await unitOfWork.OrganizerRepository.LinkBookRecordsToFilesAsync(ct);
        if (linked > 0) logger.LogInformation("[FileChecksumService] Linked {Count} book records to their files", linked);
    }

    /// <returns>How many files were checksummed</returns>
    private async Task<int> ProcessSeries(int seriesId, bool forceUpdate, CancellationToken ct)
    {
        var files = await unitOfWork.FileChecksumRepository.GetFilesForSeriesAsync(seriesId, ct);
        var updated = 0;

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!NeedsChecksum(file, forceUpdate)) continue;

            try
            {
                await UpdateChecksums(file, ct);
                updated++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "[FileChecksumService] Could not read {FilePath}", file.FilePath);
                await mediaErrorService.ReportMediaIssueAsync(file.FilePath, MediaErrorProducer.Organizer,
                    "Could not read the file to checksum it", ex, ct);
            }
        }

        if (unitOfWork.HasChanges())
        {
            await unitOfWork.CommitAsync(ct);
        }

        return updated;
    }

    private static bool NeedsChecksum(MangaFile file, bool forceUpdate)
    {
        if (!File.Exists(file.FilePath)) return false;
        if (forceUpdate || file.ChecksumsUpdatedUtc == null || file.FileSha256 == null) return true;

        return File.GetLastWriteTimeUtc(file.FilePath) > file.ChecksumsUpdatedUtc.Value;
    }

    private async Task UpdateChecksums(MangaFile file, CancellationToken ct)
    {
        var result = FileFingerprint.Compute(file.FilePath);

        if (result.Error != null)
        {
            logger.LogWarning("[FileChecksumService] No content fingerprint for {FilePath}: {Error}", file.FilePath, result.Error);
            await mediaErrorService.ReportMediaIssueAsync(file.FilePath, MediaErrorProducer.Organizer,
                "Could not work out the content fingerprint", result.Error, ct);
        }

        var isFirst = file.FileSha256 == null;
        var hasChanged = !isFirst &&
                         (file.FileSha256 != result.FileSha256 ||
                          file.FileCrc32 != result.FileCrc32 ||
                          file.ContentFingerprint != result.ContentFingerprint);

        if (isFirst || hasChanged)
        {
            unitOfWork.FileChecksumRepository.AddHistory(new MangaFileChecksum
            {
                MangaFileId = file.Id,
                ContentFingerprint = result.ContentFingerprint,
                FileCrc32 = result.FileCrc32,
                FileSha256 = result.FileSha256,
                Bytes = result.Bytes,
                RecordedUtc = DateTime.UtcNow,
                Reason = isFirst ? ReasonFirstSeen : ReasonChanged,
            });
        }

        if (hasChanged)
        {
            logger.LogInformation("[FileChecksumService] Checksums changed for {FilePath}: CRC32 {OldCrc} -> {NewCrc}, content {ContentState}",
                file.FilePath, file.FileCrc32, result.FileCrc32,
                file.ContentFingerprint == result.ContentFingerprint ? "unchanged" : "changed");
        }

        file.FileCrc32 = result.FileCrc32;
        file.FileSha256 = result.FileSha256;
        file.ContentFingerprint = result.ContentFingerprint;
        file.ChecksumsUpdatedUtc = DateTime.UtcNow;
    }
}
