using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services.Organizer;
using Kavita.Models.Organizer;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: asks the provider a book was matched to for its details again, by the id the book's record keeps, and
/// works out what would change. Nothing is written here; the editor or the batch save writes the result.
/// </summary>
public class BookRefreshService(
    ILogger<BookRefreshService> logger,
    ILibraryBookService libraryBooks,
    IMetadataMatchService matchService)
    : IBookRefreshService
{
    /// <summary>The id each provider's details are asked by, from the record's ids, most precise first</summary>
    private static readonly Dictionary<string, string[]> IdKeys = new()
    {
        ["ranobedb"] = ["ranobedb"],
        ["mangabaka"] = ["mangabaka-work", "mangabaka"],
        ["anilist"] = ["anilist"],
        ["openlibrary"] = ["openlibrary", "openlibrary-work"],
    };

    public async Task<BookRefreshDto> PreviewAsync(int fileId, bool replace, CancellationToken ct = default)
    {
        LibraryBookDto book;
        try
        {
            book = await libraryBooks.GetAsync(fileId, ct);
        }
        catch (FileNotFoundException ex)
        {
            return new BookRefreshDto { FileId = fileId, Error = ex.Message };
        }

        var draft = book.Draft;
        var ids = draft.Metadata.Identifiers ?? new Dictionary<string, string>();
        var result = new BookRefreshDto { FileId = fileId, RelativePath = draft.RelativePath };
        if (!book.HasRecord) return result with { Error = "Not matched yet: match it once, then it can be refreshed" };

        // The provider most of its details came from; else the first provider it has an id for
        var provider = draft.Sources.Values.Where(s => IdKeys.ContainsKey(s))
                           .GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault()
                       ?? IdKeys.Keys.FirstOrDefault(p => IdKeys[p].Any(ids.ContainsKey));
        if (provider == null) return result with { Error = "Its record has no id from a provider that can be asked again" };

        var id = IdKeys[provider].Select(k => ids.TryGetValue(k, out var v) ? v : null).FirstOrDefault(v => v != null);
        if (id == null) return result with { Provider = provider, Error = $"Its record has no {provider} id" };

        MetadataMatchDto? match;
        try
        {
            match = await matchService.GetDetailsAsync(new MetadataDetailsRequestDto
            {
                Provider = provider,
                ProviderId = id,
                ReleaseId = provider == "ranobedb" && ids.TryGetValue("ranobedb-release", out var release) ? release : null,
                Language = draft.Metadata.Language ?? "en",
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "[BookRefresh] {Provider} {Id} could not be read", provider, id);
            return result with { Provider = provider, Error = $"{provider} could not be reached: {ex.Message}" };
        }
        if (match == null) return result with { Provider = provider, Error = $"{provider} no longer has {id}" };

        var (merged, changes) = RecordMerge.Merge(draft.Metadata, match.Metadata, replace);
        var startYear = string.IsNullOrEmpty(draft.StartYear) || replace ? match.StartYear ?? draft.StartYear : draft.StartYear;
        var allChanges = changes.Select(c => new BookRefreshChangeDto { Field = c.Field, Now = c.Now, Incoming = c.Incoming }).ToList();
        if (startYear != draft.StartYear)
        {
            allChanges.Add(new BookRefreshChangeDto { Field = "startYear", Now = draft.StartYear ?? string.Empty, Incoming = startYear ?? string.Empty });
        }

        // Every field taken from the provider is from it now
        var sources = new Dictionary<string, string>(draft.Sources);
        foreach (var change in allChanges) sources[change.Field] = provider;

        return result with
        {
            Provider = provider,
            ProviderId = id,
            Changes = allChanges,
            Draft = draft with { Metadata = merged, StartYear = startYear, Sources = sources, File = null },
        };
    }
}
