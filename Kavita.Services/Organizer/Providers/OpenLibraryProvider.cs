using System;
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
/// Kavita-mod: Open Library (https://openlibrary.org), the Internet Archive's free book catalogue. No key; anonymous
/// clients are asked to stay at about one request a second.
/// </summary>
/// <remarks>
/// Open Library keeps a work (the book itself) apart from its editions (one publisher's release, with ISBN). A text
/// search finds works; an ISBN finds the exact edition, which is what carries publisher, date and ISBN.
/// </remarks>
public partial class OpenLibraryProvider : IMetadataProvider
{
    private const string Site = "https://openlibrary.org";
    private static readonly PoliteHttp Http = new(TimeSpan.FromMilliseconds(1100));

    /// <summary>MARC language codes that differ from ISO 639-2/T, which .NET knows</summary>
    private static readonly Dictionary<string, string> BibliographicCodes = new()
    {
        ["fre"] = "fr", ["ger"] = "de", ["chi"] = "zh", ["dut"] = "nl", ["cze"] = "cs", ["gre"] = "el",
        ["per"] = "fa", ["rum"] = "ro", ["slo"] = "sk", ["wel"] = "cy", ["arm"] = "hy", ["baq"] = "eu",
        ["bur"] = "my", ["geo"] = "ka", ["ice"] = "is", ["mac"] = "mk", ["mao"] = "mi", ["may"] = "ms", ["alb"] = "sq",
    };

    public MetadataProviderDto Info { get; } = new()
    {
        Id = "openlibrary", Name = "Open Library", SupportsIsbn = true,
        Description = "General books; search by ISBN for the exact edition and publisher",
    };

    [GeneratedRegex(@"\b(1[5-9]\d\d|20\d\d)\b")]
    private static partial Regex Year();

    public async Task<IList<MetadataCandidateDto>> SearchAsync(MetadataSearchDto search, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(search.Isbn))
        {
            var digits = new string(search.Isbn.Where(char.IsLetterOrDigit).ToArray());
            using var edition = await Http.GetJsonAsync($"{Site}/isbn/{Uri.EscapeDataString(digits)}.json", ct);
            if (edition == null) return [];

            var e = edition.RootElement;
            var key = Key(e.Str("key"));
            if (key == null) return [];

            return
            [
                new MetadataCandidateDto
                {
                    Provider = Info.Id, ProviderId = key, Title = FullTitle(e) ?? "?",
                    Year = YearOf(e.Str("publish_date")), CoverUrl = Cover(e.Arr("covers").Select(c => c.GetInt32()).FirstOrDefault(c => c > 0)),
                    Note = $"Edition: {e.Arr("publishers").Select(p => p.GetString()).FirstOrDefault()} {e.Str("publish_date")}".Trim(),
                },
            ];
        }
        if (string.IsNullOrWhiteSpace(search.Query)) return [];

        var fields = "key,title,author_name,first_publish_year,cover_i,edition_count";
        using var found = await Http.GetJsonAsync(
            $"{Site}/search.json?q={Uri.EscapeDataString(search.Query)}&fields={fields}&limit=15", ct);
        if (found == null) return [];

