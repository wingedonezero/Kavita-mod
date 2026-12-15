using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Services.Builders;
using Kavita.Services.Organizer;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: a series takes the AniList, MyAnimeList and MangaBaka ids its books agree on
/// </summary>
public class SeriesIdsTests
{
    private static Series Books(params int[] aniListIds)
    {
        var volume = new VolumeBuilder("1").Build();
        foreach (var id in aniListIds)
        {
            var chapter = new ChapterBuilder("1").Build();
            chapter.AniListId = id;
            volume.Chapters.Add(chapter);
        }

        return new SeriesBuilder("Series").WithVolume(volume).Build();
    }

    private static void Rescan(Series series, params int[] newIds)
    {
        var before = SeriesIds.Of(series);
        var chapters = series.Volumes.SelectMany(v => v.Chapters).ToList();
        for (var i = 0; i < newIds.Length; i++) chapters[i].AniListId = newIds[i];
        SeriesIds.Fill(series, before);
    }

    [Fact]
    public void BooksAgree_OnesWithoutAnIdDoNotCount()
    {
        var series = Books(0, 0, 0);
        Rescan(series, 85, 85, 0);
        Assert.Equal(85, series.AniListId);
        Assert.Equal(0, series.MalId);
    }

    [Fact]
    public void EveryId_IsFilled()
    {
        var series = Books(0);
        var chapter = series.Volumes.First().Chapters.First();
        (chapter.AniListId, chapter.MalId, chapter.MangaBakaId, chapter.HardcoverId) = (1, 2, 3, 4);
        SeriesIds.Fill(series, SeriesIds.Of(series));
        Assert.Equal((1, 2L, 3), (series.AniListId, series.MalId, series.MangaBakaId));
        Assert.Equal(0, series.HardcoverId); // numbers single books
    }

    [Fact]
    public void BooksDisagree_NothingIsFilled()
    {
        var series = Books(0, 0);
        Rescan(series, 85, 86);
        Assert.Equal(0, series.AniListId);
    }

    [Fact]
    public void BooksMatchedAgain_TheSeriesFollows_EvenWhenDoneOneAtATime()
    {
        var series = Books(85, 85);
        series.AniListId = 85;
        Rescan(series, 99);
        Assert.Equal(85, series.AniListId);
        Rescan(series, 99, 99);
        Assert.Equal(99, series.AniListId);
    }

    [Fact]
    public void SetByHand_IsKept()
    {
        var series = Books(85);
        series.AniListId = 7;
        Rescan(series, 99);
        Assert.Equal(7, series.AniListId);
    }
}
