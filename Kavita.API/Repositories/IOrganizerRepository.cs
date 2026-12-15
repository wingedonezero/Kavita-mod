using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;

namespace Kavita.API.Repositories;

/// <summary>
/// Kavita-mod: loads what the organizer needs to rename and move books, tracked so it can be updated
/// </summary>
public interface IOrganizerRepository
{
    /// <summary>
    /// A series with its library folders and every volume, chapter and file
    /// </summary>
    Task<Series?> GetSeriesWithFilesAsync(int seriesId, CancellationToken ct = default);
    /// <summary>
    /// The id of the series a file belongs to
    /// </summary>
    Task<int?> GetSeriesIdForFileAsync(int fileId, CancellationToken ct = default);

    Task<string?> GetSettingAsync(string key, CancellationToken ct = default);
    /// <summary>
    /// Adds or changes a setting; saved on the next commit
    /// </summary>
    Task SetSettingAsync(string key, string? value, CancellationToken ct = default);

    /// <summary>
    /// Library files whose content fingerprint matches, with their series and library
    /// </summary>
    Task<IList<(ImportLibraryMatchDto Match, string? FileSha256)>> GetFilesByFingerprintAsync(string contentFingerprint, CancellationToken ct = default);

    /// <summary>
    /// Series whose name, localized name or original name normalises to the given value
    /// </summary>
    Task<IList<ImportLibraryMatchDto>> GetSeriesByNormalizedNameAsync(string normalizedName, CancellationToken ct = default);

    Task<ImportDraft?> GetImportDraftAsync(string relativePath, CancellationToken ct = default);
    Task<IList<string>> GetImportDraftPathsAsync(CancellationToken ct = default);
    void AddImportDraft(ImportDraft draft);
    void RemoveImportDraft(ImportDraft draft);

    /// <summary>The organizer's record of the book at this path (normalised), if there is one</summary>
    Task<BookRecord?> GetBookRecordByPathAsync(string filePath, CancellationToken ct = default);
    /// <summary>Records whose book had this content fingerprint</summary>
    Task<IList<BookRecord>> GetBookRecordsByFingerprintAsync(string contentFingerprint, CancellationToken ct = default);
    /// <summary>Every record's path and details, for the scanner's lookup</summary>
    Task<IList<(string FilePath, string DetailsJson)>> GetAllBookRecordDetailsAsync(CancellationToken ct = default);
    /// <summary>Every record, to be changed</summary>
    Task<IList<BookRecord>> GetAllBookRecordsAsync(CancellationToken ct = default);
    /// <summary>The folders of every library</summary>
    Task<IList<string>> GetLibraryFolderPathsAsync(CancellationToken ct = default);
    void AddBookRecord(BookRecord record);

    /// <summary>Forgets every change not yet saved, so a failed save is not tried again by the next one</summary>
    void DiscardUnsavedChanges();

    /// <summary>
    /// The series in this library (other than <paramref name="excludeSeriesId"/>) that Kavita's scanner would take a
    /// series with this name or localized name to be, with its volumes and chapters
    /// </summary>
    Task<Series?> FindSeriesByAnyNameAsync(int libraryId, MangaFormat format, string name, string? localizedName,
        int excludeSeriesId, CancellationToken ct = default);

    /// <summary>
    /// Points everything that belongs to a chapter (reading progress, bookmarks, reading-list entries, annotations,
    /// ratings, reading-session history) at the series and volume the chapter has moved to
    /// </summary>
    Task MoveChapterReferencesAsync(int chapterId, int seriesId, int volumeId, CancellationToken ct = default);

    /// <summary>
    /// Before a series emptied by a merge is removed: its readers' ratings, want-to-read marks and on-deck removals,
    /// its collections and its related-series links go to the series it was merged into (where that series has none
    /// of its own for the same reader or link)
    /// </summary>
    Task HandOverSeriesAsync(int fromSeriesId, int toSeriesId, CancellationToken ct = default);

    /// <summary>
    /// Deletes an emptied volume or series in the database itself, after its chapters and everything attached to them
    /// have moved; copies loaded in memory (which may still point at it) are dropped rather than deleted with it
    /// </summary>
    Task DeleteEmptiedAsync(Volume? volume, Series? series, CancellationToken ct = default);
    void RemoveBookRecord(BookRecord record);
    /// <summary>The record linked to this Kavita file, or else the one at this path</summary>
    Task<BookRecord?> GetBookRecordForFileAsync(int mangaFileId, string filePath, CancellationToken ct = default);
    /// <summary>
    /// Links records to Kavita's file rows with the same path, for records not yet linked. Returns how many were linked.
    /// </summary>
    Task<int> LinkBookRecordsToFilesAsync(CancellationToken ct = default);

    /// <summary>Records of the books anywhere under a folder (normalised, without a trailing slash)</summary>
    Task<IList<BookRecord>> GetBookRecordsUnderAsync(string folder, CancellationToken ct = default);
    /// <summary>Series with a file anywhere under a folder</summary>
    Task<IList<int>> GetSeriesIdsUnderAsync(string folder, CancellationToken ct = default);
    /// <summary>
    /// Saves a series changed for its new library, and points everything that also holds its library (reading progress
    /// and history, annotations, book positions) at it, all or nothing
    /// </summary>
    Task MoveSeriesToLibraryAsync(Series series, int libraryId, CancellationToken ct = default);
    /// <summary>Names of the users with access to one library but not the other</summary>
    Task<IList<string>> GetUsersWithoutAccessAsync(int libraryId, int otherLibraryId, CancellationToken ct = default);
    /// <summary>Books with a record that Kavita has scanned in, of one series or all; to be read only</summary>
    Task<IList<FiledBook>> GetFiledBooksAsync(int? seriesId, CancellationToken ct = default);
    /// <summary>Records of a library's books, to be read only</summary>
    Task<IList<BookRecord>> GetBookRecordsForLibraryAsync(int libraryId, CancellationToken ct = default);
    /// <summary>Paths of every book with a record</summary>
    Task<IList<string>> GetBookRecordPathsAsync(CancellationToken ct = default);
    /// <summary>Every series of a library with the paths of its files</summary>
    Task<IList<(Series Series, IList<string> Files)>> GetSeriesFilePathsAsync(int libraryId, CancellationToken ct = default);
    void AddLogEntry(OrganizerLogEntry entry);
    /// <summary>The latest entries, newest first</summary>
    Task<IList<OrganizerLogEntryDto>> GetLogAsync(int count, CancellationToken ct = default);
    Task DeleteLogBeforeAsync(System.DateTime utc, CancellationToken ct = default);
    Task<IList<Library>> GetLibrariesWithFoldersAsync(CancellationToken ct = default);

    /// <summary>
    /// A library with its folders
    /// </summary>
    Task<Library?> GetLibraryWithFoldersAsync(int libraryId, CancellationToken ct = default);

    /// <summary>
    /// The folder of a series in a library whose name normalises to the given value, if there is one
    /// </summary>
    Task<string?> GetSeriesFolderAsync(int libraryId, string normalizedName, CancellationToken ct = default);
}
