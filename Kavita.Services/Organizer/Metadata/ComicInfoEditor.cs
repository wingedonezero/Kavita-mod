using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: edits or creates a ComicInfo.xml (Anansi ComicInfo schema v2.0, with v2.1's Translator, Tags,
/// StoryArcNumber and GTIN, and Kavita's LocalizedSeries and SeriesSort). Only the fields asked for are touched;
/// elements this editor does not know about are kept. New elements go in the schema's order. Values are written the
/// way other readers (Komga, ComicTagger, YACReader) expect: whole-number Volume and Count, comma-separated lists with
/// no commas inside a name, space-separated Web links, ISBN-13 in GTIN, and only the schema's AgeRating values.
/// </summary>
public static class ComicInfoEditor
{
    /// <summary>
    /// Element order from the ComicInfo v2.0 schema (with v2.1's GTIN), used to place new elements
    /// </summary>
    private static readonly string[] SchemaOrder =
    [
        "Title", "Series", "LocalizedSeries", "SeriesSort", "Number", "Count", "Volume", "AlternateSeries", "AlternateNumber", "AlternateCount",
        "Summary", "Notes", "Year", "Month", "Day", "Writer", "Penciller", "Inker", "Colorist", "Letterer",
        "CoverArtist", "Editor", "Translator", "Publisher", "Imprint", "Genre", "Tags", "Web", "PageCount",
        "LanguageISO", "Format", "BlackAndWhite", "Manga", "Characters", "Teams", "Locations", "ScanInformation",
        "StoryArc", "StoryArcNumber", "SeriesGroup", "AgeRating", "Pages", "CommunityRating", "MainCharacterOrTeam",
        "Review", "GTIN",
    ];

    /// <summary>The AgeRating values the schema allows</summary>
    private static readonly string[] AgeRatings =
    [
        "Unknown", "Adults Only 18+", "Early Childhood", "Everyone", "Everyone 10+", "G", "Kids to Adults", "M",
        "MA15+", "Mature 17+", "PG", "R18+", "Rating Pending", "Teen", "X18+",
    ];

    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private static readonly XNamespace Xsd = "http://www.w3.org/2001/XMLSchema";

    /// <param name="existing">The current ComicInfo.xml, or null to create one</param>
    public static byte[] Apply(byte[]? existing, BookMetadata metadata)
    {
        var doc = existing != null
            ? XmlEditing.Load(existing)
            : new XDocument(new XDeclaration("1.0", "utf-8", null),
                new XElement("ComicInfo",
                    new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "xsd", Xsd.NamespaceName),
                    new XText("\n")));
        var root = doc.Root ?? throw new InvalidOperationException("ComicInfo.xml is empty");
        if (!XmlEditing.NameIs(root, "ComicInfo")) throw new InvalidOperationException("The root element is not <ComicInfo>");

        var indent = XmlEditing.ChildIndent(root, "\n  ");

        Set(root, indent, "Title", metadata.Title);
        Set(root, indent, "Series", metadata.Series);
        Set(root, indent, "LocalizedSeries", metadata.LocalizedSeries);
        Set(root, indent, "SeriesSort", metadata.SeriesSort);
        Set(root, indent, "Number", metadata.Number);
        Set(root, indent, "Count", metadata.Count is > 0 ? metadata.Count.Value.ToString(CultureInfo.InvariantCulture) : null);
        Set(root, indent, "Volume", WholeNumber(metadata.Volume));
        Set(root, indent, "Summary", metadata.Summary);
        SetDate(root, indent, metadata.ReleaseDate);
        Set(root, indent, "Writer", People(metadata.Writers));
        // ComicInfo's Penciller is the artist; a light novel's or manga's illustrator goes there
        Set(root, indent, "Penciller", People(Merge(metadata.Pencillers, metadata.Illustrators)));
        Set(root, indent, "Inker", People(metadata.Inkers));
        Set(root, indent, "Colorist", People(metadata.Colorists));
        Set(root, indent, "Letterer", People(metadata.Letterers));
        Set(root, indent, "CoverArtist", People(metadata.CoverArtists));
        Set(root, indent, "Editor", People(metadata.Editors));
        Set(root, indent, "Translator", People(metadata.Translators));
        Set(root, indent, "Publisher", metadata.Publisher);
        Set(root, indent, "Imprint", metadata.Imprint);
        Set(root, indent, "Genre", People(metadata.Genres));
        Set(root, indent, "Tags", People(metadata.Tags));
        Set(root, indent, "Web", Links(ProviderLinks.AllLinks(metadata.WebLinks, metadata.Identifiers)));
        Set(root, indent, "LanguageISO", metadata.Language);
        Set(root, indent, "Characters", People(metadata.Characters));
        Set(root, indent, "Teams", People(metadata.Teams));
        Set(root, indent, "Locations", People(metadata.Locations));
        Set(root, indent, "StoryArc", metadata.StoryArc);
        Set(root, indent, "StoryArcNumber", metadata.StoryArcNumber);
        Set(root, indent, "Manga", Manga(metadata.ReadingDirection, metadata.SeriesType));
        Set(root, indent, "AgeRating", AgeRating(metadata.AgeRating));
        Set(root, indent, "CommunityRating", metadata.Rating is >= 0 and <= 100
            ? Math.Round(metadata.Rating.Value / 20, 1).ToString("0.0", CultureInfo.InvariantCulture)
            : null);
        Set(root, indent, "GTIN", ToIsbn13(NormalizeIsbn(metadata.Isbn)));

        return XmlEditing.Save(doc);
    }

    /// <summary>
    /// ComicInfo's Manga field: right-to-left reading, a manga-style book read left to right, or a Western comic.
    /// Unknown (e.g. a novel) leaves the file as it is.
    /// </summary>
    internal static string? Manga(string? readingDirection, string? seriesType)
    {
        if (string.Equals(readingDirection, "rtl", StringComparison.OrdinalIgnoreCase)) return "YesAndRightToLeft";

        return seriesType?.ToLowerInvariant() switch
        {
            "manga" or "manhwa" or "manhua" or "webtoon" or "oel" => "Yes",
            "comic" => "No",
            _ => null,
        };
    }

    /// <summary>
    /// A comma-separated list; a comma inside one name would split it into two, so it is dropped
    /// </summary>
    private static string? People(IList<string>? values)
    {
        if (values == null) return null;

        return string.Join(", ", values.Where(v => !XmlEditing.IsBlank(v))
            .Select(v => XmlEditing.Clean(v.Replace(',', ' ')).Replace("  ", " ").Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Both lists in one, each name once (an illustrator also listed as penciller is written once)</summary>
    private static IList<string>? Merge(IList<string>? first, IList<string>? second) =>
        first == null && second == null ? null : (first ?? []).Concat(second ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Web links are space-separated; a space inside a link is percent-encoded</summary>
    private static string? Links(IList<string>? links) =>
        links == null ? null : string.Join(" ", links.Select(l => l.Trim().Replace(" ", "%20")));

    /// <summary>The schema's Volume is a whole number; "2.0" becomes "2", and a half volume is left out of the file</summary>
    private static string? WholeNumber(string? volume)
    {
        if (volume == null) return null;
        if (XmlEditing.IsBlank(volume)) return string.Empty;

        return decimal.TryParse(volume.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) &&
               number == decimal.Truncate(number) && number >= 0
            ? decimal.Truncate(number).ToString(CultureInfo.InvariantCulture)
            : string.Empty;
    }

    private static string? AgeRating(string? rating)
    {
        if (rating == null) return null;
        if (XmlEditing.IsBlank(rating)) return string.Empty;

        return AgeRatings.FirstOrDefault(r => r.Equals(rating.Trim(), StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
    }

    /// <summary>GTIN holds 13 digits; an ISBN-10 becomes its 978-prefixed ISBN-13</summary>
    private static string? ToIsbn13(string? isbn)
    {
        if (isbn is not { Length: 10 }) return isbn;

        var body = "978" + isbn[..9];
        var sum = body.Select((ch, i) => (ch - '0') * (i % 2 == 0 ? 1 : 3)).Sum();

        return body + ((10 - sum % 10) % 10).ToString(CultureInfo.InvariantCulture);
    }

    private static string? NormalizeIsbn(string? isbn)
    {
        if (isbn == null) return null;

        // GTIN holds any trade number: an ISBN, or a comic's UPC (12 digits, or 17 with its add-on), EAN-8, GTIN-14
        var normalized = new string(isbn.Where(ch => char.IsDigit(ch) || ch is 'X' or 'x').ToArray()).ToUpperInvariant();
        if (normalized.Length == 0) return XmlEditing.IsBlank(isbn) ? string.Empty : null; // not a number at all: left as it is
        if (normalized.Contains('X') && normalized.Length != 10) return null;

        return normalized;
    }

    private static void SetDate(XElement root, string indent, string? date)
    {
        if (date == null) return;

        var parts = XmlEditing.IsBlank(date) ? [] : date.Trim().Split('-');
        if (parts.Length > 3 || parts.Any(p => !int.TryParse(p, out _)))
        {
            throw new ArgumentException($"Release date '{date}' must be yyyy, yyyy-MM or yyyy-MM-dd");
        }

        Set(root, indent, "Year", parts.Length > 0 ? int.Parse(parts[0]).ToString() : string.Empty);
        Set(root, indent, "Month", parts.Length > 1 ? int.Parse(parts[1]).ToString() : string.Empty);
        Set(root, indent, "Day", parts.Length > 2 ? int.Parse(parts[2]).ToString() : string.Empty);
    }

    /// <summary>
    /// Null leaves the element alone; empty removes it; anything else sets it, adding it in schema order if missing
    /// </summary>
    private static void Set(XElement root, string indent, string name, string? value)
    {
        if (value == null) return;

        var existing = root.Elements().Where(e => XmlEditing.NameIs(e, name)).ToList();
        if (XmlEditing.IsBlank(value))
        {
            existing.ForEach(XmlEditing.Remove);
            return;
        }

        if (existing.Count > 0)
        {
            existing[0].Value = XmlEditing.Clean(value);
            existing.Skip(1).ToList().ForEach(XmlEditing.Remove);
            return;
        }

        var element = new XElement(root.Name.Namespace + name, XmlEditing.Clean(value));
        var position = Array.IndexOf(SchemaOrder, name);
        var anchor = root.Elements().FirstOrDefault(e => Array.IndexOf(SchemaOrder, e.Name.LocalName) > position);
        if (anchor != null)
        {
            XmlEditing.InsertBefore(anchor, element, indent);
            return;
        }

        XmlEditing.Append(root, element, indent);
    }
}
