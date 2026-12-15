using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: reads the details a book file itself carries, in the record's terms, and says which of the record's
/// fields that format can hold (see FIELDS.md). Reads only; never changes a file.
/// </summary>
/// <remarks>
/// It reads the forms the organizer's writers produce (and the common ones from other tools): EPUB 3 refinements and
/// EPUB 2 opf: attributes, calibre:series, and ComicInfo. EPUB has one subject list, so it comes back as both genres
/// and tags.
/// </remarks>
public static class BookMetadataReader
{
    private const string DcNs = "http://purl.org/dc/elements/1.1/";
    private const string OpfNs = "http://www.idpf.org/2007/opf";

    public const string Epub3 = "EPUB 3";
    public const string Epub2 = "EPUB 2";
    public const string ComicInfo = "ComicInfo";

    private static readonly string[] EpubFields =
    [
        "title", "titleSort", "series", "volume", "number", "writers", "translators", "illustrators", "coverArtists",
        "editors", "publisher", "language", "releaseDate", "summary", "isbn", "genres", "tags", "identifiers",
    ];

    /// <summary>Which record fields each format can hold, by the names the editor uses</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Holds = new Dictionary<string, IReadOnlyList<string>>
    {
        [Epub3] = [.. EpubFields, "localizedSeries", "originalTitle", "originalLanguage"],
        [Epub2] = EpubFields,
        [ComicInfo] =
        [
            "title", "series", "localizedSeries", "seriesSort", "number", "count", "volume", "summary", "releaseDate",
            "writers", "illustrators", "pencillers", "inkers", "colorists", "letterers", "coverArtists", "editors",
            "translators", "publisher", "imprint", "genres", "tags", "webLinks", "language", "characters", "teams",
            "locations", "storyArc", "storyArcNumber", "ageRating", "rating", "readingDirection", "seriesType", "isbn",
        ],
    };

    /// <summary>
    /// The format, what the file says now (null when it says nothing or cannot be read), and the fields it can hold
    /// </summary>
    public static FileDetailsDto Read(string path)
    {
        var read = ReadAll(path);
        if (read.Current is not { } m) return read;

        // A sort name that only moves the article is worked out from the name; kept as a value it would outlive a rename
        return read with
        {
            Current = m with
            {
                TitleSort = m.TitleSort == SortNames.For(m.Title, m.Language) ? null : m.TitleSort,
                SeriesSort = m.SeriesSort == SortNames.For(m.Series, m.Language) ? null : m.SeriesSort,
            },
        };
    }

