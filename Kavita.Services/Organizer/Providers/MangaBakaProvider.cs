using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services.Organizer;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Providers;

/// <summary>
/// Kavita-mod: MangaBaka (https://mangabaka.org), for manga, manhwa and manhua. It gathers AniList, MangaUpdates, MAL,
/// Kitsu and others, and is the only free source listing each published volume (per language and edition) with its
/// ISBN, release date and pages. Free API, no key; search 30 requests a minute. Its own data is CC BY-NC-SA: free for
/// personal, non-commercial use with credit to MangaBaka and its sources.
/// </summary>
/// <remarks>
/// A series' volumes come from its "works": one per volume and edition. For each volume in the asked language the
/// digital edition is preferred (the files are ebooks), then paperback. Field rules come from the provider research
/// (~/Downloads/kavita-mod-research/, outside the repo).
/// </remarks>
public partial class MangaBakaProvider : IMetadataProvider, ISeriesMetadataProvider
{
    private const string Api = "https://api.mangabaka.org/v1";
    private static readonly PoliteHttp Http = new(TimeSpan.FromMilliseconds(2100));
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(15);
    private static readonly ConcurrentDictionary<int, (DateTime At, JsonElement Series, IList<JsonElement> Works)> Cache = new();
    private static readonly ConcurrentDictionary<string, int> WorkSeries = new();

    /// <summary>Forgets cached series and works (for tests)</summary>
    internal static void ClearCache()
    {
        Cache.Clear();
        WorkSeries.Clear();
    }

    public MetadataProviderDto Info { get; } = new()
    {
        Id = "mangabaka", Name = "MangaBaka", SupportsIsbn = false, SupportsSeries = true,
        Description = "Manga, manhwa and manhua: series details, and each published volume with ISBN and date",
    };

