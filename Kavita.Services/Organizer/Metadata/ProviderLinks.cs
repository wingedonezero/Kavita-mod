using System.Collections.Generic;
using System.Linq;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: web addresses for ids at outside sources, for formats that can only hold links (ComicInfo's Web)
/// </summary>
public static class ProviderLinks
{
    public static string? ToUrl(string source, string id) => source switch
    {
        "ranobedb" => $"https://ranobedb.org/book/{id}",
        "ranobedb-series" => $"https://ranobedb.org/series/{id}",
        "anilist" => $"https://anilist.co/manga/{id}",
        "mal" => $"https://myanimelist.net/manga/{id}",
        "openlibrary" => id.StartsWith('/') ? $"https://openlibrary.org{id}" : $"https://openlibrary.org/books/{id}",
        // Only a series id (a number) makes a link Kavita can read its MangaBaka id from
        "mangabaka" when id.All(char.IsAsciiDigit) => $"https://mangabaka.org/{id}",
        "openlibrary-work" => $"https://openlibrary.org/works/{id}",
        "wikidata" => $"https://www.wikidata.org/wiki/{id}",
        "ann" => $"https://www.animenewsnetwork.com/encyclopedia/manga.php?id={id}",
        "anime-planet" => $"https://www.anime-planet.com/manga/{id}",
        "goodreads" => $"https://www.goodreads.com/book/show/{id}",
        "oclc" => $"https://search.worldcat.org/title/{id}",
        "mangaupdates" => $"https://www.mangaupdates.com/series/{id}",
        "kitsu" => $"https://kitsu.app/manga/{id}",
        "comicvine" => $"https://comicvine.gamespot.com/issue/4000-{id}/",
        "metron" => $"https://metron.cloud/issue/{id}/",
        _ => null,
    };

    /// <summary>The book's own links followed by links for its ids, without repeats</summary>
    public static IList<string>? AllLinks(IList<string>? webLinks, IDictionary<string, string>? identifiers)
    {
        if (webLinks == null && (identifiers == null || identifiers.Count == 0)) return null;

        return (webLinks ?? [])
            .Concat((identifiers ?? new Dictionary<string, string>()).Select(i => ToUrl(i.Key, i.Value)).OfType<string>())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => l.Trim())
            .Distinct()
            .ToList();
    }
}
