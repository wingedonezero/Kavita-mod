using Kavita.Models.Organizer;
using Kavita.Services.Organizer;
using Kavita.Services.Organizer.Metadata;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: "The Witcher" sorts as "Witcher, The", by the articles of the book's own language
/// </summary>
public class SortNamesTests
{
    [Theory]
    [InlineData("The Witcher", "en", "Witcher, The")]
    [InlineData("A Silent Voice", null, "Silent Voice, A")]
    [InlineData("an unexpected Journey", "en-US", "unexpected Journey, an")]
    [InlineData("The Flash (2016)", "en", "Flash, The (2016)")]
    [InlineData("The 100", "en", "100, The")]
    [InlineData("The Apothecary Diaries", "ja", "Apothecary Diaries, The")] // an English title all the same
    [InlineData("Le Petit Prince", "fr", "Petit Prince, Le")]
    [InlineData("L'Étranger", "fr", "Étranger, L'")]
    [InlineData("L’Étranger", "fr", "Étranger, L’")]
    [InlineData("Die Verwandlung", "de", "Verwandlung, Die")]
    public void AnArticleGoesToTheEnd(string name, string? language, string expected) => Assert.Equal(expected, SortNames.For(name, language));

    [Theory]
    [InlineData("Solo Leveling", "en")]
    [InlineData("Die Hard", "en")]
    [InlineData("As Dusk Falls", "en")]
    [InlineData("Los Angeles", "en")]
    [InlineData("The Witcher", "fr")]
    [InlineData("Theodore", "en")]
    [InlineData("Another", "en")]
    [InlineData("A to Z", "en")]
    [InlineData("A & B", "en")]
    [InlineData("A", "en")]
    [InlineData("The", "en")]
    [InlineData("", "en")]
    [InlineData(null, "en")]
    public void EverythingElse_SortsAsItIs(string? name, string language) => Assert.Null(SortNames.For(name, language));

    [Fact]
    public void Files_GetTheAutomaticName_ATypedOneWins_AndAnOldOneGoes()
    {
        var automatic = BookFiling.ForWriting(new BookMetadata { Series = "The Witcher", Title = "The Last Wish", Language = "en" });
        Assert.Equal(("Witcher, The", "Last Wish, The"), (automatic.SeriesSort, automatic.TitleSort));
        var typed = BookFiling.ForWriting(new BookMetadata { Series = "The Witcher", SeriesSort = "Geralt 1", Title = "Emma" });
        Assert.Equal(("Geralt 1", ""), (typed.SeriesSort, typed.TitleSort)); // empty takes an old one out of the file
    }
}
