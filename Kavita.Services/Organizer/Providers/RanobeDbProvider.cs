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

    /// <summary>Forgets cached series (for tests)</summary>
    internal static void ClearCache() => SeriesCache.Clear();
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

        var results = new List<MetadataCandidateDto>();
        foreach (var found in (await SearchSeriesAsync(search, ct)).Take(2))
        {
            var series = await GetSeriesAsync(new MetadataDetailsRequestDto
            {
                Provider = Info.Id, ProviderId = found.ProviderId, Language = search.Language,
            }, ct);
            if (series != null) results.AddRange(series.Books);
        }

        return results;
    }

    public async Task<IList<MetadataSeriesDto>> SearchSeriesAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search.Query)) return [];

        using var found = await Http.GetJsonAsync($"{Api}/series?q={Uri.EscapeDataString(search.Query)}&limit=8", ct);
        if (found == null) return [];

        return found.RootElement.Arr("series")
            .OrderByDescending(s => s.Num("sim_score") ?? 0)
            .Where(s => s.Int("id") != null)
            .Select(s => new MetadataSeriesDto
            {
                Provider = Info.Id,
                ProviderId = s.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
                Title = s.Str("title") ?? s.Str("romaji") ?? s.Str("title_orig") ?? "?",
                StartYear = YearFrom(s.Int("c_start_date")),
                CoverUrl = Cover(s.Prop("book").Prop("image")),
                ProviderUrl = $"https://ranobedb.org/series/{s.Int("id")}",
                BookCount = s.Int("c_num_books") ?? 0,
                OriginalLanguage = s.Str("olang"),
                SeriesType = "light-novel",
            })
            .ToList();
    }

    public async Task<MetadataSeriesDto?> GetSeriesAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        if (!int.TryParse(request.ProviderId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return null;

        var series = await GetSeriesAsync(id, ct);
        if (series.ValueKind != JsonValueKind.Object) return null;

        var lang = request.Language;
        var seriesTitle = series.Str("title") ?? series.Str("romaji") ?? series.Str("title_orig") ?? "?";
        var authors = string.Join(", ", series.Arr("staff").Where(x => x.Str("role_type") == "author").Select(StaffName).Distinct());
        var books = series.Arr("books").ToList();

        return new MetadataSeriesDto
        {
            Provider = Info.Id,
            ProviderId = request.ProviderId,
            Title = seriesTitle,
            Authors = authors,
            StartYear = YearFrom(series.Int("c_start_date")),
            CoverUrl = books.Select(b => Cover(b.Prop("image"))).FirstOrDefault(c => c != null),
            ProviderUrl = $"https://ranobedb.org/series/{id}",
            BookCount = books.Count,
            OriginalLanguage = series.Str("olang"),
            SeriesType = "light-novel",
            OriginalTitleLatin = series.Str("romaji_orig") ?? series.Str("romaji"),
            Books = books.Select(book =>
            {
                var inLanguage = ReleaseDateFor(book, lang);
                return new MetadataCandidateDto
                {
                    Provider = Info.Id,
                    ProviderId = book.Int("id")!.Value.ToString(CultureInfo.InvariantCulture),
                    // A book not out in this language has only its original title; its romanised form reads better
                    Title = (inLanguage == null ? book.Str("romaji") : null) ?? book.Str("title") ?? book.Str("romaji") ?? book.Str("title_orig") ?? "?",
                    Series = seriesTitle,
                    Volume = VolumeNumber(books, book),
                    IsExtra = !IsMain(book),
                    Authors = authors,
                    Year = YearFrom(inLanguage ?? book.Int("c_release_date")),
                    ReleaseDate = DateFrom(inLanguage),
                    InLanguage = inLanguage != null,
                    CoverUrl = Cover(book.Prop("image")),
                    Note = IsMain(book) ? null : "Side book",
                };
            }).ToList(),
        };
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
        var (releasePublisher, imprint) = await ReleasePublishersAsync(release, ct);
        var publisher = releasePublisher
                        ?? book.Arr("publishers").Where(p => p.Str("lang") == lang && p.Str("publisher_type") == "publisher")
                            .Select(p => p.Str("name")).FirstOrDefault();

        var series = book.Prop("series");
        string? startYear = null;
        string? volume = null;
        JsonElement s = default;
        var seriesId = series.Int("id");
        if (seriesId != null)
        {
            s = await GetSeriesAsync(seriesId.Value, ct);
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

        // The ids this book's series has elsewhere, so other sources and apps can find it
        var identifiers = new Dictionary<string, string> { [Info.Id] = bookId };
        if (seriesId != null) identifiers["ranobedb-series"] = seriesId.Value.ToString(CultureInfo.InvariantCulture);
        if (s.Int("anilist_id") is { } anilist) identifiers["anilist"] = anilist.ToString(CultureInfo.InvariantCulture);
        if (s.Int("mal_id") is { } mal) identifiers["mal"] = mal.ToString(CultureInfo.InvariantCulture);
        if (s.Int("wikidata_id") is { } wikidata) identifiers["wikidata"] = "Q" + wikidata.ToString(CultureInfo.InvariantCulture);
        if (hasRelease && release.Int("id") is { } releaseId) identifiers["ranobedb-release"] = releaseId.ToString(CultureInfo.InvariantCulture);

        // The original: its language, publisher and first release date
        var olang = book.Str("olang") ?? s.Str("olang");
        var originalPublisher = book.Arr("publishers")
            .Where(p => p.Str("lang") == olang && p.Str("publisher_type") == "publisher")
            .Select(p => p.Str("name")).FirstOrDefault();
        var originalDate = olang != null ? DateFrom(book.Prop("c_release_dates").Int(olang)) : null;

        // The publisher's page, the store page and the web novel, as links
        var links = new List<string?>();
        if (hasRelease) links.AddRange([release.Str("website"), release.Str("bookwalker")]);
        links.AddRange([s.Str("website"), s.Str("web_novel")]);

        // Other English names of the series, besides the one used
        var seriesTitle = series.Str("title") ?? series.Str("romaji") ?? series.Str("title_orig");
        var otherNames = s.Arr("titles").Where(t => t.Str("lang") == lang).Select(t => t.Str("title"))
            .Concat((s.Str("aliases") ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .OfType<string>().Where(n => !string.Equals(n, seriesTitle, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();

        var tags = s.Arr("tags").ToList();
        if (tags.Count == 0) tags = series.Arr("tags").ToList();
        var status = s.Str("publication_status");
        var mainBooks = s.Arr("books").Count(IsMain);
        var originalTitle = book.Str("title_orig");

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
                Series = seriesTitle,
                Volume = volume,
                Writers = Staff(original, "author"),
                Translators = Staff(translated, "translator"),
                Publisher = publisher,
                Language = hasRelease ? lang : book.Str("lang"),
                ReleaseDate = DateFrom(hasRelease ? release.Int("release_date") : book.Int("c_release_date")),
                Summary = Clean(book.Str("description")),
                Isbn = hasRelease ? release.Str("isbn13") : null,
                // RanobeDB writes them in lower case; other sources capitalise them
                Genres = MetadataText.FixCase(tags.Where(t => t.Str("ttype") == "genre").Select(t => t.Str("name")!).ToList()),
                Tags = MetadataText.FixCase(tags.Where(t => t.Str("ttype") != "genre").Select(t => t.Str("name")!).ToList()),
                Illustrators = Staff(original, "artist"),
                Editors = Staff(translated, "editor"),
                Imprint = imprint,
                OriginalPublisher = originalPublisher,
                OriginalReleaseDate = originalDate,
                PageCount = hasRelease ? release.Int("pages") : null,
                RomanizedTitle = book.Str("romaji_orig") is { Length: > 0 } romajiTitle && romajiTitle != title ? romajiTitle : null,
                RomanizedSeries = s.Str("romaji_orig") ?? series.Str("romaji_orig"),
                OtherSeriesNames = otherNames.Count > 0 ? otherNames : null,
                SeriesType = "light-novel",
                WebLinks = links.OfType<string>().Where(l => l.Length > 0).Distinct().ToList() is { Count: > 0 } webLinks ? webLinks : null,
                OriginalTitle = originalTitle != title ? originalTitle : null,
                OriginalLanguage = book.Str("olang") ?? s.Str("olang"),
                LocalizedSeries = s.Str("title_orig") ?? series.Str("title_orig"),
                Status = status,
                // A finished series' total, so Kavita can show it as complete
                Count = status == "completed" && mainBooks > 0 ? mainBooks : null,
                ReleaseFormat = hasRelease ? release.Str("format") : null,
                Identifiers = identifiers,
            },
        };
    }

    /// <summary>The release's publisher and imprint (e.g. Yen Press, Yen On)</summary>
    private static async Task<(string? Publisher, string? Imprint)> ReleasePublishersAsync(JsonElement release, CancellationToken ct)
    {
        if (release.ValueKind != JsonValueKind.Object) return (null, null);

        using var doc = await Http.GetJsonAsync($"{Api}/release/{release.Int("id")}", ct);
        var publishers = doc?.RootElement.Prop("release").Arr("publishers").ToList() ?? [];

        var publisher = publishers.Where(p => p.Str("publisher_type") == "publisher").Select(p => p.Str("name")).FirstOrDefault()
                        ?? publishers.Where(p => p.Str("publisher_type") != "imprint").Select(p => p.Str("name")).FirstOrDefault();
        var imprint = publishers.Where(p => p.Str("publisher_type") == "imprint").Select(p => p.Str("name")).FirstOrDefault();

        return (publisher, imprint);
    }

    private static List<string>? Staff(JsonElement edition, string role)
    {
        if (edition.ValueKind != JsonValueKind.Object) return null;

        var names = edition.Arr("staff").Where(s => s.Str("role_type") == role).Select(StaffName).Distinct().ToList();

        return names.Count == 0 ? null : names;
    }

    /// <summary>
    /// A person's name as English releases print it. RanobeDB gives a name written in Japanese (or another
    /// family-name-first language) in Latin letters with the family name first ("Ainana Hiro"); English covers put the
    /// given name first ("Hiro Ainana"), so a two-part romanised name is turned round. A name already in Latin letters
    /// (e.g. a translator's) is kept as it is. The editors have a button to swap it back.
    /// </summary>
    private static string StaffName(JsonElement staff)
    {
        var romaji = staff.Str("romaji");
        if (romaji == null) return staff.Str("name") ?? "?";

        var parts = romaji.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 ? $"{parts[1]} {parts[0]}" : romaji;
    }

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

    /// <summary>
    /// Description as plain text: Markdown links become their text, and the closing credit line RanobeDB adds
    /// (e.g. "[From Yen Press]") is dropped; where the text came from is kept in the book's record instead
    /// </summary>
    private static string? Clean(string? text)
    {
        if (text == null) return null;
        var plain = MarkdownLink().Replace(text, "$1").Trim();
        return CreditLine().Replace(plain, string.Empty).Trim();
    }

    [GeneratedRegex(@"\s*\[(From|Source:?)\s[^\[\]]+\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CreditLine();
}
