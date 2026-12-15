using System.Threading;
using System.Threading.Tasks;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: removes the organizer's records of books that have been gone for a while
/// </summary>
public interface IBookRecordUpkeep
{
    /// <summary>
    /// Notes which records' files are gone, and removes a record once its file has been gone for 30 days. Until then
    /// the book is recognised if it comes back.
    /// </summary>
    /// <returns>How many records were removed</returns>
    Task<int> RemoveLongGoneAsync(CancellationToken ct = default);
}
