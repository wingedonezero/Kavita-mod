using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: the name something sorts by, with a leading article moved to the end: "The Witcher" → "Witcher, The".
/// Always worked out from the name when it is needed and never stored, so it cannot go stale when the name changes.
/// </summary>
/// <remarks>
/// Only the articles of the book's own language count: "Die Hard" is not German, nor "Los Angeles" Spanish, on an
/// English book.
/// </remarks>
public static partial class SortNames
{
    private static readonly string[] English = ["the", "a", "an"];

    private static readonly Dictionary<string, string[]> Articles = new()
    {
        ["en"] = English,
        ["fr"] = ["le", "la", "les", "un", "une", "des", "l'"],
        ["es"] = ["el", "la", "los", "las", "un", "una", "unos", "unas"],
        ["de"] = ["der", "die", "das", "ein", "eine"],
        ["it"] = ["il", "lo", "la", "i", "gli", "le", "un", "uno", "una", "l'"],
        ["pt"] = ["o", "a", "os", "as", "um", "uma"],
        ["nl"] = ["de", "het", "een"],
    };

    /// <summary>A comic series' year, as Kavita names them: "The Flash (2016)"</summary>
    [GeneratedRegex(@"\s\(\d{4}\)$")]
    private static partial Regex Year();

    /// <param name="language">The book's language code; English when it has none, or one without known articles</param>
    /// <returns>Null when the name has no article and sorts as it is</returns>
    public static string? For(string? name, string? language)
    {
        var text = name?.Trim();
        if (string.IsNullOrEmpty(text)) return null;

        var year = Year().Match(text).Value;
        var bare = text[..^year.Length];
        var code = (language ?? string.Empty).Trim().Split('-', '_')[0].ToLowerInvariant();
        foreach (var article in Articles.GetValueOrDefault(code, English))
        {
            // "L'Étranger" has no space, and may have a curly apostrophe
            var elided = article.EndsWith('\'');
            var length = article.Length + (elided ? 0 : 1);
            if (bare.Length <= length || !bare.Replace('’', '\'').StartsWith(elided ? article : article + " ", StringComparison.OrdinalIgnoreCase)) continue;

            var rest = bare[length..].TrimStart();
            // "A to Z", "A & B": a letter, not an article
            if (rest.Length == 0 || !(char.IsLetterOrDigit(rest[0]) || rest[0] is '\'' or '"' or '“' or '‘') ||
                rest.StartsWith("to ", StringComparison.OrdinalIgnoreCase)) return null;

            return $"{rest}, {bare[..article.Length]}{year}";
        }

        return null;
    }
}
