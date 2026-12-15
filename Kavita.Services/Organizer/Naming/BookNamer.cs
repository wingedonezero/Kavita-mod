using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Kavita.API.Services.Organizer;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer.Naming;

/// <summary>
/// Kavita-mod: builds a book's folder and file name from its details and a library's naming patterns
/// </summary>
public class BookNamer : IBookNamer
{
    public BookName Build(NamingInput input, NamingPatterns? patterns = null)
    {
        patterns ??= new NamingPatterns();
        RequireDetails(input);

        var folderPattern = input.Kind == BookKind.Single ? patterns.SingleFolder : patterns.SeriesFolder;
        var filePattern = input.Kind switch
        {
            BookKind.Volume => patterns.Volume,
            BookKind.Chapter => patterns.Chapter,
            BookKind.Issue => patterns.Issue,
            BookKind.SeriesBook => patterns.SeriesBook,
            _ => patterns.Single,
        };

        var extension = NameCleaner.CleanValue(input.Extension?.TrimStart('.') ?? string.Empty).ToLowerInvariant();
        var folder = string.Join("/", Fit(NamePattern.Parse(folderPattern), input, string.Empty, text => text.Split('/')
            .Select(NameCleaner.CleanComponent)
            .Where(c => c.Length > 0)));
        var stem = Fit(NamePattern.Parse(filePattern), input, extension, text => [NameCleaner.CleanComponent(text.Replace('/', '-'))])[0];
        if (stem.Length == 0) throw new ArgumentException("The file name pattern produced an empty name");

        return new BookName(folder, NameCleaner.Truncate(stem, extension));
    }

    /// <summary>
    /// Fills in a pattern. A name too long for a file system gets a shorter title, and then a shorter series name, so
    /// that the number, publisher, year and checksum stay whole.
    /// </summary>
    private static List<string> Fit(NamePattern pattern, NamingInput input, string extension, Func<string, IEnumerable<string>> clean)
    {
        var title = NamePattern.DistinctTitle(input.Series, input.Title);
        var budget = NameCleaner.MaxComponentBytes - (extension.Length == 0 ? 0 : Encoding.UTF8.GetByteCount(extension) + 1);
        for (var round = 0;; round++)
        {
            var names = clean(pattern.Render(input, title)).ToList();
            var over = names.Count == 0 ? 0 : names.Max(Encoding.UTF8.GetByteCount) - budget;
            if (over <= 0 || round == 8) return names.Select(n => NameCleaner.Truncate(n, string.Empty)).ToList();

            if (title != null && pattern.Uses("DistinctTitle")) title = Shorten(title, over);
            else if (pattern.Uses("Title") && !pattern.Uses("Series")) input = input with { Title = Shorten(input.Title!, over) ?? input.Title };
            else input = input with { Series = Shorten(input.Series!, over) ?? input.Series };
        }
    }

    /// <summary>Takes at least this many bytes off the end, between words where it can; null when too little would be left</summary>
    private static string? Shorten(string text, int bytes)
    {
        var target = Encoding.UTF8.GetByteCount(text) - bytes;
        if (target < 12) return null;

        var result = new StringBuilder();
        var used = 0;
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            used += Encoding.UTF8.GetByteCount(elements.GetTextElement());
            if (used > target) break;
            result.Append(elements.GetTextElement());
        }

        var cut = result.ToString();
        var space = cut.LastIndexOf(' ');
        return (space > cut.Length / 2 ? cut[..space] : cut).TrimEnd(' ', '-', ',', '.', ':');
    }

    public IList<string> Validate(string pattern) => NamePattern.Validate(pattern);

    private static void RequireDetails(NamingInput input)
    {
        var missing = new List<string>();
        switch (input.Kind)
        {
            case BookKind.Volume:
                if (string.IsNullOrWhiteSpace(input.Series)) missing.Add("series");
                if (string.IsNullOrWhiteSpace(input.Volume)) missing.Add("volume number");
                break;
            case BookKind.Chapter:
            case BookKind.Issue:
                if (string.IsNullOrWhiteSpace(input.Series)) missing.Add("series");
                if (string.IsNullOrWhiteSpace(input.Number)) missing.Add(input.Kind == BookKind.Issue ? "issue number" : "chapter number");
                break;
            case BookKind.Single:
                if (string.IsNullOrWhiteSpace(input.Title)) missing.Add("title");
                break;
            case BookKind.SeriesBook:
                if (string.IsNullOrWhiteSpace(input.Series)) missing.Add("series");
                if (string.IsNullOrWhiteSpace(input.Title)) missing.Add("title");
                break;
        }

        if (missing.Count > 0)
        {
            throw new ArgumentException($"A {input.Kind.ToString().ToLowerInvariant()} needs: {string.Join(", ", missing)}");
        }
    }
}
