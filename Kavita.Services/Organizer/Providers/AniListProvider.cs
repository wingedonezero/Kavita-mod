using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services.Organizer;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Providers;

/// <summary>
/// Kavita-mod: AniList (https://anilist.co), for manga, manhwa and manhua. Free GraphQL API, no key for public data;
/// currently limited to 30 requests a minute. Its terms allow non-commercial use and forbid bulk collection, so it is
/// only asked when the user searches.
/// </summary>
/// <remarks>
/// AniList knows series, not volumes: no volume titles, ISBNs or release dates. A file matched to it keeps its own
/// volume number and gets the series' details. Field rules come from the provider research
/// (~/Downloads/kavita-mod-research/, outside the repo): status is asked for in "version 2" (otherwise a series on
/// hiatus reads as releasing); descriptions lose their HTML and "(Source: …)" notes; spoiler, adult and technical
/// tags are left out.
/// </remarks>
public partial class AniListProvider : IMetadataProvider, ISeriesMetadataProvider
{
    private const string Api = "https://graphql.anilist.co";
    private static readonly PoliteHttp Http = new(TimeSpan.FromMilliseconds(2100));
    private const int TagRankFloor = 60;

    public MetadataProviderDto Info { get; } = new()
    {
        Id = "anilist", Name = "AniList", SupportsIsbn = false, SupportsSeries = true,
        Description = "Manga, manhwa and manhua: series details (no per-volume details)",
    };

    private const string SearchQuery = """
        query ($search: String) {
          Page(page: 1, perPage: 10) {
            media(search: $search, type: MANGA, format_in: [MANGA, ONE_SHOT], sort: SEARCH_MATCH) {
              id format countryOfOrigin status(version: 2) volumes isAdult siteUrl
              title { romaji english native }
              startDate { year }
              coverImage { large }
            }
          }
        }
        """;

    private const string DetailsQuery = """
        query ($id: Int) {
          Media(id: $id, type: MANGA) {
            id idMal format countryOfOrigin status(version: 2) volumes isAdult siteUrl
            title { romaji english native }
            synonyms
            description(asHtml: false)
            startDate { year month day }
            genres
            tags { name rank isMediaSpoiler isGeneralSpoiler isAdult category }
            staff(perPage: 25) { edges { role node { name { full } } } }
            characters(sort: [ROLE, RELEVANCE], perPage: 25) { edges { role node { name { full } } } }
            averageScore
            coverImage { extraLarge large }
            externalLinks { site url type language }
          }
        }
        """;

