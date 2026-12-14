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
