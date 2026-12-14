using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: edits the metadata in an EPUB's OPF package document. Only the fields asked for are touched; every
/// other element, attribute, comment and namespace prefix is kept as written, and the package's unique
/// identifier is never changed. EPUB 3 gets the standard forms (belongs-to-collection, role refinements,
/// alternate-script, dcterms:modified); EPUB 2 gets the opf: attribute forms. The calibre:series metas are written
/// for both, since many readers only know those.
/// </summary>
/// <remarks>
/// Writers are dc:creator; translators, illustrators, cover artists and editors are dc:contributor with their role,
/// since KOReader, Calibre and Calibre-Web show every dc:creator as an author. Genres and tags both go in dc:subject
/// (EPUB has one list). Ids at outside sources go in dc:identifier as "source:id" (EPUB 3) or with opf:scheme
/// (EPUB 2), the forms Calibre, Calibre-Web and KOReader read. Format research:
/// ~/Downloads/kavita-mod-research/format-metadata.md (outside the repo).
/// </remarks>
/// <remarks>
/// Uses XmlDocument rather than XDocument: XDocument does not remember prefixes, so a package that declares
/// xmlns:opf would come back as &lt;opf:metadata&gt;, changing parts of the file nobody asked to change.
/// </remarks>
public static partial class OpfMetadataEditor
{
    private const string OpfNs = "http://www.idpf.org/2007/opf";
    private const string DcNs = "http://purl.org/dc/elements/1.1/";
    private const string IdPrefix = "kavitamod-";
    private const string XmlNs = "http://www.w3.org/XML/1998/namespace";

    [GeneratedRegex(@"^\d{4}(-\d{2}(-\d{2})?)?$")]
    private static partial Regex DatePattern();

    public static byte[] Apply(byte[] opfBytes, BookMetadata metadata, DateTime nowUtc)
    {
        var doc = Load(opfBytes);
        var package = doc.DocumentElement ?? throw new InvalidOperationException("The OPF document is empty");
        if (package.LocalName != "package") throw new InvalidOperationException("The OPF root is not <package>");

        var meta = package.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.LocalName == "metadata")
                   ?? throw new InvalidOperationException("The OPF has no <metadata>");
        if (meta.ChildNodes.OfType<XmlElement>().Any(e => e.LocalName == "dc-metadata"))
        {
            throw new NotSupportedException("Old OEB-style <dc-metadata> blocks are not supported");
        }

        var c = new Context(doc, package, meta, nowUtc);

        SetTitle(c, metadata.Title, metadata.TitleSort, metadata.OriginalTitle, metadata.OriginalLanguage);
        SetPeople(c, metadata.Writers, "aut");
        SetPeople(c, metadata.Translators, "trl");
        SetPeople(c, metadata.Illustrators, "ill");
        SetPeople(c, metadata.CoverArtists, "cov");
        SetPeople(c, metadata.Editors, "edt");
        SetSingle(c, "publisher", metadata.Publisher);
        SetLanguage(c, metadata.Language);
        SetDate(c, metadata.ReleaseDate);
        SetSingle(c, "description", metadata.Summary);
        SetSubjects(c, metadata.Genres == null && metadata.Tags == null
            ? null
            : (metadata.Genres ?? []).Concat(metadata.Tags ?? []).ToList());
        SetIsbn(c, metadata.Isbn);
        SetIdentifiers(c, metadata.Identifiers);
        SetSeries(c, metadata.Series, metadata.Volume ?? metadata.Number, metadata.LocalizedSeries, metadata.OriginalLanguage);
        if (c.IsEpub3)
        {
            SetModified(c);
        }