    private static FileDetailsDto ReadAll(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (ArchiveConverter.NeedsConversion(path))
        {
            return new FileDetailsDto
            {
                Format = extension.TrimStart('.').ToUpperInvariant(),
                Note = "This format cannot hold details; in Import it is repacked as CBZ (ComicInfo) on Apply",
            };
        }
        if (extension == ".pdf") return new FileDetailsDto { Format = "PDF", Note = "Writing PDF details is not built yet" };

        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry("META-INF/container.xml") != null) return ReadEpub(zip);
            if (extension is ".cbz" or ".zip") return ReadComicInfo(zip);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return new FileDetailsDto { Format = extension.TrimStart('.').ToUpperInvariant(), Note = $"Could not read the file's details: {ex.Message}" };
        }

        return new FileDetailsDto { Format = extension.TrimStart('.').ToUpperInvariant(), Note = "This format cannot hold details" };
    }

    private static XDocument? Load(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName);
        if (entry == null) return null;

        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static FileDetailsDto ReadEpub(ZipArchive zip)
    {
        var container = Load(zip, "META-INF/container.xml");
        var opfPath = container?.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value?.TrimStart('/');
        var opf = opfPath == null ? null : Load(zip, opfPath);
        var package = opf?.Root;
        if (package == null) return new FileDetailsDto { Format = Epub2, Holds = Holds[Epub2], Note = "The EPUB has no package document" };

        var format = (package.Attribute("version")?.Value ?? "2").StartsWith('3') ? Epub3 : Epub2;
        var metadata = package.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata");
        if (metadata == null) return new FileDetailsDto { Format = format, Holds = Holds[format] };

        var dc = metadata.Elements().Where(e => e.Name.NamespaceName == DcNs).ToList();
        var metas = metadata.Elements().Where(e => e.Name.LocalName == "meta").ToList();
        string? Refine(XElement? target, string property, out XElement? found)
        {
            found = null;
            var id = target?.Attribute("id")?.Value;
            if (id == null) return null;
            found = metas.FirstOrDefault(m => m.Attribute("refines")?.Value == "#" + id && m.Attribute("property")?.Value == property);
            return Blank(found?.Value);
        }
        string? Meta(string name) => Blank(metas.FirstOrDefault(m => m.Attribute("name")?.Value == name)?.Attribute("content")?.Value);

        var titles = dc.Where(e => e.Name.LocalName == "title").ToList();
        var title = titles.FirstOrDefault(t => Refine(t, "title-type", out _) == "main") ?? titles.FirstOrDefault();
        var originalTitle = Refine(title, "alternate-script", out var titleScript);

        // People with their roles: an EPUB 3 refinement, else EPUB 2's opf:role; a creator with none is a writer
        var people = new Dictionary<string, List<string>>();
        foreach (var person in dc.Where(e => e.Name.LocalName is "creator" or "contributor"))
        {
            var role = Refine(person, "role", out _) ?? person.Attribute(XName.Get("role", OpfNs))?.Value
                       ?? (person.Name.LocalName == "creator" ? "aut" : null);
            var name = Blank(person.Value);
            if (role == null || name == null) continue;
            if (!people.TryGetValue(role, out var list)) people[role] = list = [];
            if (!list.Contains(name)) list.Add(name);
        }
        IList<string>? Role(params string[] roles)
        {
            var names = roles.SelectMany(r => people.TryGetValue(r, out var l) ? l : []).Distinct().ToList();
            return names.Count > 0 ? names : null;
        }

        // Series: EPUB 3's collection, else calibre's
        var collection = metas.FirstOrDefault(m => m.Attribute("property")?.Value == "belongs-to-collection");
        var series = Blank(collection?.Value) ?? Meta("calibre:series");
        var position = Refine(collection, "group-position", out _) ?? Meta("calibre:series_index");

        // Identifiers: the ISBN, and "source:id" (or opf:scheme) ids at outside sources
        string? isbn = null;
        var ids = new Dictionary<string, string>();
        foreach (var identifier in dc.Where(e => e.Name.LocalName == "identifier"))
        {
            var value = Blank(identifier.Value);
            if (value == null) continue;
            var scheme = identifier.Attribute(XName.Get("scheme", OpfNs))?.Value;
            if (value.StartsWith("urn:isbn:", StringComparison.OrdinalIgnoreCase)) isbn ??= value[9..];
            else if (string.Equals(scheme, "ISBN", StringComparison.OrdinalIgnoreCase)) isbn ??= value;
            else if (value.StartsWith("isbn:", StringComparison.OrdinalIgnoreCase)) isbn ??= value[5..];
            else if (scheme != null && !scheme.Equals("uuid", StringComparison.OrdinalIgnoreCase)) ids.TryAdd(scheme.ToLowerInvariant(), value);
            else if (value.IndexOf(':') is > 0 and var colon && !value.StartsWith("urn:", StringComparison.OrdinalIgnoreCase) &&
                     !value.Contains("//", StringComparison.Ordinal))
            {
                ids.TryAdd(value[..colon].ToLowerInvariant(), value[(colon + 1)..]);
            }
        }
        // The package's own id ("uuid:…") is not an id at an outside source
        ids.Remove("uuid");

        var subjects = dc.Where(e => e.Name.LocalName == "subject").Select(e => Blank(e.Value)).OfType<string>().Distinct().ToList();
        // The publication date: not a "modification" or "creation" date (EPUB 2 marks them with opf:event)
        var dates = dc.Where(e => e.Name.LocalName == "date").ToList();
        string? Event(XElement e) => e.Attribute(XName.Get("event", OpfNs))?.Value?.ToLowerInvariant();
        var date = Date((dates.FirstOrDefault(e => Event(e) == "publication")
                         ?? dates.FirstOrDefault(e => Event(e) == null)
                         ?? dates.FirstOrDefault(e => Event(e) == "original-publication"))?.Value);

        return new FileDetailsDto
        {
            Format = format,
            Holds = Holds[format],
            Current = new BookMetadata
            {
                Title = Blank(title?.Value),
                TitleSort = Refine(title, "file-as", out _) ?? Meta("calibre:title_sort"),
                OriginalTitle = originalTitle,
                OriginalLanguage = originalTitle != null ? titleScript?.Attribute(XNamespace.Xml + "lang")?.Value : null,
                Series = series,
                LocalizedSeries = Refine(collection, "alternate-script", out _),
                Volume = position,
                Writers = Role("aut"),
                Translators = Role("trl"),
                Illustrators = Role("ill", "art"),
                CoverArtists = Role("cov"),
                Editors = Role("edt"),
                Publisher = Blank(dc.FirstOrDefault(e => e.Name.LocalName == "publisher")?.Value),
                Language = Blank(dc.FirstOrDefault(e => e.Name.LocalName == "language")?.Value),
                ReleaseDate = date,
                Summary = Blank(dc.FirstOrDefault(e => e.Name.LocalName == "description")?.Value),
                Isbn = isbn,
                Genres = subjects.Count > 0 ? subjects : null,
                Tags = subjects.Count > 0 ? subjects : null,
                Identifiers = ids.Count > 0 ? ids : null,
            },
        };
    }

    private static FileDetailsDto ReadComicInfo(ZipArchive zip)
    {
        var entry = zip.Entries
            .Where(e => e.Name.Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName.Count(ch => ch == '/'))
            .FirstOrDefault();
        if (entry == null) return new FileDetailsDto { Format = ComicInfo, Holds = Holds[ComicInfo] };

        XDocument doc;
        using (var stream = entry.Open()) doc = XDocument.Load(stream);
        var root = doc.Root!;
        string? Get(string name) => Blank(root.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value);
        IList<string>? List(string name, char separator = ',')
        {
            var values = Get(name)?.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
            return values is { Count: > 0 } ? values : null;
        }

        // Year, Month and Day as numbers: an odd year ("1950?") gives its year, an odd month or day is left out, and
        // ComicInfo's -1 (unknown) means no date
        var yearText = Get("Year");
        int? year = int.TryParse(yearText, out var y) ? y : int.TryParse(Date(yearText), out var fromText) ? fromText : null;
        if (year is < 1000 or > 9999) year = null;
        int? month = int.TryParse(Get("Month"), out var mo) && mo is >= 1 and <= 12 ? mo : null;
        int? day = month != null && int.TryParse(Get("Day"), out var d) && d is >= 1 and <= 31 ? d : null;
        var date = year == null ? null
            : month == null ? year.Value.ToString(CultureInfo.InvariantCulture)
            : day == null ? $"{year:D4}-{month:D2}"
            : $"{year:D4}-{month:D2}-{day:D2}";
        var pencillers = List("Penciller");
        var manga = Get("Manga");

        return new FileDetailsDto
        {
            Format = ComicInfo,
            Holds = Holds[ComicInfo],
            Current = new BookMetadata
            {
                Title = Get("Title"),
                Series = Get("Series"),
                LocalizedSeries = Get("LocalizedSeries"),
                SeriesSort = Get("SeriesSort"),
                Number = Get("Number"),
                Count = int.TryParse(Get("Count"), out var count) && count > 0 ? count : null,
                Volume = Get("Volume"),
                Summary = Get("Summary"),
                ReleaseDate = date,
                Writers = List("Writer"),
                // ComicInfo has one artist list: a light novel's illustrators are written there too
                Pencillers = pencillers,
                Illustrators = pencillers,
                Inkers = List("Inker"),
                Colorists = List("Colorist"),
                Letterers = List("Letterer"),
                CoverArtists = List("CoverArtist"),
                Editors = List("Editor"),
                Translators = List("Translator"),
                Publisher = Get("Publisher"),
                Imprint = Get("Imprint"),
                Genres = List("Genre"),
                Tags = List("Tags"),
                WebLinks = List("Web", ' '),
                Language = Get("LanguageISO"),
                Characters = List("Characters"),
                Teams = List("Teams"),
                Locations = List("Locations"),
                StoryArc = Get("StoryArc"),
                StoryArcNumber = Get("StoryArcNumber"),
                AgeRating = Get("AgeRating"),
                Rating = double.TryParse(Get("CommunityRating"), NumberStyles.Float, CultureInfo.InvariantCulture, out var stars)
                    ? Math.Round(stars * 20, 1) : null,
                ReadingDirection = manga == "YesAndRightToLeft" ? "rtl" : null,
                SeriesType = manga switch { "No" => "comic", _ => null },
                Isbn = Get("GTIN"),
            },
        };
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// A date as "yyyy", "yyyy-MM" or "yyyy-MM-dd", whatever form the file wrote it in ("2017-01-31T00:00:00Z",
    /// "January 31, 2017", "2017"); just the year when that is all that can be read; null when not even that
    /// </summary>
    internal static string? Date(string? text)
    {
        text = Blank(text);
        if (text == null) return null;

        var iso = System.Text.RegularExpressions.Regex.Match(text, @"^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?");
        if (iso.Success) return iso.Value;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var parsed) &&
            System.Text.RegularExpressions.Regex.IsMatch(text, @"\b\d{1,2}\b.*\b\d{4}\b|\b\d{4}\b.*\b\d{1,2}\b"))
        {
            return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        var year = System.Text.RegularExpressions.Regex.Match(text, @"\b(1[5-9]\d{2}|20\d{2})\b");
        return year.Success ? year.Value : null;
    }
}
