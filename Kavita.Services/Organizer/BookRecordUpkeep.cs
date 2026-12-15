using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services.Organizer;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <inheritdoc cref="IBookRecordUpkeep"/>
public class BookRecordUpkeep(ILogger<BookRecordUpkeep> logger, IUnitOfWork unitOfWork, IBookRecordIndex records,
    TimeProvider? time = null) : IBookRecordUpkeep
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    public async Task<int> RemoveLongGoneAsync(CancellationToken ct = default)
    {
        var repository = unitOfWork.OrganizerRepository;
        var now = (time ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var folders = (await repository.GetLibraryFolderPathsAsync(ct)).Select(Parser.NormalizePath)
            .Select(f => (Path: f.TrimEnd('/') + "/", Reachable: HoldsAnything(f))).ToList();

        var removed = 0;
        foreach (var record in await repository.GetAllBookRecordsAsync(ct))
        {
            if (File.Exists(record.FilePath))
            {
                record.MissingSinceUtc = null;
                continue;
            }

            // A library folder that is absent or empty is more likely a drive that is not connected than every book deleted
            if (folders.Any(f => !f.Reachable && record.FilePath.StartsWith(f.Path, StringComparison.Ordinal))) continue;

            record.MissingSinceUtc ??= now;
            if (now - record.MissingSinceUtc < KeepFor) continue;

            // The same book may be in a library under another name, moved or renamed outside Kavita
            if (record.ContentFingerprint != null &&
                (await repository.GetFilesByFingerprintAsync(record.ContentFingerprint, ct)).Any(f => File.Exists(f.Match.FilePath))) continue;

            logger.LogInformation("[BookRecords] Removing the record of {Path}, gone since {Since}", record.FilePath, record.MissingSinceUtc);
            repository.RemoveBookRecord(record);
            removed++;
        }

        if (unitOfWork.HasChanges()) await unitOfWork.CommitAsync(ct);
        if (removed > 0) records.Invalidate();

        await repository.DeleteLogBeforeAsync(now.AddYears(-1), ct);

        return removed;
    }

    private bool HoldsAnything(string folder)
    {
        try
        {
            return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "[BookRecords] {Folder} could not be read; records of its books are left as they are", folder);
            return false;
        }
    }
}