        return found.RootElement.Arr("docs").Select(d => new MetadataCandidateDto
        {
            Provider = Info.Id,
            ProviderId = Key(d.Str("key")) ?? "?",
            Title = d.Str("title") ?? "?",
            Authors = string.Join(", ", d.Arr("author_name").Select(a => a.GetString()).Take(3)),
            Year = d.Int("first_publish_year"),
            CoverUrl = Cover(d.Int("cover_i") ?? 0),
            Note = $"Work, {d.Int("edition_count") ?? 0} editions",
        }).Where(c => c.ProviderId != "?").ToList();
    }

    public async Task<MetadataMatchDto?> GetDetailsAsync(MetadataDetailsRequestDto request, CancellationToken ct = default)
    {
        var id = request.ProviderId;
        var isEdition = id.EndsWith('M');
        var notes = new List<string>();

        using var first = await Http.GetJsonAsync($"{Site}/{(isEdition ? "books" : "works")}/{Uri.EscapeDataString(id)}.json", ct);
        if (first == null) return null;

        var edition = isEdition ? first.RootElement : default;
        JsonDocument? workDoc = null;
        try
        {
            JsonElement work;
            if (isEdition)
            {
                var workKey = edition.Arr("works").Select(w => w.Str("key")).FirstOrDefault();
                workDoc = workKey == null ? null : await Http.GetJsonAsync($"{Site}{workKey}.json", ct);
                work = workDoc?.RootElement ?? default;
            }
            else
            {
                work = first.RootElement;
                notes.Add("This is the work, not a specific edition: search by ISBN for the publisher and ISBN");
            }

            var authorKeys = (isEdition ? edition.Arr("authors").Select(a => a.Str("key")) : [])
                .Concat(work.Arr("authors").Select(a => a.Prop("author").Str("key")))
                .Where(k => k != null).Distinct().Take(4).ToList();
            var writers = new List<string>();
            foreach (var authorKey in authorKeys)
            {
                using var author = await Http.GetJsonAsync($"{Site}{authorKey}.json", ct);
                var name = author?.RootElement.Str("name");
                if (name != null) writers.Add(name);
            }

            var subjects = work.Arr("subjects").Select(s => s.GetString()!)
                .Where(s => s.Length <= 30 && !s.Contains("--") && !s.Contains("Fiction,", StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var genres = subjects.Take(5).ToList();
            // The rest of Open Library's subjects are tags; people and places named in it are characters and locations
            var tags = subjects.Skip(5).Take(20).ToList();
            static List<string>? Strings(JsonElement e, string name, int max)
            {
                var list = e.Arr(name).Select(s => s.ValueKind == JsonValueKind.String ? s.GetString() : null)
                    .OfType<string>().Where(s => s.Length <= 60).Distinct().Take(max).ToList();
                return list.Count > 0 ? list : null;
            }

            // Contributors with their roles (translator, illustrator, …), when the edition lists them
            List<string>? Contributors(params string[] roles)
            {
                if (!isEdition) return null;
                var names = edition.Arr("contributors")
                    .Where(c => roles.Any(r => (c.Str("role") ?? string.Empty).Contains(r, StringComparison.OrdinalIgnoreCase)))
                    .Select(c => c.Str("name")).OfType<string>().Distinct().ToList();
                return names.Count > 0 ? names : null;
            }

            // Its ids here and elsewhere
            var identifiers = new Dictionary<string, string>();
            if (isEdition) identifiers["openlibrary"] = id;
            if (Key(work.Str("key")) is { } workId) identifiers["openlibrary-work"] = workId;
            if (isEdition)
            {
                foreach (var (name, key) in new[] { ("goodreads", "goodreads"), ("librarything", "librarything") })
                {
                    if (edition.Prop("identifiers").Arr(key).Select(v => v.GetString()).FirstOrDefault() is { } value) identifiers[name] = value;
                }
                if (edition.Arr("oclc_numbers").Select(v => v.GetString()).FirstOrDefault() is { } oclc) identifiers["oclc"] = oclc;
                if (edition.Arr("lccn").Select(v => v.GetString()).FirstOrDefault() is { } lccn) identifiers["lccn"] = lccn;
            }
            var physical = isEdition ? edition.Str("physical_format") : null;

            return new MetadataMatchDto
            {
                Provider = Info.Id,
                ProviderId = id,
                ProviderUrl = $"{Site}/{(isEdition ? "books" : "works")}/{id}",
                CoverUrl = Cover((isEdition ? edition : work).Arr("covers").Select(c => c.GetInt32()).FirstOrDefault(c => c > 0)),
                Notes = notes,
                Metadata = new BookMetadata
                {
                    Title = isEdition ? FullTitle(edition) : FullTitle(work),
                    Writers = writers.Count == 0 ? null : writers,
                    Publisher = isEdition ? edition.Arr("publishers").Select(p => p.GetString()).FirstOrDefault() : null,
                    Language = isEdition ? Language(edition.Arr("languages").Select(l => l.Str("key")).FirstOrDefault()) : null,
                    ReleaseDate = isEdition ? DateOf(edition.Str("publish_date")) : YearOf(work.Str("first_publish_date"))?.ToString(CultureInfo.InvariantCulture),
                    Summary = Description(isEdition ? edition : default) ?? Description(work),
                    Isbn = isEdition ? edition.Arr("isbn_13").Concat(edition.Arr("isbn_10")).Select(i => i.GetString()).FirstOrDefault() : null,
                    Genres = genres.Count == 0 ? null : genres,
                    Tags = tags.Count == 0 ? null : tags,
                    Characters = Strings(work, "subject_people", 25),
                    Locations = Strings(work, "subject_places", 25),
                    Translators = Contributors("Translat"),
                    Illustrators = Contributors("Illustrat", "Artist"),
                    Editors = Contributors("Editor"),
                    PageCount = isEdition ? edition.Int("number_of_pages") : null,
                    ReleaseFormat = physical == null ? null
                        : physical.Contains("book", StringComparison.OrdinalIgnoreCase) && physical.StartsWith('e') || physical.Contains("electronic", StringComparison.OrdinalIgnoreCase)
                            ? "digital" : "print",
                    OriginalTitle = isEdition ? edition.Str("translation_of") : null,
                    Identifiers = identifiers.Count > 0 ? identifiers : null,
                },
            };
        }
        finally
        {
            workDoc?.Dispose();
        }
    }

    private static string? Key(string? key) => key?.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

    private static string? FullTitle(JsonElement e)
    {
        var title = e.Str("title");
        var subtitle = e.Str("subtitle");

        return subtitle == null ? title : $"{title}: {subtitle}";
    }

    private static string? Cover(int id) => id > 0 ? $"https://covers.openlibrary.org/b/id/{id}-M.jpg" : null;

    /// <summary>
    /// Descriptions are either a string or { "value": "..." }
    /// </summary>
    private static string? Description(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("description", out var d)) return null;

        var text = d.ValueKind == JsonValueKind.String ? d.GetString() : d.Str("value");

        return string.IsNullOrWhiteSpace(text) ? null : text.Replace("\r\n", "\n").Trim();
    }

    private static int? YearOf(string? date)
    {
        var match = date == null ? null : Year().Match(date);

        return match is { Success: true } ? int.Parse(match.Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Open Library dates are free text ("2003", "June 2003", "Jun 01, 2003"); keep as much as can be read
    /// </summary>
    private static string? DateOf(string? date)
    {
        if (string.IsNullOrWhiteSpace(date)) return null;
        if (DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var full) && Regex.IsMatch(date, @"\d{1,2},?\s+\d{4}|\d{4}-\d{2}-\d{2}"))
        {
            return full.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return YearOf(date)?.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// "/languages/eng" → "en"
    /// </summary>
    private static string? Language(string? key)
    {
        var code = Key(key);
        if (code == null) return null;
        if (BibliographicCodes.TryGetValue(code, out var mapped)) return mapped;

        var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
            .FirstOrDefault(c => c.ThreeLetterISOLanguageName == code);

        return culture?.TwoLetterISOLanguageName ?? code;
    }
}
