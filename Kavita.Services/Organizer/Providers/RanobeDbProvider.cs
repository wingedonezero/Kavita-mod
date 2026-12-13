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
/// Kavita-mod: RanobeDB (https://ranobedb.org), a free light novel database. Read-only API, no key; its owners ask
/// for under 60 requests a minute and non-commercial use.
/// </summary>
/// <remarks>
/// RanobeDB keeps a series, its books in order, and for each book its releases per language and format with
/// ISBN, publisher and date. A search lists the books of the best-matching series (or the releases matching an
/// ISBN); details read one book and choose the release in the preferred language, digital first.
/// </remarks>
public partial class RanobeDbProvider : IMetadataProvider, ISeriesMetadataProvider
{
    private const string Api = "https://ranobedb.org/api/v0";
    private const string Images = "https://images.ranobedb.org/";
    private static readonly PoliteHttp Http = new(TimeSpan.FromMilliseconds(1100));
    /// <summary>Series details kept briefly, so matching many books of one series reads the series once</summary>
    private static readonly ConcurrentDictionary<int, (DateTime At, JsonElement Series)> SeriesCache = new();
    private static readonly TimeSpan SeriesCacheTime = TimeSpan.FromMinutes(15);

    public MetadataProviderDto Info { get; } = new()
    {
        Id = "ranobedb", Name = "RanobeDB", SupportsIsbn = true, SupportsSeries = true,
        Description = "Light novels: series, volumes, releases with ISBN and publisher",
    };

    [GeneratedRegex(@"\[([^\[\]]+)\]\([^)]+\)")]
    private static partial Regex MarkdownLink();

