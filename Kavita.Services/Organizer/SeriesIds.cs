using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Models.Entities;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: a series' own AniList, MyAnimeList and MangaBaka ids, taken from its books. These sources number whole
/// series, so a book's id is its series' id. (Hardcover, ComicVine and Metron number each book, so those stay with the book.)
/// </summary>
public static class SeriesIds
{
    /// <summary>The ids a series' books hold, to be taken before a scan changes them</summary>
    public sealed record BookIds(HashSet<long> AniList, HashSet<long> Mal, HashSet<long> MangaBaka);

    public static BookIds Of(Series series)
    {
        var chapters = (series.Volumes ?? []).SelectMany(v => v.Chapters ?? []).ToList();
        return new BookIds(Ids(c => c.AniListId), Ids(c => c.MalId), Ids(c => c.MangaBakaId));

        HashSet<long> Ids(Func<Chapter, long> id) => chapters.Select(id).Where(i => i > 0).ToHashSet();
    }

    /// <summary>
    /// Gives the series each id its books agree on. An id the books never held was set by hand and is kept; books
    /// that disagree change nothing.
    /// </summary>
    /// <param name="before">What the books held before this scan</param>
    public static void Fill(Series series, BookIds before)
    {
        var now = Of(series);
        if (Agreed(now.AniList, series.AniListId, before.AniList) is { } aniList) series.AniListId = (int) aniList;
        if (Agreed(now.Mal, series.MalId, before.Mal) is { } mal) series.MalId = mal;
        if (Agreed(now.MangaBaka, series.MangaBakaId, before.MangaBaka) is { } mangaBaka) series.MangaBakaId = (int) mangaBaka;
    }

    private static long? Agreed(HashSet<long> now, long current, HashSet<long> before) =>
        now.Count == 1 && (current == 0 || before.Contains(current)) ? now.First() : null;
}
