using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: edits the details of a book already in a library, with the same editor and providers as Import
/// </summary>
public interface ILibraryBookService
{
    /// <summary>The book's details: its record when the organizer has one, otherwise what the file says</summary>
    /// <exception cref="System.IO.FileNotFoundException">No such file, or it is not on disk</exception>
    Task<LibraryBookDto> GetAsync(int fileId, CancellationToken ct = default);

    /// <summary>The name the book would get with these details, in its own library</summary>
    Task<ImportNamePreviewDto> PreviewNameAsync(ImportDraftDto draft, CancellationToken ct = default);

    /// <summary>
    /// Writes the details into the file (where the format allows, checked), updates the record, renames the file if
    /// its name changes (keeping its ids and reading progress) and rescans the series
    /// </summary>
    Task<ImportApplyResultDto> SaveAsync(ImportDraftDto draft, CancellationToken ct = default);
}
