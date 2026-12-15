using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Organizer;
using Kavita.Common.Extensions;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Metadata;
using Kavita.Services.Organizer.Naming;
using Kavita.Models.Parser;
using Kavita.Services.Extensions;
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
    IReadingItemService readingItemService,
    IBookNamer bookNamer,
    SeriesFolderNamer? seriesFolders = null)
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
        var drafts = (await unitOfWork.OrganizerRepository.GetImportDraftPathsAsync(ct)).ToHashSet();
        foreach (var path in FindFiles(settings.ImportFolder))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var item = await DescribeAsync(path, settings.ImportFolder, ct);
                items.Add(drafts.Contains(item.RelativePath) ? await WithDraftAsync(item, ct) : item);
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

    private static readonly JsonSerializerOptions DraftJson = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Shows the details entered for a file instead of what the file itself says
    /// </summary>
    private async Task<ImportItemDto> WithDraftAsync(ImportItemDto item, CancellationToken ct)
    {
        var saved = await unitOfWork.OrganizerRepository.GetImportDraftAsync(item.RelativePath, ct);
        var draft = saved == null ? null : JsonSerializer.Deserialize<ImportDraftDto>(saved.DraftJson, DraftJson);
        if (draft == null) return item with { HasDraft = true };

        var m = draft.Metadata;
        var date = m.ReleaseDate?.Trim();

        return item with
        {
            HasDraft = true,
            Series = m.Series,
            Title = m.Title,
            Volume = m.Volume,
            Number = m.Number,
            Writers = m.Writers == null ? null : string.Join(", ", m.Writers),
            Publisher = m.Publisher,
            Year = date != null && date.Length >= 4 && int.TryParse(date[..4], out var year) ? year : null,
            Language = m.Language,
            Isbn = m.Isbn,
        };
    }

    public async Task<ImportDraftDto> GetDraftAsync(string relativePath, CancellationToken ct = default)
    {
        var (importFolder, path) = await ResolveImportFileAsync(relativePath, ct);
        var draft = await DraftWithoutFileAsync(path, importFolder, ct);

        return draft with { File = ImportFileDetails(path) };
    }

    /// <summary>
    /// What an Import file holds, and what it will be able to hold once filed: a CBR, CB7 or CBT is repacked as CBZ
    /// </summary>
    internal static FileDetailsDto ImportFileDetails(string path)
    {
        var details = Metadata.BookMetadataReader.Read(path);
        return ArchiveConverter.NeedsConversion(path)
            ? details with { Holds = Metadata.BookMetadataReader.Holds[Metadata.BookMetadataReader.ComicInfo] }
            : details;
    }

    private async Task<ImportDraftDto> DraftWithoutFileAsync(string path, string importFolder, CancellationToken ct)
    {
        var saved = await unitOfWork.OrganizerRepository.GetImportDraftAsync(Relative(path, importFolder), ct);
        if (saved != null)
        {
            var savedDraft = JsonSerializer.Deserialize<ImportDraftDto>(saved.DraftJson, DraftJson);
            if (savedDraft != null) return savedDraft with { RelativePath = saved.RelativePath, Saved = true };
        }

        // A book that has come back starts from what the organizer knew about it
        var fingerprint = Checksums(new FileInfo(path)).ContentFingerprint;
        var record = await ReturningRecordAsync(fingerprint, ct);
        if (record != null) return DraftFromRecord(record, Relative(path, importFolder));

        var draft = await DraftFromFileAsync(path, importFolder, ct);
        var formerly = (await FindMatchesAsync(new FileChecksums(string.Empty, string.Empty, fingerprint, 0, null), null, ct))
            .FirstOrDefault(m => m.FileMissing);

        // Known only to the library: keep its library and series name, the rest comes from the file
        return formerly == null
            ? draft
            : draft with { LibraryId = formerly.LibraryId, Metadata = draft.Metadata with { Series = formerly.SeriesName } };
    }

    /// <summary>
    /// The organizer's record of this book, when the book has left its library (its recorded file is gone)
    /// </summary>
    private async Task<BookRecord?> ReturningRecordAsync(string? fingerprint, CancellationToken ct)
    {
        if (fingerprint == null) return null;

        var records = await unitOfWork.OrganizerRepository.GetBookRecordsByFingerprintAsync(fingerprint, ct);
        if (records.Any(r => File.Exists(r.FilePath))) return null; // still in a library: a second copy, not a return

        return records.OrderByDescending(r => r.UpdatedUtc).FirstOrDefault();
    }

    internal static ImportDraftDto DraftFromRecord(BookRecord record, string relativePath)
    {
        var details = JsonSerializer.Deserialize<BookMetadata>(record.DetailsJson, BookRecordJson.Options) ?? new BookMetadata();
        var sources = record.SourcesJson == null
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, string>>(record.SourcesJson, BookRecordJson.Options) ?? [];

        return new ImportDraftDto
        {
            RelativePath = relativePath,
            Metadata = details,
            LibraryId = record.LibraryId,
            Kind = record.Kind is { } kind ? (BookKind) kind : null,
            StartYear = record.StartYear,
            Edition = record.Edition,
            ProviderIds = details.Identifiers == null ? [] : new Dictionary<string, string>(details.Identifiers),
            Sources = sources,
            Saved = false,
            FromRecord = true,
        };
    }

    /// <summary>
    /// What the organizer or the library knows about a book with this fingerprint, if anything
    /// </summary>
    private async Task<KnownBookDto?> RecogniseAsync(string? fingerprint, IList<ImportLibraryMatchDto> matches, CancellationToken ct)
    {
        if (fingerprint == null) return null;

        var records = await unitOfWork.OrganizerRepository.GetBookRecordsByFingerprintAsync(fingerprint, ct);
        var record = records.OrderByDescending(r => File.Exists(r.FilePath)).ThenByDescending(r => r.UpdatedUtc).FirstOrDefault();
        if (record != null)
        {
            var details = JsonSerializer.Deserialize<BookMetadata>(record.DetailsJson, BookRecordJson.Options) ?? new BookMetadata();
            var library = record.LibraryId == null ? null : await unitOfWork.OrganizerRepository.GetLibraryWithFoldersAsync(record.LibraryId.Value, ct);
            return new KnownBookDto
            {
                Source = "record", Series = details.Series, Volume = details.Volume, Number = details.Number,
                LibraryId = record.LibraryId, LibraryName = library?.Name, FormerPath = record.FilePath,
                StillInLibrary = File.Exists(record.FilePath),
            };
        }

        var match = matches.Where(m => m.Kind is "identical-file" or "same-content").OrderBy(m => m.FileMissing).FirstOrDefault();
        return match == null
            ? null
            : new KnownBookDto
            {
                Source = "library", Series = match.SeriesName, LibraryId = match.LibraryId, LibraryName = match.LibraryName,
                FormerPath = match.FilePath, StillInLibrary = !match.FileMissing,
            };
    }

    public async Task<ImportDraftDto> SaveDraftAsync(ImportDraftDto draft, CancellationToken ct = default)
    {
        var (importFolder, path) = await ResolveImportFileAsync(draft.RelativePath, ct);
        var relativePath = Relative(path, importFolder);
        var toSave = draft with { RelativePath = relativePath, Saved = true, File = null };
        var json = JsonSerializer.Serialize(toSave, DraftJson);
        var fingerprint = Checksums(new FileInfo(path)).ContentFingerprint;

        var existing = await unitOfWork.OrganizerRepository.GetImportDraftAsync(relativePath, ct);
        if (existing == null)
        {
            unitOfWork.OrganizerRepository.AddImportDraft(new ImportDraft
            {
                RelativePath = relativePath, DraftJson = json, ContentFingerprint = fingerprint, UpdatedUtc = DateTime.UtcNow,
            });
        }
        else
        {
            existing.DraftJson = json;
            existing.ContentFingerprint = fingerprint;
            existing.UpdatedUtc = DateTime.UtcNow;
        }
        await unitOfWork.CommitAsync(ct);

        return toSave;
    }

    public async Task<ImportNamePreviewDto> PreviewNameAsync(ImportDraftDto draft, CancellationToken ct = default) =>
        await NamePreviewAsync(draft, ct) with
        {
            SeriesSort = SortNames.For(draft.Metadata.Series, draft.Metadata.Language),
            TitleSort = SortNames.For(draft.Metadata.Title, draft.Metadata.Language),
        };

    private async Task<ImportNamePreviewDto> NamePreviewAsync(ImportDraftDto draft, CancellationToken ct)
    {
        var (_, path) = await ResolveImportFileAsync(draft.RelativePath, ct);
        if (draft.LibraryId == null) return new ImportNamePreviewDto { Error = "Choose a library" };

        var library = await unitOfWork.OrganizerRepository.GetLibraryWithFoldersAsync(draft.LibraryId.Value, ct);
        var libraryFolder = library?.Folders.Select(f => f.Path).FirstOrDefault();
        if (library == null || libraryFolder == null) return new ImportNamePreviewDto { Error = "The library has no folder" };

        try
        {
            var kind = draft.Kind ?? DefaultKind(library.Type, draft.Metadata);
            // A CBR, CB7 or CBT is repacked as CBZ on Apply
            var extension = ArchiveConverter.NeedsConversion(path) ? ".cbz" : Path.GetExtension(path);
            if (!CanRead(library, extension))
            {
                return new ImportNamePreviewDto
                {
                    LibraryFolder = Parser.NormalizePath(libraryFolder),
                    Error = $"{library.Name} is not set to read {extension.TrimStart('.').ToUpperInvariant()} files, so the book would not show up there",
                };
            }
            var (folder, name, existing) = await BuildTargetAsync(draft, library, kind, "CRC32", extension, ct);
            if (existing && seriesFolders != null &&
                await seriesFolders.PreviewAsync(Path.Join(folder, name.Folder), null, draft.StartYear, ct) is { } renamed)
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
            return new ImportNamePreviewDto { LibraryFolder = Parser.NormalizePath(libraryFolder), Error = ex.Message };
        }
    }

    public async Task<(string LibraryFolder, BookName Name, bool ExistingSeriesFolder)> BuildTargetAsync(
        ImportDraftDto draft, Library library, BookKind kind, string crc32, string extension, CancellationToken ct = default)
    {
        var libraryFolder = library.Folders.Select(f => f.Path).FirstOrDefault()
                            ?? throw new ArgumentException("The library has no folder");
        var m = draft.Metadata;
        var name = bookNamer.Build(NamingService.InputFor(m, kind, draft.StartYear, draft.Edition, crc32, extension),
            await NamingService.LoadAsync(unitOfWork, ct));

        // A series already in this library keeps its folder; only a new series gets a folder from the pattern
        if (kind != BookKind.Single && string.IsNullOrWhiteSpace(draft.Edition) && !string.IsNullOrWhiteSpace(m.Series))
        {
            var existing = await unitOfWork.OrganizerRepository.GetSeriesFolderAsync(library.Id, m.Series.ToNormalized(), ct)
                           ?? await FolderFromRecordsAsync(library.Id, m.Series.ToNormalized(), draft.StartYear, ct);
            var root = Parser.NormalizePath(Path.GetFullPath(libraryFolder)).TrimEnd('/') + "/";
            if (existing != null && Directory.Exists(existing))
            {
                var full = Parser.NormalizePath(Path.GetFullPath(existing)).TrimEnd('/');
                if (full.StartsWith(root, StringComparison.Ordinal))
                {
                    return (libraryFolder, name with { Folder = full[root.Length..] }, true);
                }
            }
        }

        return (libraryFolder, name, false);
    }

    /// <summary>Whether a scan of the library takes in files of this kind</summary>
    internal static bool CanRead(Library library, string extension) => library.LibraryFileTypes.Count == 0 || library.LibraryFileTypes
        .Any(t => System.Text.RegularExpressions.Regex.IsMatch(extension, t.FileTypeGroup.GetRegex(),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)));

    /// <summary>
    /// The folder of a series Kavita does not know by this name: a comic series, which Kavita calls "Batman (2016)", or
    /// one filed since the last scan. Series with the same name but another start year are other series.
    /// </summary>
    private async Task<string?> FolderFromRecordsAsync(int libraryId, string normalizedSeries, string? startYear, CancellationToken ct)
    {
        var year = startYear?.Trim();
        var folders = (await unitOfWork.OrganizerRepository.GetBookRecordsForLibraryAsync(libraryId, ct))
            .Where(r => string.IsNullOrWhiteSpace(r.Edition) && r.Kind != (int) BookKind.Single &&
                        (string.IsNullOrEmpty(year) || string.IsNullOrWhiteSpace(r.StartYear) || r.StartYear.Trim() == year) &&
                        BookRecordJson.SeriesOf(r.DetailsJson)?.ToNormalized() == normalizedSeries && File.Exists(r.FilePath))
            .Select(r => Path.GetDirectoryName(r.FilePath)!).Distinct().ToList();

        // More than one: which is meant cannot be told, so the naming pattern decides
        return folders.Count == 1 ? folders[0] : null;
    }

    /// <summary>
    /// The kind of book a library holds by default; volume and number decide between volumes and chapters
    /// </summary>
    public static BookKind DefaultKind(LibraryType type, BookMetadata metadata) => type switch
    {
        LibraryType.Comic or LibraryType.ComicVine => BookKind.Issue,
        LibraryType.Image => BookKind.Single,
        LibraryType.Book => string.IsNullOrWhiteSpace(metadata.Series) ? BookKind.Single : BookKind.SeriesBook,
        _ => string.IsNullOrWhiteSpace(metadata.Volume) && !string.IsNullOrWhiteSpace(metadata.Number)
            ? BookKind.Chapter
            : string.IsNullOrWhiteSpace(metadata.Series) ? BookKind.Single : BookKind.Volume,
    };

    public async Task<ImportDraftDto> DraftFromFileAsync(string path, string importFolder, CancellationToken ct = default)
    {
        var item = await DescribeAsync(path, importFolder, ct);
        var format = Parser.ParseFormat(path);
        var comicInfo = format == MangaFormat.Unknown || item.Bytes == 0
            ? null
            : readingItemService.ParseFile(path, Path.GetDirectoryName(path)!, importFolder, GuessLibraryType(format, item.FileName), true).Info?.ComicInfo;

        static IList<string>? Split(string? value) => string.IsNullOrWhiteSpace(value)
            ? null
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // What Kavita makes of the file (from its name when it says nothing)
        var parsed = new BookMetadata
        {
            Title = item.Title,
            Series = item.Series,
            Volume = item.Volume,
            Number = item.Number,
            Writers = Split(item.Writers),
            Translators = Split(Blank(comicInfo?.Translator)),
            Publisher = item.Publisher,
            Language = item.Language,
            ReleaseDate = item.Year?.ToString(),
            Summary = Blank(comicInfo?.Summary),
            Isbn = item.Isbn,
            Genres = Split(Blank(comicInfo?.Genre)),
        };

        return new ImportDraftDto
        {
            RelativePath = item.RelativePath,
            Metadata = FullDetails(path, parsed),
            Saved = false,
        };
    }

    /// <summary>
    /// Everything the file itself holds, read in full, with Kavita's own reading (e.g. from the file name) only filling
    /// gaps. A field the editor shows empty is removed from the file on save, so the draft must start from all of it:
    /// a CBZ's pencillers, tags and full date, an EPUB's illustrators, and so on.
    /// </summary>
    internal static BookMetadata FullDetails(string path, BookMetadata parsed)
    {
        var read = Metadata.BookMetadataReader.Read(path);
        var inFile = read.Current;
        if (inFile == null) return parsed;

        // Each value once in the editor: ComicInfo has one artist list (read as pencillers), EPUB one subject list
        // (read as genres); the writers put them back the same way
        inFile = read.Format switch
        {
            Metadata.BookMetadataReader.ComicInfo => inFile with { Illustrators = null },
            Metadata.BookMetadataReader.Epub2 or Metadata.BookMetadataReader.Epub3 => inFile with { Tags = null },
            _ => inFile,
        };

        // The file's own lists win (Kavita reads every EPUB 2 creator as a writer, translators included); Kavita's
        // reading fills only what the file leaves empty
        var gaps = parsed with
        {
            Writers = inFile.Writers is { Count: > 0 } ? null : parsed.Writers,
            Translators = inFile.Translators is { Count: > 0 } ? null : parsed.Translators,
            Genres = inFile.Genres is { Count: > 0 } ? null : parsed.Genres,
        };

        return RecordMerge.Merge(inFile, gaps, replace: false).Merged;
    }

    /// <summary>
    /// The Import folder and the full path of a file in it, refusing anything outside Import
    /// </summary>
    private async Task<(string ImportFolder, string Path)> ResolveImportFileAsync(string relativePath, CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        if (settings.ImportFolder == null) throw new ArgumentException("Set the Books folder first");

        var full = Path.GetFullPath(Path.Join(settings.ImportFolder, relativePath ?? string.Empty));
        var root = Path.GetFullPath(settings.ImportFolder).TrimEnd('/') + "/";
        if (!full.StartsWith(root, StringComparison.Ordinal)) throw new ArgumentException("The path is outside the Import folder");
        if (!File.Exists(full)) throw new FileNotFoundException("No such file in Import", relativePath);

        return (settings.ImportFolder, full);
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
        var known = await RecogniseAsync(sums?.ContentFingerprint, matches, ct);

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
            NameSeries = canRead ? Blank(Parser.ParseSeries(info.Name, LibraryType.Manga)) : null,
            NameVolume = canRead ? Number(Parser.ParseVolume(info.Name, LibraryType.Manga)) : null,
            FileCrc32 = sums?.FileCrc32,
            ContentFingerprint = sums?.ContentFingerprint,
            Matches = matches,
            Known = known,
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
                // A library file that is no longer on disk means the book left and has come back, not a second copy
                var found = sha == sums.FileSha256 ? match with { Kind = "identical-file" } : match;
                matches.Add(found with { FileMissing = found.FilePath == null || !File.Exists(found.FilePath) });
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
