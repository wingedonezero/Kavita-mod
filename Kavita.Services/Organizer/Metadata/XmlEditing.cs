using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: helpers for editing XML documents in place while keeping their layout
/// </summary>
internal static class XmlEditing
{
    public static XDocument Load(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);

        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    /// <summary>
    /// Saves as UTF-8 without a byte order mark, keeping the document's own whitespace
    /// </summary>
    public static byte[] Save(XDocument doc)
    {
        var text = new StringBuilder();
        if (doc.Declaration != null)
        {
            var declaration = new XDeclaration(doc.Declaration.Version ?? "1.0", "utf-8", doc.Declaration.Standalone);
            text.Append(declaration).Append('\n');
        }
        // The document may keep the whitespace after the declaration as a node of its own; drop it so it is not doubled
        text.Append(doc.ToString(SaveOptions.DisableFormatting).TrimStart());

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }

    /// <summary>
    /// The whitespace used before the first child element, so new elements line up with existing ones
    /// </summary>
    public static string ChildIndent(XElement parent, string fallback)
    {
        var first = parent.Elements().FirstOrDefault();
        if (first?.PreviousNode is XText text && string.IsNullOrWhiteSpace(text.Value) && text.Value.Contains('\n'))
        {
            return text.Value;
        }

        return fallback;
    }

    /// <summary>
    /// Appends an element after the last child element, keeping the closing tag's own whitespace at the end
    /// </summary>
    public static void Append(XElement parent, XElement element, string indent)
    {
        var last = parent.LastNode;
        if (last is XText trailing && string.IsNullOrWhiteSpace(trailing.Value))
        {
            trailing.AddBeforeSelf(new XText(indent), element);
            return;
        }

        parent.Add(new XText(indent), element);
    }

    public static void InsertBefore(XElement anchor, XElement element, string indent)
    {
        anchor.AddBeforeSelf(element, new XText(indent));
    }

    /// <summary>
    /// Removes an element together with the whitespace in front of it, so no blank lines are left
    /// </summary>
    public static void Remove(XElement element)
    {
        if (element.PreviousNode is XText text && string.IsNullOrWhiteSpace(text.Value))
        {
            text.Remove();
        }
        element.Remove();
    }

    public static bool IsBlank(string? value) => string.IsNullOrWhiteSpace(value);

    public static string Clean(string value) => value.Trim();

    public static bool NameIs(XElement element, string localName) =>
        element.Name.LocalName.Equals(localName, StringComparison.Ordinal);
}
