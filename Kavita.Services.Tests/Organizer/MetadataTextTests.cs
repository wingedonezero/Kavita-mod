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