        return SpliceMetadataBlock(opfBytes, Save(doc));
    }

    [GeneratedRegex(@"<(?:[A-Za-z_][\w.-]*:)?metadata\b[^>]*>")]
    private static partial Regex MetadataStart();

    [GeneratedRegex(@"</(?:[A-Za-z_][\w.-]*:)?metadata\s*>")]
    private static partial Regex MetadataEnd();

    /// <summary>
    /// Puts only the new &lt;metadata&gt; block into the original text, so the declaration, manifest, spine and
    /// everything else stay byte for byte as they were. Falls back to the fully written document if the block
    /// cannot be found in both.
    /// </summary>
    private static byte[] SpliceMetadataBlock(byte[] original, byte[] written)
    {
        var hasBom = original.Length >= 3 && original[0] == 0xEF && original[1] == 0xBB && original[2] == 0xBF;
        var utf8 = new UTF8Encoding(false, true);
        string originalText;
        try
        {
            originalText = utf8.GetString(original, hasBom ? 3 : 0, original.Length - (hasBom ? 3 : 0));
        }
        catch (DecoderFallbackException)
        {
            return written; // Not UTF-8: keep the fully written document
        }
        var writtenText = utf8.GetString(written);

        var (originalStart, originalEnd) = FindBlock(originalText);
        var (writtenStart, writtenEnd) = FindBlock(writtenText);
        if (originalStart < 0 || writtenStart < 0) return written;

        var block = writtenText[writtenStart..writtenEnd];
        var originalBlock = originalText[originalStart..originalEnd];
        if (!originalBlock.Contains(" />") && originalBlock.Contains("/>"))
        {
            block = block.Replace(" />", "/>"); // Keep the file's own style for empty elements
        }

        var result = originalText[..originalStart] + block + originalText[originalEnd..];
        var bytes = utf8.GetBytes(result);

        return hasBom ? [0xEF, 0xBB, 0xBF, .. bytes] : bytes;
    }

    private static (int Start, int End) FindBlock(string text)
    {
        var start = MetadataStart().Match(text);
        if (!start.Success) return (-1, -1);

        var end = MetadataEnd().Match(text, start.Index);

        return end.Success ? (start.Index, end.Index + end.Length) : (-1, -1);
    }

    private static XmlDocument Load(byte[] bytes)
    {
        var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(new MemoryStream(bytes), settings);
        doc.Load(reader);

        return doc;
    }

    private static byte[] Save(XmlDocument doc)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            NewLineHandling = NewLineHandling.None,
            OmitXmlDeclaration = doc.FirstChild is not XmlDeclaration,
        };
        using var memory = new MemoryStream();
        using (var writer = XmlWriter.Create(memory, settings))
        {
            doc.Save(writer);
        }

        return memory.ToArray();
    }

    private sealed class Context
    {
        private string? _dcPrefix;
        private string? _opfAttributePrefix;

        public Context(XmlDocument doc, XmlElement package, XmlElement metadata, DateTime nowUtc)
        {
            Doc = doc;
            Package = package;
            Metadata = metadata;
            NowUtc = nowUtc;
            IsEpub3 = package.GetAttribute("version").StartsWith('3');
            UniqueIdentifierId = package.GetAttribute("unique-identifier");
            var existingMeta = Metas().FirstOrDefault();
            MetaPrefix = existingMeta?.Prefix ?? package.Prefix;
            MetaNamespace = existingMeta?.NamespaceURI ?? package.NamespaceURI;
            Indent = metadata.ChildNodes.OfType<XmlElement>().FirstOrDefault()?.PreviousSibling is XmlWhitespace ws && ws.Value!.Contains('\n')
                ? ws.Value
                : "\n    ";
        }

        public XmlDocument Doc { get; }
        public XmlElement Package { get; }
        public XmlElement Metadata { get; }
        public DateTime NowUtc { get; }
        public bool IsEpub3 { get; }
        public string UniqueIdentifierId { get; }
        private string MetaPrefix { get; }
        private string MetaNamespace { get; }
        private string Indent { get; }

        public IEnumerable<XmlElement> Children() => Metadata.ChildNodes.OfType<XmlElement>();

        public IEnumerable<XmlElement> Dc(string localName) =>
            Children().Where(e => e.NamespaceURI == DcNs && e.LocalName == localName);

        public IEnumerable<XmlElement> Metas() => Children().Where(e => e.LocalName == "meta");

        public IEnumerable<XmlElement> RefinementsOf(XmlElement element)
        {
            var id = element.GetAttribute("id");
            if (string.IsNullOrEmpty(id)) return [];

            return Metas().Where(m => m.GetAttribute("refines") == "#" + id);
        }

        public XmlElement NewDc(string localName, string text)
        {
            var element = Doc.CreateElement(DcPrefix(), localName, DcNs);
            element.InnerText = text;

            return element;
        }

        public XmlElement NewMeta(string text)
        {
            var element = Doc.CreateElement(MetaPrefix, "meta", MetaNamespace);
            if (!string.IsNullOrEmpty(text)) element.InnerText = text;

            return element;
        }

        /// <summary>
        /// Sets an opf:-namespaced attribute (EPUB 2 role, scheme, event), declaring xmlns:opf if it is missing
        /// </summary>
        public void SetOpfAttribute(XmlElement element, string localName, string value)
        {
            var attribute = Doc.CreateAttribute(OpfAttributePrefix(), localName, OpfNs);
            attribute.Value = value;
            element.Attributes.Append(attribute);
        }

        public void SetLang(XmlElement element, string language)
        {
            var attribute = Doc.CreateAttribute("xml", "lang", XmlNs);
            attribute.Value = language;
            element.Attributes.Append(attribute);
        }

        public void Add(XmlElement element)
        {
            var trailing = Metadata.LastChild;
            if (trailing is XmlWhitespace)
            {
                Metadata.InsertBefore(Doc.CreateWhitespace(Indent), trailing);
                Metadata.InsertBefore(element, trailing);
                return;
            }

            Metadata.AppendChild(Doc.CreateWhitespace(Indent));
            Metadata.AppendChild(element);
        }

        public void Remove(XmlElement element)
        {
            if (element.PreviousSibling is XmlWhitespace whitespace)
            {
                Metadata.RemoveChild(whitespace);
            }
            element.ParentNode?.RemoveChild(element);
        }

        public void RemoveWithRefinements(XmlElement element)
        {
            foreach (var refinement in RefinementsOf(element).ToList())
            {
                Remove(refinement);
            }
            Remove(element);
        }

        public string NewId(string kind)
        {
            var taken = Doc.SelectNodes("//@id")!.Cast<XmlAttribute>().Select(a => a.Value).ToHashSet();
            var i = 1;
            while (taken.Contains($"{IdPrefix}{kind}{i}"))
            {
                i++;
            }

            return $"{IdPrefix}{kind}{i}";
        }

        private string DcPrefix()
        {
            if (_dcPrefix != null) return _dcPrefix;

            _dcPrefix = Dc("title").Concat(Children().Where(e => e.NamespaceURI == DcNs)).FirstOrDefault()?.Prefix;
            if (string.IsNullOrEmpty(_dcPrefix))
            {
                _dcPrefix = FindDeclaredPrefix(DcNs) ?? Declare("dc", DcNs);
            }

            return _dcPrefix;
        }

        private string OpfAttributePrefix()
        {
            return _opfAttributePrefix ??= FindDeclaredPrefix(OpfNs) ?? Declare("opf", OpfNs);
        }

        /// <summary>
        /// A non-empty prefix declared for the namespace on the metadata element or above it
        /// </summary>
        private string? FindDeclaredPrefix(string ns)
        {
            for (XmlNode? node = Metadata; node is XmlElement element; node = node.ParentNode)
            {
                foreach (XmlAttribute attribute in element.Attributes)
                {
                    if (attribute.Prefix == "xmlns" && attribute.Value == ns) return attribute.LocalName;
                }
            }

            return null;
        }

        private string Declare(string prefix, string ns)
        {
            Metadata.SetAttribute("xmlns:" + prefix, ns);

            return prefix;
        }
    }

    /// <summary>
    /// Sets the main title. Sort forms and alternate scripts that belonged to the old title are removed, so none is
    /// left contradicting the new one, then written again from what is given.
    /// </summary>
    private static void SetTitle(Context c, string? title, string? titleSort, string? originalTitle, string? originalLanguage)
    {
        if (XmlEditing.IsBlank(title)) return; // An EPUB must keep a title

        var titles = c.Dc("title").ToList();
        var main = titles.FirstOrDefault(t => c.RefinementsOf(t).Any(r =>
                       r.GetAttribute("property") == "title-type" && r.InnerText.Trim() == "main"))
                   ?? titles.FirstOrDefault();
        if (main == null)
        {
            main = c.NewDc("title", title!.Trim());
            c.Add(main);
        }
        else
        {
            main.InnerText = title!.Trim();
        }

        foreach (var stale in c.RefinementsOf(main).Where(r => r.GetAttribute("property") is "file-as" or "alternate-script").ToList())
        {
            c.Remove(stale);
        }
        foreach (var stale in c.Metas().Where(m => m.GetAttribute("name") == "calibre:title_sort").ToList())
        {
            c.Remove(stale);
        }

        if (!XmlEditing.IsBlank(titleSort))
        {
            var sort = c.NewMeta(string.Empty);
            sort.SetAttribute("name", "calibre:title_sort");
            sort.SetAttribute("content", titleSort!.Trim());
            c.Add(sort);
        }

        // The original-language title, as an alternate script of the title (EPUB 3 only; EPUB 2 has no form for it)
        if (c.IsEpub3 && !XmlEditing.IsBlank(originalTitle) && !XmlEditing.IsBlank(originalLanguage) &&
            originalTitle!.Trim() != title.Trim())
        {
            var id = main.GetAttribute("id");
            if (string.IsNullOrEmpty(id))
            {
                id = c.NewId("title");
                main.SetAttribute("id", id);
            }

            var alternate = c.NewMeta(originalTitle.Trim());
            alternate.SetAttribute("refines", "#" + id);
            alternate.SetAttribute("property", "alternate-script");
            c.SetLang(alternate, originalLanguage!.Trim());
            c.Add(alternate);
        }
    }

    private static string? RoleOf(Context c, XmlElement creator)
    {
        var epub2Role = creator.GetAttribute("role", OpfNs);
        if (!string.IsNullOrEmpty(epub2Role)) return epub2Role.Trim().ToLowerInvariant();

        var refinement = c.RefinementsOf(creator).FirstOrDefault(r => r.GetAttribute("property") == "role");

        return refinement?.InnerText.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Replaces the people with one role. Writers ("aut") are dc:creator; every other role is dc:contributor, so
    /// readers that list every creator as an author do not list translators or illustrators among them.
    /// </summary>
    private static void SetPeople(Context c, IList<string>? names, string role)
    {
        if (names == null) return;

        var isWriter = role == "aut";
        var existing = c.Dc("creator").Concat(c.Dc("contributor"))
            .Where(e =>
            {
                var r = RoleOf(c, e);
                return isWriter
                    ? e.LocalName == "creator" && (r == null || r == "aut")
                    : r == role || (role == "ill" && r == "art");
            })
            .ToList();
        foreach (var element in existing)
        {
            c.RemoveWithRefinements(element);
        }

        foreach (var name in names.Where(n => !XmlEditing.IsBlank(n)).Select(n => n.Trim()).Distinct())
        {
            var creator = c.NewDc(isWriter ? "creator" : "contributor", name);
            if (c.IsEpub3)
            {
                var id = c.NewId(isWriter ? "creator" : "contributor");
                creator.SetAttribute("id", id);
                c.Add(creator);
                var refinement = c.NewMeta(role);
                refinement.SetAttribute("refines", "#" + id);
                refinement.SetAttribute("property", "role");
                refinement.SetAttribute("scheme", "marc:relators");
                c.Add(refinement);
            }
            else
            {
                c.SetOpfAttribute(creator, "role", role);
                c.Add(creator);
            }
        }
    }

    private static void SetSingle(Context c, string localName, string? value)
    {
        if (value == null) return;

        foreach (var element in c.Dc(localName).ToList())
        {
            c.RemoveWithRefinements(element);
        }
        if (!XmlEditing.IsBlank(value))
        {
            c.Add(c.NewDc(localName, value.Trim()));
        }
    }

    private static void SetLanguage(Context c, string? language)
    {
        if (XmlEditing.IsBlank(language)) return; // An EPUB must keep a language

        SetSingle(c, "language", language);
    }

    private static void SetDate(Context c, string? date)
    {
        if (date == null) return;
        if (!XmlEditing.IsBlank(date) && !DatePattern().IsMatch(date.Trim()))
        {
            throw new ArgumentException($"Release date '{date}' must be yyyy, yyyy-MM or yyyy-MM-dd");
        }

        var dates = c.Dc("date").Where(d =>
        {
            var evt = d.GetAttribute("event", OpfNs);
            return c.IsEpub3 || string.IsNullOrEmpty(evt) || evt.Equals("publication", StringComparison.OrdinalIgnoreCase);
        }).ToList();
        foreach (var element in dates)
        {
            c.RemoveWithRefinements(element);
        }
        if (XmlEditing.IsBlank(date)) return;

        var newDate = c.NewDc("date", date.Trim());
        if (!c.IsEpub3)
        {
            c.SetOpfAttribute(newDate, "event", "publication");
        }
        c.Add(newDate);
    }

    private static void SetSubjects(Context c, IList<string>? genres)
    {
        if (genres == null) return;

        foreach (var element in c.Dc("subject").ToList())
        {
            c.RemoveWithRefinements(element);
        }
        foreach (var genre in genres.Where(g => !XmlEditing.IsBlank(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            c.Add(c.NewDc("subject", genre));
        }
    }

    private static bool IsIsbnIdentifier(XmlElement identifier)
    {
        var scheme = identifier.GetAttribute("scheme", OpfNs);
        if (scheme.Equals("ISBN", StringComparison.OrdinalIgnoreCase)) return true;

        var value = identifier.InnerText.Trim();

        return value.StartsWith("urn:isbn:", StringComparison.OrdinalIgnoreCase) ||
               value.StartsWith("isbn:", StringComparison.OrdinalIgnoreCase);
    }

    private static void SetIsbn(Context c, string? isbn)
    {
        if (isbn == null) return;

        var normalized = new string(isbn.Where(ch => char.IsDigit(ch) || ch is 'X' or 'x').ToArray()).ToUpperInvariant();
        // Not a real ISBN (e.g. one the file already had in an odd form): the file's own ISBN entries are left as they are
        if (normalized.Length != 0 && normalized.Length != 10 && normalized.Length != 13) return;

        // Never touch the package's unique identifier, even if it is an ISBN
        var existing = c.Dc("identifier")
            .Where(i => IsIsbnIdentifier(i) && i.GetAttribute("id") != c.UniqueIdentifierId)
            .ToList();
        foreach (var element in existing)
        {
            c.RemoveWithRefinements(element);
        }
        if (normalized.Length == 0) return;

        if (c.IsEpub3)
        {
            // No id attribute: Kavita ignores the urn:isbn: form on identifiers with an id other than "pub-id"
            c.Add(c.NewDc("identifier", "urn:isbn:" + normalized));
            return;
        }

        var epub2Identifier = c.NewDc("identifier", normalized);
        c.SetOpfAttribute(epub2Identifier, "scheme", "ISBN");
        c.Add(epub2Identifier);
    }

    /// <summary>
    /// Writes each id at an outside source as its own identifier, replacing an earlier one for the same source.
    /// EPUB 3: "ranobedb:12350"; EPUB 2: opf:scheme="ranobedb" with "12350". The package's unique identifier is kept.
    /// </summary>
    private static void SetIdentifiers(Context c, IDictionary<string, string>? identifiers)
    {
        if (identifiers == null) return;

        foreach (var (source, id) in identifiers)
        {
            if (XmlEditing.IsBlank(source) || XmlEditing.IsBlank(id)) continue;
            var scheme = source.Trim().ToLowerInvariant();

            var existing = c.Dc("identifier").Where(i =>
                i.GetAttribute("id") != c.UniqueIdentifierId &&
                (i.GetAttribute("scheme", OpfNs).Equals(scheme, StringComparison.OrdinalIgnoreCase) ||
                 i.InnerText.Trim().StartsWith(scheme + ":", StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var element in existing)
            {
                c.RemoveWithRefinements(element);
            }

            if (c.IsEpub3)
            {
                c.Add(c.NewDc("identifier", $"{scheme}:{id.Trim()}"));
                continue;
            }

            var identifier = c.NewDc("identifier", id.Trim());
            c.SetOpfAttribute(identifier, "scheme", scheme);
            c.Add(identifier);
        }
    }

    private static bool IsSeriesCollection(Context c, XmlElement meta)
    {
        if (meta.GetAttribute("property") != "belongs-to-collection") return false;

        var type = c.RefinementsOf(meta).FirstOrDefault(r => r.GetAttribute("property") == "collection-type");

        // Kavita treats a collection without a type as a series, so do the same
        return type == null || type.InnerText.Trim() == "series";
    }

    private static void SetSeries(Context c, string? series, string? index, string? localizedSeries = null,
        string? originalLanguage = null)
    {
        if (series == null && index == null) return;

        var calibreSeries = c.Metas().Where(m => m.GetAttribute("name") == "calibre:series").ToList();
        var calibreIndex = c.Metas().Where(m => m.GetAttribute("name") == "calibre:series_index").ToList();
        var collections = c.Metas().Where(m => IsSeriesCollection(c, m)).ToList();

        // Keep what is already there for whichever half was not given
        var currentSeries = collections.FirstOrDefault()?.InnerText.Trim()
                            ?? calibreSeries.FirstOrDefault()?.GetAttribute("content");
        var currentIndex = collections.SelectMany(c.RefinementsOf)
                               .FirstOrDefault(r => r.GetAttribute("property") == "group-position")?.InnerText.Trim()
                           ?? calibreIndex.FirstOrDefault()?.GetAttribute("content");
        var newSeries = series ?? currentSeries;
        var newIndex = index ?? currentIndex;

        var hasIndex = !XmlEditing.IsBlank(newIndex);
        if (hasIndex && (!decimal.TryParse(newIndex, NumberStyles.Number, CultureInfo.InvariantCulture, out var position) || position < 0))
        {
            throw new ArgumentException($"Series position '{newIndex}' must be a number, 0 or more");
        }

        foreach (var element in calibreSeries.Concat(calibreIndex))
        {
            c.Remove(element);
        }
        foreach (var element in collections)
        {
            c.RemoveWithRefinements(element);
        }
        if (XmlEditing.IsBlank(newSeries)) return;

        newSeries = newSeries!.Trim();
        if (c.IsEpub3)
        {
            var id = c.NewId("series");
            var collection = c.NewMeta(newSeries);
            collection.SetAttribute("property", "belongs-to-collection");
            collection.SetAttribute("id", id);
            c.Add(collection);

            var type = c.NewMeta("series");
            type.SetAttribute("refines", "#" + id);
            type.SetAttribute("property", "collection-type");
            c.Add(type);

            if (hasIndex)
            {
                var groupPosition = c.NewMeta(newIndex!.Trim());
                groupPosition.SetAttribute("refines", "#" + id);
                groupPosition.SetAttribute("property", "group-position");
                c.Add(groupPosition);
            }

            // The series' name in its original script, e.g. the Japanese title
            if (!XmlEditing.IsBlank(localizedSeries) && !XmlEditing.IsBlank(originalLanguage) && localizedSeries!.Trim() != newSeries)
            {
                var alternate = c.NewMeta(localizedSeries.Trim());
                alternate.SetAttribute("refines", "#" + id);
                alternate.SetAttribute("property", "alternate-script");
                c.SetLang(alternate, originalLanguage!.Trim());
                c.Add(alternate);
            }
        }

        var calibreName = c.NewMeta(string.Empty);
        calibreName.SetAttribute("name", "calibre:series");
        calibreName.SetAttribute("content", newSeries);
        c.Add(calibreName);
        if (hasIndex)
        {
            var calibrePosition = c.NewMeta(string.Empty);
            calibrePosition.SetAttribute("name", "calibre:series_index");
            calibrePosition.SetAttribute("content", newIndex!.Trim());
            c.Add(calibrePosition);
        }
    }

    private static void SetModified(Context c)
    {
        var stamp = c.NowUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var modified = c.Metas().Where(m => m.GetAttribute("property") == "dcterms:modified").ToList();
        foreach (var extra in modified.Skip(1))
        {
            c.Remove(extra);
        }

        if (modified.Count > 0)
        {
            modified[0].InnerText = stamp;
            return;
        }

        var meta = c.NewMeta(stamp);
        meta.SetAttribute("property", "dcterms:modified");
        c.Add(meta);
    }
}
