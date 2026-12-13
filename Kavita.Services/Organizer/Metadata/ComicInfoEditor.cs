using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: edits or creates a ComicInfo.xml (Anansi ComicInfo schema). Only the fields asked for are touched;
/// elements this editor does not know about are kept. New elements go in the schema's order.
/// </summary>
public static class ComicInfoEditor
{
    /// <summary>
    /// Element order from the ComicInfo v2.0 schema (with v2.1's GTIN), used to place new elements
    /// </summary>
    private static readonly string[] SchemaOrder =
    [
        "Title", "Series", "Number", "Count", "Volume", "AlternateSeries", "AlternateNumber", "AlternateCount",
        "Summary", "Notes", "Year", "Month", "Day", "Writer", "Penciller", "Inker", "Colorist", "Letterer",
        "CoverArtist", "Editor", "Translator", "Publisher", "Imprint", "Genre", "Tags", "Web", "PageCount",
        "LanguageISO", "Format", "BlackAndWhite", "Manga", "Characters", "Teams", "Locations", "ScanInformation",
        "StoryArc", "StoryArcNumber", "SeriesGroup", "AgeRating", "Pages", "CommunityRating", "MainCharacterOrTeam",
        "Review", "GTIN",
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
        Set(root, indent, "Number", metadata.Number);
        Set(root, indent, "Volume", metadata.Volume);
        Set(root, indent, "Summary", metadata.Summary);
        SetDate(root, indent, metadata.ReleaseDate);
        Set(root, indent, "Writer", Join(metadata.Writers, ", "));
        Set(root, indent, "Translator", Join(metadata.Translators, ", "));
        Set(root, indent, "Publisher", metadata.Publisher);
        Set(root, indent, "Genre", Join(metadata.Genres, ","));
        Set(root, indent, "LanguageISO", metadata.Language);
        Set(root, indent, "GTIN", NormalizeIsbn(metadata.Isbn));

        return XmlEditing.Save(doc);
    }

    private static string? Join(IList<string>? values, string separator)
    {
        if (values == null) return null;

        return string.Join(separator, values.Where(v => !XmlEditing.IsBlank(v)).Select(XmlEditing.Clean).Distinct());
    }

    private static string? NormalizeIsbn(string? isbn)
    {
        if (isbn == null) return null;

        var normalized = new string(isbn.Where(ch => char.IsDigit(ch) || ch is 'X' or 'x').ToArray()).ToUpperInvariant();
        if (normalized.Length != 0 && normalized.Length != 10 && normalized.Length != 13)
        {
            throw new ArgumentException($"ISBN '{isbn}' must have 10 or 13 digits");
        }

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
