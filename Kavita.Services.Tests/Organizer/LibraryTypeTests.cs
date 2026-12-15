using Kavita.API.Services.Plus;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Extensions;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer;
using Kavita.Services.Reading;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: Manhwa and Manhua libraries work like Manga everywhere the server decides by library type
/// </summary>
public class LibraryTypeTests
{
    public static TheoryData<LibraryType> NewTypes => [LibraryType.Manhwa, LibraryType.Manhua];

    [Theory]
    [MemberData(nameof(NewTypes))]
    public void NewTypes_AreReadAndLabelledLikeManga(LibraryType type)
    {
        foreach (var name in new[]
                 {
                     "Solo Leveling Ch. 001 - (Kakao) (2018) (5E6F7A8B).cbz", "Solo Leveling c012.cbz", "Solo Leveling v02 c012.5.cbz",
                     "Why Raeliana Ended Up at the Duke's Mansion Vol. 03 - (Yen Press) (2023) (5E6F7A8B).cbz",
                 })
        {
            Assert.Equal(Parser.ParseSeries(name, LibraryType.Manga), Parser.ParseSeries(name, type));
            Assert.Equal(Parser.ParseVolume(name, LibraryType.Manga), Parser.ParseVolume(name, type));
            Assert.Equal(Parser.ParseChapter(name, LibraryType.Manga), Parser.ParseChapter(name, type));
        }

        Assert.Equal("Chapter", ReaderService.FormatChapterName(type));
        Assert.Equal(LibraryType.Manga.ConvertToPlusMediaFormat(MangaFormat.Archive), type.ConvertToPlusMediaFormat(MangaFormat.Archive));
        Assert.Equal(BookKind.Chapter, ImportService.DefaultKind(type, new BookMetadata { Series = "S", Number = "1" }));
        Assert.Equal(BookKind.Volume, ImportService.DefaultKind(type, new BookMetadata { Series = "S", Volume = "1" }));
    }

    /// <summary>A type missing from one of these throws, or leaves a library that cannot be made</summary>
    [Fact]
    public void EveryType_IsKnownEverywhere()
    {
        foreach (var type in Enum.GetValues<LibraryType>())
        {
            Assert.NotEmpty(ReaderService.FormatChapterName(type));
            Assert.Contains(type, type.ConvertToPlusMediaFormat(MangaFormat.Archive).ConvertToLibraryTypes());
            Assert.NotEmpty(KavitaPlusConfiguration.MetadataProvidersForLibraryTypes[type]);
            Assert.NotEmpty(Parser.ParseSeries("Solo Leveling c001.cbz", type));
        }
    }
}
