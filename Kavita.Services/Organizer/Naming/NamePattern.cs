using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Naming;

/// <summary>
/// Kavita-mod: a naming pattern. Text is copied as written; {Token} inserts a value; {Token:00} pads numbers with
/// zeros (1 → 01, 1.5 → 01.5, 1-3 → 01-03); &lt;...&gt; is an optional part that disappears when any token in it
/// is empty, together with its own spaces and brackets. '/' in a folder pattern starts a new folder.
/// </summary>
/// <remarks>
/// Angle brackets are the optional-part markers because they can never appear in a file name, so a pattern can
/// still use ( ) and [ ] as plain text.
/// </remarks>
public sealed partial class NamePattern
{
    public static readonly IReadOnlyList<string> Tokens =
    [
        "Series", "Title", "DistinctTitle", "Volume", "Number", "Year", "StartYear", "Publisher", "Writer", "Format",
        "Language", "Edition", "Crc32", "Extension",
    ];

    private readonly List<Part> _parts;

    /// <summary>Whether the pattern uses a token anywhere</summary>
    public bool Uses(string token) => _parts.SelectMany(p => p is Group g ? g.Parts : [p]).OfType<Token>().Any(t => t.Name == token);

    private NamePattern(List<Part> parts)
    {
        _parts = parts;
    }

    public static NamePattern Parse(string pattern)
    {
        var errors = Validate(pattern, out var parts);
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));

        return new NamePattern(parts!);
    }

    /// <summary>
    /// Problems with a pattern, for showing in settings. Empty when the pattern is fine.
    /// </summary>
    public static IList<string> Validate(string pattern) => Validate(pattern, out _);

    private static List<string> Validate(string pattern, out List<Part>? parts)
    {
        var errors = new List<string>();
        var top = new List<Part>();
        List<Part>? group = null;
        var literal = new StringBuilder();

        void FlushLiteral()
        {
            if (literal.Length == 0) return;
            (group ?? top).Add(new Literal(literal.ToString()));
            literal.Clear();
        }

        for (var i = 0; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            switch (ch)
            {
                case '{':
                {
                    var end = pattern.IndexOf('}', i);
                    if (end < 0)
                    {
                        errors.Add($"Unclosed '{{' at position {i + 1}");
                        i = pattern.Length;
                        break;
                    }

                    FlushLiteral();
                    var body = pattern[(i + 1)..end];
                    var colon = body.IndexOf(':');
                    var name = (colon < 0 ? body : body[..colon]).Trim();
                    var format = colon < 0 ? null : body[(colon + 1)..].Trim();
                    var known = Tokens.FirstOrDefault(t => t.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (known == null) errors.Add($"Unknown token {{{name}}}. Known tokens: {string.Join(", ", Tokens)}");
                    if (format != null && (format.Length == 0 || format.Any(c => c != '0')))
                    {
                        errors.Add($"Format '{format}' in {{{name}}} must be zeros, e.g. {{{name}:00}}");
                    }
                    (group ?? top).Add(new Token(known ?? name, format));
                    i = end;
                    break;
                }
                case '}':
                    errors.Add($"'}}' without '{{' at position {i + 1}");
                    break;
                case '<':
                    if (group != null)
                    {
                        errors.Add($"Optional parts cannot be nested (position {i + 1})");
                        break;
                    }
                    FlushLiteral();
                    group = [];
                    break;
                case '>':
                    if (group == null)
                    {
                        errors.Add($"'>' without '<' at position {i + 1}");
                        break;
                    }
                    FlushLiteral();
                    top.Add(new Group(group));
                    group = null;
                    break;
                default:
                    literal.Append(ch);
                    break;
            }
        }

        if (group != null) errors.Add("Unclosed '<'");
        FlushLiteral();
        if (group != null) top.Add(new Group(group));

        parts = errors.Count == 0 ? top : null;

        return errors;
    }

    /// <summary>
    /// Fills in the pattern. Token values are cleaned so they can never add folders or illegal characters.
    /// </summary>
    /// <param name="distinctTitle">What {DistinctTitle} gives, from <see cref="DistinctTitle"/></param>
    public string Render(NamingInput input, string? distinctTitle)
    {
        var text = new StringBuilder();
        foreach (var part in _parts)
        {
            switch (part)
            {
                case Literal literal:
                    text.Append(literal.Text);
                    break;
                case Token token:
                    text.Append(Value(token, input, distinctTitle) ?? string.Empty);
                    break;
                case Group group:
                    var values = group.Parts.OfType<Token>().Select(t => Value(t, input, distinctTitle)).ToList();
                    if (values.Any(string.IsNullOrEmpty)) break;
                    foreach (var groupPart in group.Parts)
                    {
                        text.Append(groupPart is Literal l ? l.Text : Value((Token) groupPart, input, distinctTitle));
                    }
                    break;
            }
        }

        return text.ToString();
    }

    private static string? Value(Token token, NamingInput input, string? distinctTitle)
    {
        var raw = token.Name switch
        {
            "Series" => input.Series,
            "Title" => input.Title,
            "DistinctTitle" => distinctTitle,
            "Volume" => input.Volume,
            "Number" => input.Number,
            "Year" => input.Year,
            "StartYear" => input.StartYear,
            "Publisher" => input.Publisher,
            "Writer" => input.Writer,
            "Format" => input.Format,
            "Language" => input.Language,
            "Edition" => input.Edition,
            "Crc32" => input.Crc32?.ToUpperInvariant(),
            "Extension" => input.Extension?.TrimStart('.').ToLowerInvariant(),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var value = token.Format != null ? PadNumber(raw.Trim(), token.Format.Length) : raw.Trim();

        return NameCleaner.CleanValue(value);
    }

    /// <summary>"Chapter 7", "Vol. 1", "#12", "7"</summary>
    [GeneratedRegex(@"^\W*(chapter|ch|issue|volume|vol|episode|ep|book|part|no)?\W*\d+([.-]\d+)?\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex OnlyANumber();

    /// <summary>
    /// The book's title, but only when it says more than the series name (so "Series, Vol. 1" gives nothing) and more
    /// than a number (nor does "Chapter 7")
    /// </summary>
    public static string? DistinctTitle(string? series, string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        if (string.IsNullOrWhiteSpace(series)) return title;

        static string Squash(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        var t = Squash(title);
        var s = Squash(series);

        return t.Length == 0 || t.Contains(s, StringComparison.Ordinal) || OnlyANumber().IsMatch(title) ? null : title;
    }

    /// <summary>
    /// Pads the whole-number part of each number in a value: 1 → 01, 1.5 → 01.5, 1-3 → 01-03. Anything that is not
    /// a number is left as it is.
    /// </summary>
    public static string PadNumber(string value, int width)
    {
        var pieces = value.Split('-');
        if (pieces.Length > 2 || pieces.Any(p => !decimal.TryParse(p, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _)))
        {
            return value;
        }

        return string.Join("-", pieces.Select(p =>
        {
            var dot = p.IndexOf('.');
            var whole = (dot < 0 ? p : p[..dot]).TrimStart('0');
            var fraction = dot < 0 ? string.Empty : p[dot..].TrimEnd('0').TrimEnd('.');
            if (whole.Length == 0) whole = "0";

            return whole.PadLeft(width, '0') + fraction;
        }));
    }

    private abstract record Part;
    private sealed record Literal(string Text) : Part;
    private sealed record Token(string Name, string? Format) : Part;
    private sealed record Group(List<Part> Parts) : Part;
}
