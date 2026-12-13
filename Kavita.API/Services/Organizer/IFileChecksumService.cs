using System.Threading;
using System.Threading.Tasks;
using Hangfire;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: keeps each file's checksums and content fingerprint up to date. Reads files only.
/// </summary>
public interface IFileChecksumService
{
    /// <summary>
    /// Checksums every file in the library that is new or has changed since it was last checksummed
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60 * 60 * 60)]
    [AutomaticRetry(Attempts = 2, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    Task ScanLibrary(int libraryId, bool forceUpdate = false, CancellationToken ct = default);
    /// <summary>
    /// Checksums every file in the series that is new or has changed since it was last checksummed
    /// </summary>
    [AutomaticRetry(Attempts = 2, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    Task ScanSeries(int libraryId, int seriesId, bool forceUpdate = false, CancellationToken ct = default);
}
