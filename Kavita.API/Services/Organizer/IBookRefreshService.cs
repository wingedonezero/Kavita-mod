using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: asks the provider a book was matched to for its details again, by the id its record keeps
/// </summary>
public interface IBookRefreshService
{
    /// <summary>
    /// What would change: Fill gaps keeps what the book has and fills only empty fields (lists gain new values);
    /// Replace takes every field the provider has. Nothing is written.
    /// </summary>
    Task<BookRefreshDto> PreviewAsync(int fileId, bool replace, CancellationToken ct = default);
}
