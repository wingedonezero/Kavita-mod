using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: puts right what older organizer records got wrong before later fixes, without asking a provider
/// </summary>
public static partial class BookRecordCleanup
{
    /// <summary>
    /// Genres and tags get the shared casing rule ("fantasy" becomes "Fantasy"). A MangaBaka work id stored where the
    /// series id belongs (before 13 December) moves to "mangabaka-work", and the series id is taken from the
    /// record's MangaBaka link when it has one.
    /// </summary>
    /// <returns>The cleaned details, and whether anything changed</returns>
    public static (BookMetadata Details, bool Changed) Clean(BookMetadata details)
    {
        var changed = false;

        var genres = MetadataText.FixCase(details.Genres);
        var tags = MetadataText.FixCase(details.Tags);
        if (!Same(genres, details.Genres) || !Same(tags, details.Tags))
        {
            details = details with { Genres = genres, Tags = tags };
            changed = true;
        }

        if (details.Identifiers is { } ids && ids.TryGetValue("mangabaka", out var mangaBaka) && !mangaBaka.All(char.IsAsciiDigit))
        {
            var fixedIds = new Dictionary<string, string>(ids);
            fixedIds.Remove("mangabaka");
            fixedIds.TryAdd("mangabaka-work", mangaBaka);
            var seriesId = (details.WebLinks ?? []).Select(l => MangaBakaSeriesLink().Match(l))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).FirstOrDefault();
            if (seriesId != null) fixedIds["mangabaka"] = seriesId;
            details = details with { Identifiers = fixedIds };
            changed = true;
        }

        return (details, changed);
    }

    private static bool Same(IList<string>? a, IList<string>? b) =>
        a == null ? b == null : b != null && a.SequenceEqual(b);

    /// <summary>"https://mangabaka.org/manhwa/3938/…" or "https://mangabaka.org/3938"</summary>
    [GeneratedRegex(@"^https://mangabaka\.org/(?:[a-z-]+/)?(\d+)(?:/|$)")]
    private static partial Regex MangaBakaSeriesLink();
}
