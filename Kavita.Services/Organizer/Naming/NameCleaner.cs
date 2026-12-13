using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Kavita.Services.Organizer.Naming;

/// <summary>
/// Kavita-mod: makes names safe on any file system (Linux, Windows, macOS, network shares), so a library can be
/// copied anywhere without renaming.
/// </summary>
public static partial class NameCleaner
{
    /// <summary>
    /// Longest folder or file name, in UTF-8 bytes. Most file systems allow 255; this leaves room for
    /// temporary-file prefixes.
    /// </summary>
    public const int MaxComponentBytes = 240;

    private static readonly string[] ReservedWindowsNames =
    [
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\(\s*\)|\[\s*\]")]
    private static partial Regex EmptyBrackets();

    [GeneratedRegex(@"(\s*-\s*){2,}")]
    private static partial Regex RepeatedDashes();

    /// <summary>
    /// Cleans one token value: no folder separators and no characters that are illegal in file names
    /// </summary>
    public static string CleanValue(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '/' or '\\':
                    text.Append('-');
                    break;
                case ':':
                    text.Append(" - ");
                    break;
                case '"':
                    text.Append('\'');
                    break;
                case '?' or '*' or '<' or '>' or '|':
                    break;
                default:
                    if (!char.IsControl(ch)) text.Append(ch);
                    break;
            }
        }

        return Spaces().Replace(text.ToString(), " ").Trim();
    }

    /// <summary>
    /// Tidies one folder or file name after a pattern is filled in: no empty brackets, doubled or dangling dashes,
    /// doubled spaces, or trailing dots, and never a reserved Windows name
    /// </summary>
    public static string CleanComponent(string name)
    {
        var text = CleanValue(name);
        text = EmptyBrackets().Replace(text, string.Empty);
        text = RepeatedDashes().Replace(text, " - ");
        text = Spaces().Replace(text, " ").Trim();
        text = text.Trim('-', ' ').TrimEnd('.', ' ');

        var stem = text.Split('.')[0];
        if (ReservedWindowsNames.Contains(stem, StringComparer.OrdinalIgnoreCase)) text = "_" + text;

        return text;
    }

    /// <summary>
    /// Shortens a name to <see cref="MaxComponentBytes"/> without splitting a character, keeping the extension
    /// </summary>
    public static string Truncate(string stem, string extension)
    {
        var suffix = string.IsNullOrEmpty(extension) ? string.Empty : "." + extension;
        var budget = MaxComponentBytes - Encoding.UTF8.GetByteCount(suffix);
        if (Encoding.UTF8.GetByteCount(stem) <= budget) return stem + suffix;

        var result = new StringBuilder();
        var used = 0;
        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(stem);
        while (enumerator.MoveNext())
        {
            var element = enumerator.GetTextElement();
            var size = Encoding.UTF8.GetByteCount(element);
            if (used + size > budget) break;
            result.Append(element);
            used += size;
        }

        return result.ToString().TrimEnd('-', ' ', '.') + suffix;
    }
}
