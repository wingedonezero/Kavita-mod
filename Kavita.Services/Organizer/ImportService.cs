using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Organizer;
using Kavita.Common.Extensions;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Models.Parser;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: lists the Import folder and shows, for each file, what Kavita reads from it the same way a scan
/// would, its checksums, and what it matches in the libraries. Never changes a file.
/// </summary>
public class ImportService(
    ILogger<ImportService> logger,
    IUnitOfWork unitOfWork,
    IReadingItemService readingItemService)
    : IImportService
{
    public const string BooksFolderKey = "BooksFolder";
    public const string ImportFolderName = "Import";

    /// <summary>
    /// Checksums by path, reused while a file's size and modified time stay the same
    /// </summary>
    private static readonly ConcurrentDictionary<string, (long Size, DateTime Modified, FileChecksums Sums)> ChecksumCache = new();

    public async Task<OrganizerSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        var books = await unitOfWork.OrganizerRepository.GetSettingAsync(BooksFolderKey, ct);

        return new OrganizerSettingsDto
        {
            BooksFolder = books,
            ImportFolder = string.IsNullOrEmpty(books) ? null : Parser.NormalizePath(Path.Join(books, ImportFolderName)),
        };
    }

    public async Task<OrganizerSettingsDto> SetBooksFolderAsync(string booksFolder, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(booksFolder) || !Directory.Exists(booksFolder))
        {
            throw new ArgumentException($"The folder '{booksFolder}' does not exist");
        }

        var books = Parser.NormalizePath(Path.GetFullPath(booksFolder)).TrimEnd('/');
        Directory.CreateDirectory(Path.Join(books, ImportFolderName));

        await unitOfWork.OrganizerRepository.SetSettingAsync(BooksFolderKey, books, ct);
        await unitOfWork.CommitAsync(ct);
        logger.LogInformation("[ImportService] Books folder set to {Folder}", books);

        return await GetSettingsAsync(ct);
    }

    public async Task<ImportListingDto> ListImportAsync(CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        if (settings.ImportFolder == null)
        {
            return new ImportListingDto { Error = "Set the Books folder first" };
        }
        if (!Directory.Exists(settings.ImportFolder))
        {
            return new ImportListingDto
            {
                BooksFolder = settings.BooksFolder, ImportFolder = settings.ImportFolder,
                Error = $"The Import folder {settings.ImportFolder} does not exist",
            };
        }

        var items = new List<ImportItemDto>();
        foreach (var path in FindFiles(settings.ImportFolder))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                items.Add(await DescribeAsync(path, settings.ImportFolder, ct));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "[ImportService] Could not read {Path}", path);
                items.Add(new ImportItemDto
                {
                    RelativePath = Relative(path, settings.ImportFolder), FileName = Path.GetFileName(path),
                    Warnings = [$"Could not read the file: {ex.Message}"],
                });
            }
        }

        MarkDuplicatesWithinImport(items);

        return new ImportListingDto
        {
            BooksFolder = settings.BooksFolder,
            ImportFolder = settings.ImportFolder,
            Items = items.OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    /// <summary>
    /// Every file under the folder, skipping hidden files and folders and the organizer's own temporary files
    /// </summary>
    private static IEnumerable<string> FindFiles(string folder)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        return Directory.EnumerateFiles(folder, "*", options)
            .Where(p => !Relative(p, folder).Split('/').Any(part => part.StartsWith('.')));
    }

    private static string Relative(string path, string folder) =>
        Parser.NormalizePath(Path.GetRelativePath(folder, path));

    private async Task<ImportItemDto> DescribeAsync(string path, string importFolder, CancellationToken ct)
    {
        var info = new FileInfo(path);
        var extension = info.Extension.TrimStart('.').ToLowerInvariant();
        var format = Parser.ParseFormat(path);
        var canRead = format != MangaFormat.Unknown;
        var warnings = new List<string>();

        if (info.Length == 0) warnings.Add("The file is empty");
        if (!canRead) warnings.Add($"Kavita cannot open .{extension} files");

        ParserInfo? parsed = null;
        var pages = 0;
        if (canRead && info.Length > 0)
        {
            parsed = readingItemService.ParseFile(path, Path.GetDirectoryName(path)!, importFolder, GuessLibraryType(format, info.Name), true).Info;
            pages = readingItemService.GetNumberOfPages(path, format);
            if (pages == 0) warnings.Add("Kavita finds no pages in it");
        }

        var sums = info.Length > 0 ? Checksums(info) : null;
        if (sums?.Error != null) warnings.Add(sums.Error);
        if (format == MangaFormat.Epub && IsEncrypted(path)) warnings.Add("It is encrypted (DRM); Kavita may not be able to show its content");

        var comicInfo = parsed?.ComicInfo;
        var hasMetadata = comicInfo != null && (!string.IsNullOrWhiteSpace(comicInfo.Series) || !string.IsNullOrWhiteSpace(comicInfo.Title));
        if (canRead && format is MangaFormat.Epub or MangaFormat.Archive && !hasMetadata)
        {
            warnings.Add("It carries no metadata of its own; details come from its name until it is matched");
        }

        var matches = await FindMatchesAsync(sums, parsed?.Series, ct);

        return new ImportItemDto
        {
            RelativePath = Relative(path, importFolder),
            FileName = info.Name,
            Bytes = info.Length,
            Extension = extension,
            Format = format switch
            {
                MangaFormat.Epub => "epub",
                MangaFormat.Archive => "archive",
                MangaFormat.Pdf => "pdf",
                MangaFormat.Image => "image",
                _ => "unsupported",
            },
            KavitaCanRead = canRead,
            HasMetadata = hasMetadata,
            Pages = pages,
            Series = Blank(parsed?.Series),
            Title = Blank(comicInfo?.Title) ?? Blank(parsed?.Title),
            Volume = Number(parsed?.Volumes),
            Number = Number(parsed?.Chapters),
            IsSpecial = parsed?.IsSpecial ?? false,
            Writers = Blank(comicInfo?.Writer),
            Publisher = Blank(comicInfo?.Publisher),
            Year = comicInfo?.Year > 0 ? comicInfo.Year : null,
            Language = Blank(comicInfo?.LanguageISO),
            Isbn = Blank(comicInfo?.Isbn),
            FileCrc32 = sums?.FileCrc32,
            ContentFingerprint = sums?.ContentFingerprint,
            Matches = matches,
            Warnings = warnings,
        };
    }

    private async Task<IList<ImportLibraryMatchDto>> FindMatchesAsync(FileChecksums? sums, string? series, CancellationToken ct)
    {
        var matches = new List<ImportLibraryMatchDto>();
        if (sums?.ContentFingerprint != null)
        {
            foreach (var (match, sha) in await unitOfWork.OrganizerRepository.GetFilesByFingerprintAsync(sums.ContentFingerprint, ct))
            {
                matches.Add(sha == sums.FileSha256 ? match with { Kind = "identical-file" } : match);
            }
        }

        if (!string.IsNullOrWhiteSpace(series))
        {
            var seen = matches.Select(m => m.SeriesId).ToHashSet();
            matches.AddRange((await unitOfWork.OrganizerRepository.GetSeriesByNormalizedNameAsync(series.ToNormalized(), ct))
                .Where(m => !seen.Contains(m.SeriesId)));
        }

        return matches;
    }

    private static FileChecksums Checksums(FileInfo info)
    {
        var key = info.FullName;
        if (ChecksumCache.TryGetValue(key, out var cached) && cached.Size == info.Length && cached.Modified == info.LastWriteTimeUtc)
        {
            return cached.Sums;
        }

        var sums = FileFingerprint.Compute(info.FullName);
        ChecksumCache[key] = (info.Length, info.LastWriteTimeUtc, sums);

        return sums;
    }

    private static void MarkDuplicatesWithinImport(List<ImportItemDto> items)
    {
        foreach (var group in items.Where(i => i.ContentFingerprint != null).GroupBy(i => i.ContentFingerprint).Where(g => g.Count() > 1))
        {
            foreach (var item in group)
            {
                var others = string.Join(", ", group.Where(o => o != item).Select(o => o.RelativePath));
                item.Warnings.Add($"Same content as {others} in Import");
            }
        }
    }

    private static bool IsEncrypted(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return archive.GetEntry("META-INF/encryption.xml") != null || archive.GetEntry("META-INF/license.lcpl") != null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// The library type used to read a file in Import, before its library is chosen. Only affects how its name is
    /// read when it carries no metadata.
    /// </summary>
    private static LibraryType GuessLibraryType(MangaFormat format, string fileName) => format switch
    {
        MangaFormat.Epub or MangaFormat.Pdf => LibraryType.Book,
        MangaFormat.Image => LibraryType.Image,
        _ => fileName.Contains('#') ? LibraryType.ComicVine : LibraryType.Manga,
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Kavita's "no number" and "special" markers become null
    /// </summary>
    private static string? Number(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == Parser.LooseLeafVolume || value == Parser.DefaultChapter ||
            value == Parser.SpecialVolume)
        {
            return null;
        }

        // "2.0" reads better as "2"; half numbers and ranges stay as they are
        return decimal.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var number) &&
               number == decimal.Truncate(number)
            ? decimal.Truncate(number).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : value;
    }
}