    public async Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        return (await SearchSeriesAsync(search, ct)).Select(s => new MetadataCandidateDto
        {
            Provider = Info.Id,
            ProviderId = s.ProviderId,
            Title = s.Title,
            Series = s.Title,
            Year = s.StartYear,
            CoverUrl = s.CoverUrl,
            Note = s.Note,
        }).ToList();
    }

    public async Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search.Query)) return [];

        using var doc = await Http.PostJsonAsync(Api, new { query = SearchQuery, variables = new { search = search.Query } }, ct);
        var media = doc?.RootElement.Prop("data").Prop("Page").Arr("media").ToList() ?? [];

        return media.Select(m => new MetadataSeriesDto
        {
            Provider = Info.Id,
            ProviderId = m.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
            Title = SeriesTitle(m),
            StartYear = m.Prop("startDate").Int("year"),
            CoverUrl = m.Prop("coverImage").Str("large"),
            ProviderUrl = m.Str("siteUrl"),
            BookCount = m.Int("volumes") ?? 0,
            OriginalLanguage = Language(m.Str("countryOfOrigin")),
            SeriesType = SeriesType(m.Str("countryOfOrigin")),
            OriginalTitleLatin = m.Prop("title").Str("romaji"),
            Note = Note(m),
            PerVolume = false,
        }).ToList();
    }

    public async Task<MetadataSeriesDto?> GetSeriesAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        var m = await GetMediaAsync(request.ProviderId, ct);
        if (m == null) return null;

        return new MetadataSeriesDto
        {
            Provider = Info.Id,
            ProviderId = request.ProviderId,
            Title = SeriesTitle(m.Value),
            Authors = string.Join(", ", People(m.Value, IsWriter)),
            StartYear = m.Value.Prop("startDate").Int("year"),
            CoverUrl = Cover(m.Value),
            ProviderUrl = m.Value.Str("siteUrl"),
            BookCount = m.Value.Int("volumes") ?? 0,
            OriginalLanguage = Language(m.Value.Str("countryOfOrigin")),
            SeriesType = SeriesType(m.Value.Str("countryOfOrigin")),
            OriginalTitleLatin = m.Value.Prop("title").Str("romaji"),
            Note = Note(m.Value),
            PerVolume = false,
            Books = [],
        };
    }

    public async Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        var found = await GetMediaAsync(request.ProviderId, ct);
        if (found == null) return null;
        var m = found.Value;

        var status = Status(m.Str("status"));
        var volumes = m.Int("volumes");
        var genres = m.Arr("genres").Select(g => g.GetString()).OfType<string>().ToList();
        var tags = m.Arr("tags")
            .Where(t => t.Bool("isMediaSpoiler") != true && t.Bool("isGeneralSpoiler") != true && t.Bool("isAdult") != true)
            .Where(t => (t.Int("rank") ?? 0) >= TagRankFloor && t.Str("category") != "Technical")
            .Select(t => t.Str("name")).OfType<string>().ToList();
        var lang = request.Language;
        var languageRole = $"({LanguageName(lang)})";
        var id = m.Int("id")!.Value.ToString(CultureInfo.InvariantCulture);

        var identifiers = new Dictionary<string, string> { [Info.Id] = id };
        if (m.Int("idMal") is { } mal) identifiers["mal"] = mal.ToString(CultureInfo.InvariantCulture);

        var infoLinks = m.Arr("externalLinks").Where(l => l.Str("type") == "INFO").ToList();
        var publisher = infoLinks
            .Where(l => string.Equals(l.Str("language"), LanguageName(lang), StringComparison.OrdinalIgnoreCase) && l.Str("site") != "Official Site")
            .Select(l => l.Str("site")).FirstOrDefault();

        var notes = new List<string> { "AniList has series details only; the volume number stays as the file has it" };
        if (publisher != null) notes.Add($"Publisher {publisher} is taken from AniList's links; check it");

        return new MatchResult(Info.Id, id, m.Str("siteUrl"), Cover(m), m.Prop("startDate").Int("year")?.ToString(CultureInfo.InvariantCulture), notes)
            .With(new BookMetadata
            {
                Series = SeriesTitle(m),
                LocalizedSeries = m.Prop("title").Str("native"),
                Summary = CleanDescription(m.Str("description")),
                Writers = People(m, IsWriter),
                Pencillers = People(m, role => !role.Contains('(') && (role.Contains("Art") || role.Contains("Illustration"))),
                Translators = People(m, role => role.StartsWith("Translator") && role.Contains(languageRole)),
                Letterers = People(m, role => role.StartsWith("Lettering") && role.Contains(languageRole)),
                Genres = genres,
                Tags = tags,
                AgeRating = AgeRating(m, genres),
                Status = status,
                Count = status is "completed" or "cancelled" ? volumes : null,
                Publisher = publisher,
                Language = lang,
                OriginalLanguage = Language(m.Str("countryOfOrigin")),
                RomanizedSeries = m.Prop("title").Str("romaji") is { } romaji && romaji != SeriesTitle(m) ? romaji : null,
                OtherSeriesNames = m.Arr("synonyms").Select(n => n.GetString()).OfType<string>()
                    .Where(n => n != SeriesTitle(m) && n.Any(char.IsAsciiLetter)).Distinct().ToList() is { Count: > 0 } synonyms ? synonyms : null,
                Rating = m.Int("averageScore"),
                // Main characters first, then supporting ones; walk-on parts are left out
                Characters = m.Prop("characters").Arr("edges").Where(e => e.Str("role") is "MAIN" or "SUPPORTING")
                    .Select(e => e.Prop("node").Prop("name").Str("full")).OfType<string>().Distinct().ToList() is { Count: > 0 } characters ? characters : null,
                SeriesType = SeriesType(m.Str("countryOfOrigin")),
                // Japanese manga reads right to left; Korean and Chinese comics left to right
                ReadingDirection = m.Str("countryOfOrigin") switch { "JP" => "rtl", "KR" or "CN" or "TW" => "ltr", _ => null },
                Identifiers = identifiers,
                WebLinks = new[] { m.Str("siteUrl") }.Concat(infoLinks.Select(l => l.Str("url"))).OfType<string>().Distinct().ToList(),
            });
    }

    private static async Task<JsonElement?> GetMediaAsync(string providerId, CancellationToken ct)
    {
        if (!int.TryParse(providerId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return null;

        using var doc = await Http.PostJsonAsync(Api, new { query = DetailsQuery, variables = new { id } }, ct);
        var media = doc?.RootElement.Prop("data").Prop("Media") ?? default;

        return media.ValueKind == JsonValueKind.Object ? media.Clone() : null;
    }

    private static string? SeriesType(string? country) => country switch
    {
        "JP" => "manga",
        "KR" => "manhwa",
        "CN" or "TW" or "HK" => "manhua",
        _ => null,
    };

    /// <summary>The English title when there is one, else the romanised one</summary>
    private static string SeriesTitle(JsonElement m)
    {
        var title = m.Prop("title");
        return title.Str("english") ?? title.Str("romaji") ?? title.Str("native") ?? "?";
    }

    private static string? Cover(JsonElement m) => m.Prop("coverImage").Str("extraLarge") ?? m.Prop("coverImage").Str("large");

    /// <summary>Writers: story roles ("Story & Art", "Story", "Original Story"), not translated-edition roles</summary>
    private static bool IsWriter(string role) => !role.Contains('(') && role.Contains("Story");

    private static List<string> People(JsonElement m, Func<string, bool> roleMatches) =>
        m.Prop("staff").Arr("edges")
            .Where(e => e.Str("role") is { } role && roleMatches(role))
            .Select(e => e.Prop("node").Prop("name").Str("full"))
            .OfType<string>().Distinct().ToList();

    private static string? Status(string? status) => status switch
    {
        "RELEASING" => "ongoing",
        "FINISHED" => "completed",
        "HIATUS" => "hiatus",
        "CANCELLED" => "cancelled",
        "NOT_YET_RELEASED" => "upcoming",
        _ => null,
    };

    /// <summary>
    /// AniList has no rating system: adult entries are Adults Only; Ecchi or strong sexual-content tags Mature 17+;
    /// otherwise left unknown
    /// </summary>
    private static string? AgeRating(JsonElement m, IList<string> genres)
    {
        if (m.Bool("isAdult") == true) return "Adults Only 18+";
        var sexual = m.Arr("tags").Any(t => t.Str("category") == "Sexual Content" && (t.Int("rank") ?? 0) >= TagRankFloor);
        return genres.Contains("Ecchi") || sexual ? "Mature 17+" : null;
    }

    private static string? Language(string? country) => country switch
    {
        "JP" => "ja",
        "KR" => "ko",
        "CN" => "zh",
        "TW" => "zh-Hant",
        _ => null,
    };

    private static string LanguageName(string code)
    {
        try
        {
            return CultureInfo.GetCultureInfo(code).EnglishName.Split(' ')[0];
        }
        catch (CultureNotFoundException)
        {
            return code;
        }
    }

    private static string Note(JsonElement m)
    {
        var kind = (m.Str("format"), m.Str("countryOfOrigin")) switch
        {
            ("ONE_SHOT", _) => "One-shot",
            (_, "KR") => "Manhwa",
            (_, "CN") or (_, "TW") => "Manhua",
            _ => "Manga",
        };
        var parts = new List<string> { kind };
        if (Status(m.Str("status")) is { } status) parts.Add(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(status));
        if (m.Int("volumes") is { } volumes) parts.Add($"{volumes} volumes");
        if (m.Bool("isAdult") == true) parts.Add("Adult");
        return string.Join(" · ", parts);
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s*\((Source|Sources?):[^)]*\)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SourceNote();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExtraBlankLines();

    /// <summary>Plain text: line breaks kept, other markup and the closing "(Source: …)" note removed</summary>
    public static string? CleanDescription(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var plain = WebUtility.HtmlDecode(Tag().Replace(LineBreak().Replace(text, "\n"), string.Empty));
        plain = SourceNote().Replace(plain.Trim(), string.Empty).Trim();

        return ExtraBlankLines().Replace(plain.Replace("\r", string.Empty), "\n\n");
    }

    private sealed record MatchResult(string Provider, string Id, string? Url, string? Cover, string? StartYear, IList<string> Notes)
    {
        public MetadataMatchDto With(BookMetadata metadata) => new()
        {
            Provider = Provider, ProviderId = Id, ProviderUrl = Url, CoverUrl = Cover, StartYear = StartYear, Notes = Notes,
            Metadata = metadata,
        };
    }
}

internal static class AniListJson
{
    public static bool? Bool(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;
}