    public async Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(search.Isbn)) return await SearchByIsbnAsync(search.Isbn, ct);
        if (string.IsNullOrWhiteSpace(search.Query)) return [];

        return (await SearchSeriesAsync(search, ct)).SelectMany(series => series.Books).ToList();
    }

    public async Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search.Query)) return [];

        using var found = await Http.GetJsonAsync($"{Api}/series?q={Uri.EscapeDataString(search.Query)}&limit=5", ct);
        if (found == null) return [];

        var results = new List<MetadataSeriesDto>();
        var best = found.RootElement.Arr("series")
            .OrderByDescending(s => s.Num("sim_score") ?? 0)
            .Take(2)
            .Select(s => s.Int("id"))
            .ToList();
        foreach (var id in best)
        {
            if (id == null) continue;
            var series = await GetSeriesAsync(id.Value, ct);
            if (series.ValueKind != JsonValueKind.Object) continue;

            var seriesTitle = series.Str("title") ?? series.Str("romaji") ?? series.Str("title_orig") ?? "?";
            var authors = string.Join(", ", series.Arr("staff").Where(x => x.Str("role_type") == "author").Select(StaffName).Distinct());
            var books = series.Arr("books").ToList();
            results.Add(new MetadataSeriesDto
            {
                Provider = Info.Id,
                ProviderId = id.Value.ToString(CultureInfo.InvariantCulture),
                Title = seriesTitle,
                Authors = authors,
                StartYear = YearFrom(series.Int("c_start_date")),
                CoverUrl = books.Select(b => Cover(b.Prop("image"))).FirstOrDefault(c => c != null),
                ProviderUrl = $"https://ranobedb.org/series/{id.Value}",
                Books = books.Select(book => new MetadataCandidateDto
                {
                    Provider = Info.Id,
                    ProviderId = book.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
                    Title = book.Str("title") ?? book.Str("romaji") ?? book.Str("title_orig") ?? "?",
                    Series = seriesTitle,
                    Volume = VolumeNumber(books, book),
                    IsExtra = !IsMain(book),
                    Authors = authors,
                    Year = YearFrom(ReleaseDateFor(book, search.Language) ?? book.Int("c_release_date")),
                    CoverUrl = Cover(book.Prop("image")),
                    Note = IsMain(book) ? null : "Side book",
                }).ToList(),
            });
        }

        return results;
    }

    /// <summary>
    /// The series' details, read from RanobeDB at most once every few minutes
    /// </summary>
    private static async Task<JsonElement> GetSeriesAsync(int id, CancellationToken ct)
    {
        if (SeriesCache.TryGetValue(id, out var cached) && DateTime.UtcNow - cached.At < SeriesCacheTime) return cached.Series;

        using var doc = await Http.GetJsonAsync($"{Api}/series/{id}", ct);
        if (doc == null) return default;

        var series = doc.RootElement.Prop("series").Clone();
        SeriesCache[id] = (DateTime.UtcNow, series);

        return series;
    }

    private static bool IsMain(JsonElement book) => book.Str("book_type") is null or "main";

    /// <summary>
    /// A book's volume number: its place among the series' main books. RanobeDB's own order also counts side books
    /// (e.g. "Ex" volumes), so it runs ahead of the printed numbers after the first one. Side books have none.
    /// </summary>
    private static string? VolumeNumber(IList<JsonElement> books, JsonElement book)
    {
        if (!IsMain(book)) return null;

        var id = book.Int("id");
        var number = 0;
        foreach (var b in books.OrderBy(b => b.Num("sort_order") ?? double.MaxValue))
        {
            if (IsMain(b)) number++;
            if (b.Int("id") == id) return number.ToString(CultureInfo.InvariantCulture);
        }

        return null;
    }

    private async Task<IList<MetadataCandidateDto>> SearchByIsbnAsync(string isbn, CancellationToken ct)
    {
        var digits = new string(isbn.Where(char.IsLetterOrDigit).ToArray());
        using var found = await Http.GetJsonAsync($"{Api}/releases?q={Uri.EscapeDataString(digits)}&limit=10", ct);
        if (found == null) return [];

        var results = new List<MetadataCandidateDto>();
        foreach (var release in found.RootElement.Arr("releases").Where(r => r.Str("isbn13") == digits || digits.Length == 10))
        {
            using var detail = await Http.GetJsonAsync($"{Api}/release/{release.Int("id")}", ct);
            var book = detail?.RootElement.Prop("release").Arr("books").FirstOrDefault() ?? default;
            if (book.ValueKind != JsonValueKind.Object) continue;

            results.Add(new MetadataCandidateDto
            {
                Provider = Info.Id,
                ProviderId = book.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
                ReleaseId = release.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
                Title = release.Str("title") ?? book.Str("title") ?? "?",
                Year = YearFrom(release.Int("release_date")),
                CoverUrl = Cover(release.Prop("image")) ?? Cover(book.Prop("image")),
                Note = $"{release.Str("lang")} {release.Str("format")} release, ISBN {release.Str("isbn13")}",
            });
        }

        return results;
    }

    public async Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        using var doc = await Http.GetJsonAsync($"{Api}/book/{Uri.EscapeDataString(request.ProviderId)}", ct);
        if (doc == null) return null;

        var book = doc.RootElement.Prop("book");
        var lang = request.Language;
        var notes = new List<string>();

        // The release that gives ISBN, publisher and date: the one asked for, else the preferred language, digital first
        var releases = book.Arr("releases").ToList();
        var release = releases.FirstOrDefault(r => r.Int("id")?.ToString(CultureInfo.InvariantCulture) == request.ReleaseId);
        if (release.ValueKind != JsonValueKind.Object)
        {
            release = releases
                .Where(r => r.Str("lang") == lang)
                .OrderBy(r => r.Str("format") == "digital" ? 0 : 1)
                .ThenBy(r => r.Str("isbn13") == null ? 1 : 0)
                .FirstOrDefault();
        }

        var hasRelease = release.ValueKind == JsonValueKind.Object;
        if (hasRelease)
        {
            notes.Add($"ISBN, publisher and date from the {release.Str("lang")} {release.Str("format")} release");
        }
        else
        {
            notes.Add($"No {lang} release is listed; details come from the book itself");
        }

        // Publisher: from the release's own publishers when the release detail has them, else the book's
        var publisher = await ReleasePublisherAsync(release, ct)
                        ?? book.Arr("publishers").Where(p => p.Str("lang") == lang && p.Str("publisher_type") == "publisher")
                            .Select(p => p.Str("name")).FirstOrDefault();

        var series = book.Prop("series");
        string? startYear = null;
        string? volume = null;
        var seriesId = series.Int("id");
        if (seriesId != null)
        {
            var s = await GetSeriesAsync(seriesId.Value, ct);
            startYear = YearFrom(s.Int("c_start_date"))?.ToString(CultureInfo.InvariantCulture);
            var books = s.Arr("books").ToList();
            var thisBook = books.FirstOrDefault(b => b.Int("id") == book.Int("id"));
            if (thisBook.ValueKind == JsonValueKind.Object)
            {
                volume = VolumeNumber(books, thisBook);
                if (volume == null) notes.Add("This is a side book of the series, with no volume number of its own");
            }
        }

        var original = book.Arr("editions").FirstOrDefault(e => e.Int("eid") == 0);
        var translated = book.Arr("editions").FirstOrDefault(e => e.Str("lang") == lang);
        var title = book.Arr("titles").Where(t => t.Str("lang") == lang).Select(t => t.Str("title")).FirstOrDefault()
                    ?? (book.Str("lang") == lang ? book.Str("title") : null)
                    ?? (hasRelease ? release.Str("title") : null)
                    ?? book.Str("romaji") ?? book.Str("title");

        var bookId = book.Int("id")!.Value.ToString(CultureInfo.InvariantCulture);

        return new MetadataMatchDto
        {
            Provider = Info.Id,
            ProviderId = bookId,
            ProviderUrl = $"https://ranobedb.org/book/{bookId}",
            CoverUrl = Cover(book.Prop("image")),
            StartYear = startYear,
            Notes = notes,
            Metadata = new BookMetadata
            {
                Title = title,
                Series = series.Str("title") ?? series.Str("romaji") ?? series.Str("title_orig"),
                Volume = volume,
                Writers = Staff(original, "author"),
                Translators = Staff(translated, "translator"),
                Publisher = publisher,
                Language = hasRelease ? lang : book.Str("lang"),
                ReleaseDate = DateFrom(hasRelease ? release.Int("release_date") : book.Int("c_release_date")),
                Summary = Clean(book.Str("description")),
                Isbn = hasRelease ? release.Str("isbn13") : null,
                Genres = series.Arr("tags").Where(t => t.Str("ttype") == "genre").Select(t => t.Str("name")!).ToList(),
            },
        };
    }

    private static async Task<string?> ReleasePublisherAsync(JsonElement release, CancellationToken ct)
    {
        if (release.ValueKind != JsonValueKind.Object) return null;

        using var doc = await Http.GetJsonAsync($"{Api}/release/{release.Int("id")}", ct);
        var publishers = doc?.RootElement.Prop("release").Arr("publishers").ToList() ?? [];

        return publishers.Where(p => p.Str("publisher_type") == "publisher").Select(p => p.Str("name")).FirstOrDefault()
               ?? publishers.Select(p => p.Str("name")).FirstOrDefault();
    }

    private static List<string>? Staff(JsonElement edition, string role)
    {
        if (edition.ValueKind != JsonValueKind.Object) return null;

        var names = edition.Arr("staff").Where(s => s.Str("role_type") == role).Select(StaffName).Distinct().ToList();

        return names.Count == 0 ? null : names;
    }

    private static string StaffName(JsonElement staff) => staff.Str("romaji") ?? staff.Str("name") ?? "?";

    private static int? ReleaseDateFor(JsonElement book, string lang)
    {
        var dates = book.Prop("c_release_dates");

        return dates.ValueKind == JsonValueKind.Object ? dates.Int(lang) : null;
    }

    private static string? Cover(JsonElement image)
    {
        var file = image.Str("filename");

        return file == null ? null : Images + file;
    }

    /// <summary>
    /// RanobeDB dates are numbers like 20170131; 99 marks an unknown month or day
    /// </summary>
    private static int? YearFrom(int? date) => date is >= 10000000 and < 99990000 ? date / 10000 : null;

    private static string? DateFrom(int? date)
    {
        if (date is not (>= 10000000 and < 99990000)) return null;

        var year = date.Value / 10000;
        var month = date.Value / 100 % 100;
        var day = date.Value % 100;
        if (month is < 1 or > 12) return year.ToString(CultureInfo.InvariantCulture);
        if (day is < 1 or > 31) return $"{year:D4}-{month:D2}";

        return $"{year:D4}-{month:D2}-{day:D2}";
    }

    private static string? Clean(string? text) => text == null ? null : MarkdownLink().Replace(text, "$1").Trim();
}
