using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Metadata;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: the steps shared by filing a book from Import and editing a book already in a library: what is written
/// into the file, and the organizer's record of it
/// </summary>
public static class BookFiling
{
    /// <summary>The draft's details with the ids of the provider matches it used among the book's identifiers</summary>
    public static BookMetadata WithProviderIds(ImportDraftDto draft)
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
    public static async Task SaveRecordAsync(IUnitOfWork unitOfWork, ImportDraftDto draft, int libraryId, string target, string? contentFingerprint,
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
        TakeSnapshot(record, target, crc);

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

    /// <summary>
    /// Reads what the file holds now and keeps it with the record, so the editor can show it without reading the
    /// file each time. Done when the file is written, and again whenever its CRC32 has changed since.
    /// </summary>
    public static void TakeSnapshot(BookRecord record, string path, string crc)
    {
        var details = Kavita.Services.Organizer.Metadata.BookMetadataReader.Read(path);
        record.FileFormat = details.Format;
        record.FileDetailsJson = details.Current == null ? null : System.Text.Json.JsonSerializer.Serialize(details.Current, BookRecordJson.Options);
        record.FileDetailsCrc32 = crc;
    }

    /// <summary>The stored snapshot, with the fields its format can hold</summary>
    public static FileDetailsDto? Snapshot(BookRecord record)
    {
        if (record.FileFormat == null) return null;

        var holds = Kavita.Services.Organizer.Metadata.BookMetadataReader.Holds;
        return new FileDetailsDto
        {
            Format = record.FileFormat,
            Current = record.FileDetailsJson == null ? null
                : System.Text.Json.JsonSerializer.Deserialize<BookMetadata>(record.FileDetailsJson, BookRecordJson.Options),
            Holds = holds.TryGetValue(record.FileFormat, out var fields) ? fields : [],
        };
    }

    /// <summary>
    /// Why an ISBN will be kept in the record but not written into this file, or null when it will be written: an
    /// EPUB takes only a 10- or 13-digit ISBN; ComicInfo takes any trade number, but not text with no digits
    /// </summary>
    public static string? IsbnNotWritten(string path, string? isbn)
    {
        if (string.IsNullOrWhiteSpace(isbn)) return null;

        var normalized = new string(isbn.Where(ch => char.IsDigit(ch) || ch is 'X' or 'x').ToArray()).ToUpperInvariant();
        var isEpub = Parser.ParseFormat(path) == MangaFormat.Epub;
        var fits = isEpub
            ? normalized.Length is 10 or 13
            : normalized.Length > 0 && (!normalized.Contains('X') || normalized.Length == 10);

        return fits ? null : isEpub
            ? $"The ISBN '{isbn.Trim()}' is not 10 or 13 digits, so it is kept in the organizer's record but not written into the file"
            : $"The barcode '{isbn.Trim()}' is not a number, so it is kept in the organizer's record but not written into the file";
    }

    /// <summary>
    /// EPUB, and comic archives that are really zips (CBZ), can hold metadata
    /// </summary>
    public static bool CanHoldMetadata(string path)
    {
        var format = Parser.ParseFormat(path);

        // A CBR, CB7 or CBT is repacked as CBZ on Apply, so it can hold them too
        return format is MangaFormat.Epub || format is MangaFormat.Archive && (FileFingerprint.IsZip(path) || ArchiveConverter.NeedsConversion(path));
    }

    /// <summary>
    /// The draft as the file should end up: a field the editor shows and left empty is removed from the file; the
    /// other fields (ids, original title, status, …) are written when known and otherwise left as the file has them
    /// </summary>
    public static BookMetadata ForWriting(BookMetadata m) => m with
    {
        Title = m.Title ?? string.Empty,
        TitleSort = Blank(m.TitleSort) ?? SortNames.For(m.Title, m.Language) ?? string.Empty,
        Series = m.Series ?? string.Empty,
        SeriesSort = Blank(m.SeriesSort) ?? SortNames.For(m.Series, m.Language) ?? string.Empty,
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

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
