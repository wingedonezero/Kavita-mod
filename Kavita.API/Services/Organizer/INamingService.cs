using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: the naming patterns, and renaming books already in a library to follow them
/// </summary>
public interface INamingService
{
    Task<NamingSettingsDto> GetAsync(CancellationToken ct = default);
    /// <summary>Problems and examples of patterns, without saving them</summary>
    NamingCheckDto Check(NamingPatterns patterns);
    /// <summary>Saves the patterns; books already filed keep their names</summary>
    /// <exception cref="System.ArgumentException">A pattern has a problem</exception>
    Task<NamingSettingsDto> SaveAsync(NamingPatterns patterns, CancellationToken ct = default);

    /// <summary>Every series whose folder or files would be named differently now</summary>
    Task<IList<SeriesRenameDto>> PreviewRenamesAsync(CancellationToken ct = default);
    /// <summary>Renames one series' files and folder; Kavita keeps the same series, files and reading progress</summary>
    Task<SeriesRenameResultDto> RenameSeriesAsync(int seriesId, CancellationToken ct = default);
}