    public async Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        return (await SearchSeriesAsync(search, ct)).Select(s => new MetadataCandidateDto
        {
            Provider = Info.Id, ProviderId = s.ProviderId, Title = s.Title, Series = s.Title, Year = s.StartYear,
            CoverUrl = s.CoverUrl, Note = s.Note, HasVolumes = true,
        }).ToList();
    }

    public async Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search.Query)) return [];

        using var doc = await Http.GetJsonAsync($"{Api}/series/search?q={Uri.EscapeDataString(search.Query)}&limit=10", ct);
        var found = doc?.RootElement.Arr("data").Where(s => s.Str("state") != "merged").ToList() ?? [];

        return found.Select(s => new MetadataSeriesDto
        {
            Provider = Info.Id,
            ProviderId = s.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
            Title = Straight(s.Str("title")) ?? "?",
            StartYear = s.Int("year"),
            CoverUrl = s.Prop("cover").Prop("raw").Str("url"),
            ProviderUrl = s.Str("canonical_url"),
            BookCount = int.TryParse(s.Str("final_volume"), out var volumes) ? volumes : 0,
            OriginalLanguage = s.Str("original_language"),
            SeriesType = SeriesType(s),
            OriginalTitleLatin = s.Str("romanized_title"),
            Note = Note(s),
            PerVolume = true,
        }).ToList();
    }

    public async Task<MetadataSeriesDto?> GetSeriesAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        if (!int.TryParse(request.ProviderId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return null;
        var loaded = await LoadAsync(id, ct);
        if (loaded == null) return null;
        var (series, works) = loaded.Value;

        var volumes = Volumes(works, request.Language);
        var title = Straight(series.Str("title")) ?? "?";

        return new MetadataSeriesDto
        {
            Provider = Info.Id,
            ProviderId = series.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
            Title = title,
            Authors = string.Join(", ", Names(series, "authors")),
            StartYear = series.Int("year"),
            CoverUrl = series.Prop("cover").Prop("raw").Str("url"),
            ProviderUrl = series.Str("canonical_url"),
            BookCount = int.TryParse(series.Str("final_volume"), out var count) ? count : volumes.Count,
            OriginalLanguage = series.Str("original_language"),
            SeriesType = SeriesType(series),
            OriginalTitleLatin = series.Str("romanized_title"),
            Note = Note(series),
            // Volumes listed in this language: pair files with them; otherwise series details only, like AniList
            PerVolume = volumes.Count > 0,
            Books = volumes.Select(w => new MetadataCandidateDto
            {
                Provider = Info.Id,
                ProviderId = w.Str("id")!,
                Title = Straight(w.Str("sub_title")) ?? $"Vol. {w.Str("sequence_string")}",
                Series = title,
                Volume = w.Str("count_type") == "main" ? Number(w.Str("sequence_string")) : null,
                IsExtra = w.Str("count_type") != "main",
                Year = Year(w.Str("release_date")),
                ReleaseDate = w.Str("release_date"),
                InLanguage = true,
                Note = Medium(w),
            }).ToList(),
        };
    }

    public async Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        // A series id gives series details; a work id (one volume) adds that volume's ISBN, date and description
        JsonElement? work = null;
        int seriesId;
        if (int.TryParse(request.ProviderId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var asSeries))
        {
            seriesId = asSeries;
        }
        else
        {
            if (!WorkSeries.TryGetValue(request.ProviderId, out seriesId))
            {
                using var workDoc = await Http.GetJsonAsync($"{Api}/works/{Uri.EscapeDataString(request.ProviderId)}", ct);
                var found = workDoc?.RootElement.Prop("data") ?? default;
                if (found.ValueKind != JsonValueKind.Object || found.Int("series_id") is not { } owner) return null;
                seriesId = owner;
            }
        }

        var loaded = await LoadAsync(seriesId, ct);
        if (loaded == null) return null;
        var (series, works) = loaded.Value;
        if (!int.TryParse(request.ProviderId, out _))
        {
            work = works.FirstOrDefault(w => w.Str("id") == request.ProviderId);
            if (work?.ValueKind != JsonValueKind.Object) return null;
        }

        var lang = request.Language;
        var status = Status(series.Str("status"));
        var id = series.Int("id")!.Value.ToString(CultureInfo.InvariantCulture);
        var identifiers = new Dictionary<string, string> { [Info.Id] = id };
        var source = series.Prop("source");
        if (source.Prop("anilist").Int("id") is { } anilist) identifiers["anilist"] = anilist.ToString(CultureInfo.InvariantCulture);
        if (source.Prop("my_anime_list").Int("id") is { } mal) identifiers["mal"] = mal.ToString(CultureInfo.InvariantCulture);
        if (source.Prop("manga_updates").Str("id") is { } mu) identifiers["mangaupdates"] = mu;
        if (source.Prop("kitsu").Int("id") is { } kitsu) identifiers["kitsu"] = kitsu.ToString(CultureInfo.InvariantCulture);
        if (source.Prop("anime_news_network").Int("id") is { } ann) identifiers["ann"] = ann.ToString(CultureInfo.InvariantCulture);
        if (source.Prop("anime_planet").Str("id") is { } animePlanet) identifiers["anime-planet"] = animePlanet;
        if (work?.Str("id") is { } workId) identifiers["mangabaka-work"] = workId;

        var collection = work?.Arr("collections").FirstOrDefault() ?? default;
        var publisher = collection.Prop("publisher").Str("name")
                        ?? series.Arr("publishers")
                            .Where(p => p.Str("type") == "English" && (p.Str("language") ?? lang) == lang)
                            .Select(p => p.Str("name")).FirstOrDefault();

        var notes = new List<string>();
        string? isbn = null;
        if (work is { } w)
        {
            isbn = w.Arr("identifiers").Where(i => i.Str("name") == "isbn").Select(i => i.Str("id")).FirstOrDefault();
            notes.Add($"Volume {w.Str("sequence_string")}: the {Medium(w)} edition{(publisher != null ? $" from {publisher}" : string.Empty)}");
        }
        else
        {
            notes.Add("Series details only; the volume number stays as the file has it");
        }

        var genres = MetadataText.FixCase(series.Arr("genres").Select(g => g.GetString()).OfType<string>().ToList())!;
        var adult = series.Str("content_rating") is "erotica" or "pornographic";
        var tags = series.Arr("tags_v2")
            .Where(t => t.Bool("is_spoiler") != true && t.Bool("is_genre") != true && t.Str("weight") is "core" or "defining")
            .Where(t => adult || t.Str("content_rating") is null or "safe" or "suggestive")
            .Select(t => t.Str("name")).OfType<string>()
            .Where(t => !genres.Contains(t, StringComparer.OrdinalIgnoreCase))
            .Distinct().ToList();

        var links = new List<string?> { series.Str("canonical_url") };
        if (work is { } wl) links.AddRange(wl.Arr("links").Select(l => l.Str("link")));
        links.AddRange(collection.Arr("links").Select(l => l.Str("link")));

        var title = Straight(series.Str("title"));
        var otherNames = series.Prop("secondary_titles").Arr(lang).Select(t => Straight(t.Str("title")))
            .OfType<string>().Where(n => !string.Equals(n, title, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
        return new MetadataMatchDto
        {
            Provider = Info.Id,
            ProviderId = request.ProviderId,
            ProviderUrl = series.Str("canonical_url"),
            CoverUrl = series.Prop("cover").Prop("raw").Str("url"),
            StartYear = series.Int("year")?.ToString(CultureInfo.InvariantCulture),
            Notes = notes,
            Metadata = new BookMetadata
            {
                Series = title,
                LocalizedSeries = series.Str("native_title"),
                Volume = work is { } wv && wv.Str("count_type") == "main" ? Number(wv.Str("sequence_string")) : null,
                Title = work is { } wt ? Straight(wt.Str("sub_title")) : null,
                Summary = Clean(work?.Prop("description").Str("desc") ?? series.Str("description")),
                Writers = Names(series, "authors"),
                Pencillers = Names(series, "artists"),
                Publisher = publisher,
                Language = lang,
                OriginalLanguage = series.Str("original_language"),
                ReleaseDate = work?.Str("release_date"),
                Isbn = isbn,
                ReleaseFormat = work is { } wm ? (Medium(wm) == "digital" ? "digital" : "print") : null,
                Genres = genres,
                Tags = tags,
                AgeRating = series.Str("content_rating") switch
                {
                    "suggestive" => "Mature 17+",
                    "erotica" or "pornographic" => "Adults Only 18+",
                    _ => null,
                },
                Status = status,
                Count = status is "completed" or "cancelled" && int.TryParse(series.Str("final_volume"), out var total) ? total : null,
                Identifiers = identifiers,
                WebLinks = links.OfType<string>().Distinct().ToList(),
                RomanizedSeries = series.Str("romanized_title"),
                OtherSeriesNames = otherNames.Count > 0 ? otherNames : null,
                OriginalPublisher = series.Arr("publishers").Where(p => p.Str("type") == "Original").Select(p => p.Str("name")).FirstOrDefault(),
                PageCount = work?.Int("pages"),
                Rating = series.Num("rating") is { } rating ? Math.Round(rating, 1) : null,
                SeriesType = SeriesType(series),
                // The English edition says how it reads; otherwise Japanese manga is right to left
                ReadingDirection = collection.Str("reading") switch
                {
                    "rtl" => "rtl",
                    "ltr" => "ltr",
                    "ttb" or "vertical" => "vertical",
                    _ => series.Str("type") == "manga" ? "rtl" : series.Str("type") is "manhwa" or "manhua" ? "ltr" : null,
                },
            },
        };
    }

    /// <summary>
    /// The series and its works, read at most once every few minutes; a merged series is followed to the one it
    /// was merged into
    /// </summary>
    private static async Task<(JsonElement Series, IList<JsonElement> Works)?> LoadAsync(int id, CancellationToken ct)
    {
        if (Cache.TryGetValue(id, out var cached) && DateTime.UtcNow - cached.At < CacheTime) return (cached.Series, cached.Works);

        JsonElement series = default;
        for (var hops = 0; hops < 3; hops++)
        {
            using var doc = await Http.GetJsonAsync($"{Api}/series/{id}", ct);
            series = doc?.RootElement.Prop("data").Clone() ?? default;
            if (series.ValueKind != JsonValueKind.Object) return null;
            if (series.Str("state") != "merged" || series.Int("merged_with") is not { } target) break;
            id = target;
        }

        var works = new List<JsonElement>();
        for (var page = 1; page <= 10; page++)
        {
            using var doc = await Http.GetJsonAsync($"{Api}/series/{id}/works?limit=50&page={page}", ct);
            if (doc == null) break;
            works.AddRange(doc.RootElement.Arr("data").Select(w => w.Clone()));
            if (doc.RootElement.Prop("pagination").Prop("next").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) break;
        }

        foreach (var work in works)
        {
            if (work.Str("id") is { } workId) WorkSeries[workId] = id;
        }
        Cache[id] = (DateTime.UtcNow, series, works);

        return (series, works);
    }

    /// <summary>
    /// One work per volume in the asked language, in order: digital first, then paperback, then hardcover
    /// </summary>
    private static List<JsonElement> Volumes(IList<JsonElement> works, string lang) =>
        works.Where(w => w.Arr("collections").Any(c => c.Prop("language").Str("iso") == lang))
            .GroupBy(w => (w.Str("count_type"), w.Str("sequence_string")))
            .Select(g => g.OrderBy(w => Medium(w) switch { "digital" => 0, "paperback" => 1, _ => 2 }).First())
            .OrderBy(w => w.Str("count_type") == "main" ? 0 : 1)
            .ThenBy(w => w.Num("sequence_numeric") ?? double.MaxValue)
            .ToList();

    private static string? Medium(JsonElement work) => work.Arr("collections").Select(c => c.Str("medium")).FirstOrDefault();

    private static List<string> Names(JsonElement series, string field) =>
        series.Arr(field).Select(n => n.GetString()).OfType<string>().Select(n => n.Trim()).Where(n => n != string.Empty).Distinct().ToList();

    private static string? Status(string? status) => status switch
    {
        "releasing" => "ongoing",
        "completed" => "completed",
        "hiatus" => "hiatus",
        "cancelled" => "cancelled",
        "upcoming" => "upcoming",
        _ => null,
    };

    private static string? SeriesType(JsonElement series) => series.Str("type") switch
    {
        "manga" or "manhwa" or "manhua" or "oel" => series.Str("type"),
        "novel" => "light-novel",
        _ => null,
    };

    private static string Note(JsonElement s)
    {
        var parts = new List<string> { TitleCase(s.Str("type") ?? "manga") };
        if (Status(s.Str("status")) is { } status) parts.Add(TitleCase(status));
        if (s.Str("final_volume") is { Length: > 0 } volumes) parts.Add($"{volumes} volumes");
        if (s.Str("content_rating") is "erotica" or "pornographic") parts.Add("Adult");
        return string.Join(" · ", parts);
    }

    /// <summary>MangaBaka writes curly apostrophes (Duke’s); other sources and file names use straight ones</summary>
    private static string? Straight(string? text) => text?.Replace('’', '\'').Replace('‘', '\'').Trim();

    private static string TitleCase(string text) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text);

    private static string? Number(string? value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
            ? (n == decimal.Truncate(n) ? decimal.Truncate(n) : n).ToString(CultureInfo.InvariantCulture)
            : value;

    private static int? Year(string? date) => date is { Length: >= 4 } && int.TryParse(date[..4], out var year) ? year : null;

    [GeneratedRegex(@"\s*\*\s*Source:[^*]*\*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SourceNote();

    /// <summary>Plain text without the closing "*Source: …*" note</summary>
    private static string? Clean(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : SourceNote().Replace(text.Trim(), string.Empty).Trim();
}
