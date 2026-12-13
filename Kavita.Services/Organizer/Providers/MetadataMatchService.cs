using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services.Organizer;
using Kavita.Models.Organizer;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Organizer.Providers;

/// <summary>
/// Kavita-mod: all metadata providers in one place. Searches only run when asked; nothing is looked up in the background.
/// </summary>
public class MetadataMatchService(ILogger<MetadataMatchService> logger, IEnumerable<IMetadataProvider> providers)
    : IMetadataMatchService
{
    private readonly Dictionary<string, IMetadataProvider> _providers = providers.ToDictionary(p => p.Info.Id);

    public IList<MetadataProviderDto> GetProviders() => _providers.Values.Select(p => p.Info).ToList();

    public async Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search.Query) && string.IsNullOrWhiteSpace(search.Isbn))
        {
            throw new ArgumentException("Enter a title or an ISBN to search for");
        }

        var provider = Find(search.Provider);
        logger.LogInformation("[MetadataMatch] Searching {Provider} for {Query} {Isbn}", search.Provider, search.Query, search.Isbn);

        return await provider.SearchAsync(search, ct);
    }

    public async Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        return await Find(request.Provider).GetDetailsAsync(request, ct);
    }

    public async Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search.Query)) throw new ArgumentException("Enter a series name to search for");
        logger.LogInformation("[MetadataMatch] Searching {Provider} for series {Query}", search.Provider, search.Query);

        return await SeriesProvider(search.Provider).SearchSeriesAsync(search, ct);
    }

    public async Task<MetadataSeriesDto?> GetSeriesAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        return await SeriesProvider(request.Provider).GetSeriesAsync(request, ct);
    }

    private ISeriesMetadataProvider SeriesProvider(string id) =>
        Find(id) as ISeriesMetadataProvider ?? throw new ArgumentException($"{id} cannot list a series' books");

    private IMetadataProvider Find(string id) =>
        _providers.TryGetValue(id, out var provider) ? provider : throw new ArgumentException($"Unknown provider '{id}'");
}
