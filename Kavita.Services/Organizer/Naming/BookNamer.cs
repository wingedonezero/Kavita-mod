using System;
using System.Collections.Generic;
using System.Linq;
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

        var folder = string.Join("/", NamePattern.Parse(folderPattern).Render(input)
            .Split('/')
            .Select(NameCleaner.CleanComponent)
            .Where(c => c.Length > 0)
            .Select(c => NameCleaner.Truncate(c, string.Empty)));

        var stem = NameCleaner.CleanComponent(NamePattern.Parse(filePattern).Render(input).Replace('/', '-'));
        if (stem.Length == 0) throw new ArgumentException("The file name pattern produced an empty name");

        var extension = NameCleaner.CleanValue(input.Extension?.TrimStart('.') ?? string.Empty).ToLowerInvariant();

        return new BookName(folder, NameCleaner.Truncate(stem, extension));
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
