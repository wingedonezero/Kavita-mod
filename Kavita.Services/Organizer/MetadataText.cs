using System;
using System.Collections.Generic;
using System.Linq;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: one rule for the case of genre and tag names, whichever source they came from. Sources differ: AniList
/// capitalises ("Slice of Life"), RanobeDB and MangaBaka's genres are all lower case ("op protagonist"). Text that
/// already has capitals is kept as the source wrote it; all-lower-case text gets each word capitalised, small joining
/// words kept lower case in the middle, and known abbreviations in capitals.
/// </summary>
public static class MetadataText
{
    private static readonly HashSet<string> SmallWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "as", "at", "but", "by", "for", "from", "in", "into", "nor", "of", "on", "or", "the", "to",
        "vs", "with",
    };

    /// <summary>Words always written a set way, whatever their position</summary>
    private static readonly Dictionary<string, string> Fixed = new(StringComparer.Ordinal)
    {
        ["op"] = "OP", ["bl"] = "BL", ["gl"] = "GL", ["lgbt"] = "LGBT", ["lgbtq"] = "LGBTQ", ["lgbtq+"] = "LGBTQ+",
        ["lgbtqia+"] = "LGBTQIA+", ["nsfw"] = "NSFW", ["ntr"] = "NTR", ["ai"] = "AI", ["rpg"] = "RPG", ["mmo"] = "MMO",
        ["mmorpg"] = "MMORPG", ["vrmmo"] = "VRMMO", ["vr"] = "VR", ["sf"] = "SF", ["cgdct"] = "CGDCT", ["ova"] = "OVA",
        ["2d"] = "2D", ["3d"] = "3D", ["4-koma"] = "4-koma", ["ya"] = "YA", ["ww2"] = "WW2", ["wwii"] = "WWII",
        ["usa"] = "USA", ["uk"] = "UK", ["us"] = "US",
    };

    /// <summary>
    /// A genre or tag name with the shared casing rule applied; null or blank stays as it is
    /// </summary>
    public static string? FixCase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;

        var trimmed = string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (trimmed.Any(char.IsUpper)) return trimmed;

        var words = trimmed.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (Fixed.TryGetValue(word, out var set))
            {
                words[i] = set;
                continue;
            }
            if (i > 0 && i < words.Length - 1 && SmallWords.Contains(word)) continue;

            // Each part of a hyphenated word: "sci-fi" → "Sci-Fi"
            words[i] = string.Join('-', word.Split('-').Select(Capitalise));
        }

        return string.Join(' ', words);
    }

    /// <summary>The rule applied to a list, dropping repeats that differ only in case</summary>
    public static IList<string>? FixCase(IList<string>? names) =>
        names?.Select(FixCase).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Capitalise(string part) =>
        part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..];
}
