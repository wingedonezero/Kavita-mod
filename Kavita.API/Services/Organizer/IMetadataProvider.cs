using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: one free metadata source. Searching gives a light list to choose from; details give a full match.
/// Providers keep to the request rate their owners ask for.
/// </summary>
public interface IMetadataProvider
{
    MetadataProviderDto Info { get; }

    Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default);

    Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default);
}

/// <summary>
/// Kavita-mod: a provider that can list a whole series' books in order, for matching many files at once
/// </summary>
public interface ISeriesMetadataProvider
{
    /// <summary>Series matching a name, without their books, to choose from</summary>
    Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default);

    /// <summary>One series with its books in order</summary>
    Task<MetadataSeriesDto?> GetSeriesAsync(MetadataDetailsRequestDto request, CancellationToken ct = default);
}

/// <summary>
/// Kavita-mod: all metadata providers in one place
/// </summary>
public interface IMetadataMatchService
{
    IList<MetadataProviderDto> GetProviders();

    /// <exception cref="System.ArgumentException">Unknown provider, or neither a query nor an ISBN</exception>
    Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default);

    /// <exception cref="System.ArgumentException">Unknown provider</exception>
    Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default);

    /// <exception cref="System.ArgumentException">Unknown provider, one that cannot list series, or no query</exception>
    Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default);

    /// <exception cref="System.ArgumentException">Unknown provider, or one that cannot list series</exception>
    Task<MetadataSeriesDto?> GetSeriesAsync(MetadataDetailsRequestDto request, CancellationToken ct = default);
}
