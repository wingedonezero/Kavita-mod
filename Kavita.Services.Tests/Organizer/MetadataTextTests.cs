using Kavita.Services.Organizer;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: one casing rule for genre and tag names from every source
/// </summary>
public class MetadataTextTests
{
    [Theory]
    [InlineData("fantasy", "Fantasy")]
    [InlineData("slice of life", "Slice of Life")]
    [InlineData("based on a novel", "Based on a Novel")]
    [InlineData("the end of the world", "The End of the World")]
    [InlineData("op protagonist", "OP Protagonist")]
    [InlineData("sci-fi", "Sci-Fi")]
    [InlineData("4-koma", "4-koma")]
    [InlineData("lgbtq+ themes", "LGBTQ+ Themes")]
    [InlineData("  male   protagonist ", "Male Protagonist")]
    [InlineData("Slice of Life", "Slice of Life")] // capitals given by the source are kept
    [InlineData("Webtoon/Webcomic", "Webtoon/Webcomic")]
    [InlineData("isekai", "Isekai")]
    public void FixCase(string input, string expected)
    {
        Assert.Equal(expected, MetadataText.FixCase(input));
    }

    [Fact]
    public void FixCase_List_DropsRepeatsThatDifferOnlyInCase()
    {
        Assert.Equal(["Fantasy", "Romance"], MetadataText.FixCase(["fantasy", "Fantasy", "romance"])!);
        Assert.Null(MetadataText.FixCase((IList<string>?) null));
    }
}

/// <summary>Kavita-mod: putting right what older records got wrong</summary>
public class BookRecordCleanupTests
{
    [Fact]
    public void OldRecord_GetsCasingAndMangaBakaIdsPutRight()
    {
        var old = new Kavita.Models.Organizer.BookMetadata
        {
            Genres = ["action", "Drama"], Tags = ["op protagonist"],
            Identifiers = new Dictionary<string, string> { ["mangabaka"] = "019dca9c-48ea-7889-ba6d-7ea6c494add2", ["anilist"] = "104973" },
            WebLinks = ["https://mangabaka.org/manhwa/3938/Why-Raeliana-Ended-Up-at-the-Duke-s-Mansion"],
        };

        var (cleaned, changed) = Kavita.Services.Organizer.BookRecordCleanup.Clean(old);

        Assert.True(changed);
        Assert.Equal(["Action", "Drama"], cleaned.Genres!);
        Assert.Equal("3938", cleaned.Identifiers!["mangabaka"]);
        Assert.Equal("019dca9c-48ea-7889-ba6d-7ea6c494add2", cleaned.Identifiers["mangabaka-work"]);
        Assert.Equal("104973", cleaned.Identifiers["anilist"]);
    }

    [Fact]
    public void CleanRecord_IsLeftAlone()
    {
        var good = new Kavita.Models.Organizer.BookMetadata
        {
            Genres = ["Action"], Identifiers = new Dictionary<string, string> { ["mangabaka"] = "3938" },
        };

        Assert.False(Kavita.Services.Organizer.BookRecordCleanup.Clean(good).Changed);
    }
}

/// <summary>Kavita-mod: laying a provider's details over a book's, as Refresh and the editor's match do</summary>
public class RecordMergeTests
{
    private static readonly Kavita.Models.Organizer.BookMetadata Now = new()
    {
        Title = "Vol. 1", Publisher = "Yen Press", Tags = ["Time-Travel", "Isekai"],
        Identifiers = new Dictionary<string, string> { ["ranobedb"] = "12350" },
    };

    private static readonly Kavita.Models.Organizer.BookMetadata Provider = new()
    {
        Title = "Death March, Vol. 1", Publisher = "Yen On", Imprint = "Yen On", PageCount = 217,
        Tags = ["time travel", "Harem"], Identifiers = new Dictionary<string, string> { ["ranobedb"] = "99", ["wikidata"] = "Q1" },
    };

    [Fact]
    public void FillGaps_KeepsWhatIsThere_FillsEmptyFields_AddsNewListValues()
    {
        var (merged, changes) = Kavita.Services.Organizer.RecordMerge.Merge(Now, Provider, replace: false);

        Assert.Equal("Vol. 1", merged.Title);
        Assert.Equal("Yen Press", merged.Publisher);
        Assert.Equal("Yen On", merged.Imprint);
        Assert.Equal(217, merged.PageCount);
        Assert.Equal(["Time-Travel", "Isekai", "Harem"], merged.Tags!);
        Assert.Equal("12350", merged.Identifiers!["ranobedb"]);
        Assert.Equal("Q1", merged.Identifiers["wikidata"]);
        Assert.Equal(["identifiers", "imprint", "pageCount", "tags"], changes.Select(c => c.Field).Order().ToArray());
    }

    [Fact]
    public void Replace_TakesEveryFieldTheProviderHas_ButListsStillMerge()
    {
        var (merged, _) = Kavita.Services.Organizer.RecordMerge.Merge(Now, Provider, replace: true);

        Assert.Equal("Death March, Vol. 1", merged.Title);
        Assert.Equal("Yen On", merged.Publisher);
        Assert.Equal(["Time-Travel", "Isekai", "Harem"], merged.Tags!);
        Assert.Equal("99", merged.Identifiers!["ranobedb"]);
    }

    [Fact]
    public void NothingNew_NoChanges()
    {
        var (_, changes) = Kavita.Services.Organizer.RecordMerge.Merge(Now, Now, replace: false);

        Assert.Empty(changes);
    }
}
