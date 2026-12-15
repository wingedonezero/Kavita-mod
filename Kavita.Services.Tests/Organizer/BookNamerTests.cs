using System.Text;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Naming;
using Kavita.Services.Scanner;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: names built from the default patterns, and Kavita's own parser reading them back
/// </summary>
public class BookNamerTests
{
    private readonly BookNamer _namer = new();

    private static readonly NamingInput DeathMarch = new()
    {
        Kind = BookKind.Volume,
        Series = "Death March to the Parallel World Rhapsody",
        Title = "Death March to the Parallel World Rhapsody, Vol. 1",
        Volume = "1",
        Year = "2017",
        StartYear = "2013",
        Publisher = "Yen Press",
        Crc32 = "a1b2c3d4",
        Extension = "epub",
    };

    [Fact]
    public void Volume_DefaultPattern()
    {
        var name = _namer.Build(DeathMarch);

        Assert.Equal("Death March to the Parallel World Rhapsody (2013)", name.Folder);
        Assert.Equal("Death March to the Parallel World Rhapsody Vol. 01 - (Yen Press) (2017) (A1B2C3D4).epub", name.FileName);
    }

    [Fact]
    public void Volume_Edition_GoesInFolderAndFile()
    {
        var name = _namer.Build(DeathMarch with { Edition = "Revised Edition", Year = "2021" });

        Assert.Equal("Death March to the Parallel World Rhapsody (2013) [Revised Edition]", name.Folder);
        Assert.Equal("Death March to the Parallel World Rhapsody Vol. 01 [Revised Edition] - (Yen Press) (2021) (A1B2C3D4).epub", name.FileName);
    }

    [Theory]
    [InlineData("1.5", "Vol. 01.5 ")]
    [InlineData("1-3", "Vol. 01-03 ")]
    [InlineData("12", "Vol. 12 ")]
    [InlineData("001", "Vol. 01 ")]
    public void Volume_Padding(string volume, string expected)
    {
        Assert.Contains(expected, _namer.Build(DeathMarch with { Volume = volume }).FileName);
    }

    [Fact]
    public void Volume_TitleOnlyWhenItDiffersFromSeries()
    {
        var name = _namer.Build(new NamingInput
        {
            Kind = BookKind.Volume, Series = "Sword Art Online", Title = "Aincrad",
            Volume = "1", Year = "2014", StartYear = "2009", Publisher = "Yen Press", Crc32 = "5E6F7A8B", Extension = "epub",
        });

        Assert.Equal("Sword Art Online Vol. 01 - Aincrad - (Yen Press) (2014) (5E6F7A8B).epub", name.FileName);
    }

    [Fact]
    public void SeriesBook_NamedByTitle_InTheSeriesFolder()
    {
        var name = _namer.Build(new NamingInput
        {
            Kind = BookKind.SeriesBook, Series = "The Lord of the Rings", Title = "The Fellowship of the Ring",
            Volume = "1", Year = "1954", StartYear = "1954", Publisher = "Allen & Unwin", Crc32 = "5E6F7A8B", Extension = "epub",
        });

        Assert.Equal("The Lord of the Rings (1954)", name.Folder);
        Assert.Equal("The Fellowship of the Ring (1954) - (Allen & Unwin) (5E6F7A8B).epub", name.FileName);
        Assert.Throws<ArgumentException>(() => _namer.Build(new NamingInput { Kind = BookKind.SeriesBook, Title = "No Series" }));
    }

    [Fact]
    public void MissingParts_LeaveNoStrayPunctuation()
    {
        Assert.Equal("Death March to the Parallel World Rhapsody Vol. 01 - (A1B2C3D4).epub",
            _namer.Build(DeathMarch with { Publisher = null, Year = " " }).FileName);
        Assert.Equal("Death March to the Parallel World Rhapsody Vol. 01.epub",
            _namer.Build(DeathMarch with { Publisher = null, Year = null, Crc32 = null }).FileName);
        Assert.Equal("Death March to the Parallel World Rhapsody",
            _namer.Build(DeathMarch with { StartYear = null }).Folder);
    }

    [Fact]
    public void Chapter_DefaultPattern()
    {
        var input = new NamingInput
        {
            Kind = BookKind.Chapter, Series = "Solo Leveling", Number = "1", Year = "2018", StartYear = "2018",
            Publisher = "D&C Media", Crc32 = "A1B2C3D4", Extension = "cbz",
        };

        Assert.Equal("Solo Leveling Ch. 001 - (D&C Media) (2018) (A1B2C3D4).cbz", _namer.Build(input).FileName);
        Assert.Equal("Solo Leveling Vol. 01 Ch. 001 - (D&C Media) (2018) (A1B2C3D4).cbz", _namer.Build(input with { Volume = "1" }).FileName);
    }

    [Fact]
    public void Issue_DefaultPattern()
    {
        var name = _namer.Build(new NamingInput
        {
            Kind = BookKind.Issue, Series = "Batman", Number = "1", Year = "2016", StartYear = "2016",
            Publisher = "DC Comics", Crc32 = "A1B2C3D4", Extension = "CBZ",
        });

        Assert.Equal("Batman (2016)", name.Folder);
        Assert.Equal("Batman (2016) #001 - (DC Comics) (2016) (A1B2C3D4).cbz", name.FileName);
    }

    [Fact]
    public void Single_DefaultPattern()
    {
        var name = _namer.Build(new NamingInput
        {
            Kind = BookKind.Single, Title = "Single Book Title", Year = "2019", Publisher = "Publisher",
            Crc32 = "0C1D2E3F", Extension = "pdf",
        });

        Assert.Equal("Single Book Title (2019)", name.Folder);
        Assert.Equal("Single Book Title (2019) - (Publisher) (0C1D2E3F).pdf", name.FileName);
        Assert.Equal("Single Book Title (2019)/Single Book Title (2019) - (Publisher) (0C1D2E3F).pdf", name.RelativePath);
    }

    [Fact]
    public void IllegalCharacters_AreCleaned_AndNeverMakeFolders()
    {
        var name = _namer.Build(DeathMarch with { Series = "Fate/Zero: Part \"One\"?", Title = null, Publisher = "A|B" });

        Assert.Equal("Fate-Zero - Part 'One' (2013)", name.Folder);
        Assert.StartsWith("Fate-Zero - Part 'One' Vol. 01 - (AB)", name.FileName);
        Assert.DoesNotContain("/", name.FileName);
    }

    [Fact]
    public void NestedFolders_FromPattern()
    {
        var patterns = new NamingPatterns { SeriesFolder = "{Publisher}/{Series}" };

        Assert.Equal("Yen Press/Death March to the Parallel World Rhapsody", _namer.Build(DeathMarch, patterns).Folder);
    }

    [Fact]
    public void LongNames_AreShortened_KeepingTheExtension()
    {
        var name = _namer.Build(DeathMarch with { Series = new string('あ', 200) });

        Assert.True(Encoding.UTF8.GetByteCount(name.FileName) <= NameCleaner.MaxComponentBytes);
        Assert.True(Encoding.UTF8.GetByteCount(name.Folder) <= NameCleaner.MaxComponentBytes);
        Assert.EndsWith(".epub", name.FileName);
    }

    /// <summary>The title gives way first, then the series name; what tells books apart never does</summary>
    [Fact]
    public void LongNames_KeepNumberPublisherYearAndChecksum()
    {
        var series = string.Join(' ', Enumerable.Repeat("Reincarnated", 12));
        var name = _namer.Build(DeathMarch with { Series = series, Title = "The Long Road Back to the Royal Capital and Beyond", Volume = "3" });
        Assert.StartsWith(series + " Vol. 03 - The Long ", name.FileName);
        Assert.EndsWith(" - (Yen Press) (2017) (A1B2C3D4).epub", name.FileName);
        Assert.True(Encoding.UTF8.GetByteCount(name.FileName) <= NameCleaner.MaxComponentBytes);

        var longer = _namer.Build(DeathMarch with { Series = series + " " + series, Title = "The Long Road", Volume = "3" });
        Assert.EndsWith(" Vol. 03 - (Yen Press) (2017) (A1B2C3D4).epub", longer.FileName);
        Assert.EndsWith("Reincarnated (2013)", longer.Folder);

        // A title left out because it repeats the series does not come back when names are shortened
        var repeated = _namer.Build(DeathMarch with { Series = series + " " + series, Title = series + " " + series + ", Vol. 3" });
        Assert.Contains("Reincarnated Vol. 01 - (Yen Press)", repeated.FileName);

        var single = _namer.Build(new NamingInput { Kind = BookKind.Single, Title = series + " " + series, Year = "2019", Publisher = "P", Crc32 = "0C1D2E3F", Extension = "pdf" });
        Assert.EndsWith("Reincarnated (2019) - (P) (0C1D2E3F).pdf", single.FileName);
    }

    [Theory]
    [InlineData("I Am Gotham", "Batman (2016) #001 - I Am Gotham - (DC Comics)")]
    [InlineData("Batman #1", "Batman (2016) #001 - (DC Comics)")]
    [InlineData("Issue 1", "Batman (2016) #001 - (DC Comics)")]
    [InlineData("#1", "Batman (2016) #001 - (DC Comics)")]
    [InlineData("Part One", "Batman (2016) #001 - Part One - (DC Comics)")]
    public void IssueTitle_OnlyWhenItSaysSomething(string title, string expected)
    {
        Assert.StartsWith(expected, _namer.Build(new NamingInput
        {
            Kind = BookKind.Issue, Series = "Batman", Title = title, Number = "1", StartYear = "2016", Publisher = "DC Comics", Extension = "cbz",
        }).FileName);
    }

    [Fact]
    public void WriterAndFormat_CanBeUsed()
    {
        var patterns = new NamingPatterns { Single = "{Title}< by {Writer}>< [{Format}]>" };
        var book = new NamingInput { Kind = BookKind.Single, Title = "Emma", Writer = "Jane Austen", Format = "Digital", Extension = "epub" };
        Assert.Equal("Emma by Jane Austen [Digital].epub", _namer.Build(book, patterns).FileName);
        Assert.Equal("Emma.epub", _namer.Build(book with { Writer = null, Format = null }, patterns).FileName);
    }

    [Fact]
    public void MissingRequiredDetails_Throw()
    {
        Assert.Throws<ArgumentException>(() => _namer.Build(DeathMarch with { Volume = null }));
        Assert.Throws<ArgumentException>(() => _namer.Build(new NamingInput { Kind = BookKind.Issue, Series = "X" }));
        Assert.Throws<ArgumentException>(() => _namer.Build(new NamingInput { Kind = BookKind.Single }));
    }

    [Theory]
    [InlineData("{Series} Vol. {Volume:00}", 0)]
    [InlineData("{Sereis}", 1)]
    [InlineData("{Volume:xx}", 1)]
    [InlineData("<a <{Series}>>", 2)]
    [InlineData("{Series", 1)]
    [InlineData("{Series}>", 1)]
    public void Validate_ReportsProblems(string pattern, int errors)
    {
        Assert.Equal(errors, _namer.Validate(pattern).Count);
    }

    [Fact]
    public void DefaultPatterns_AreValid()
    {
        foreach (var pattern in new[]
                 {
                     NamingPatterns.Defaults.SeriesFolder, NamingPatterns.Defaults.SingleFolder, NamingPatterns.Defaults.Volume,
                     NamingPatterns.Defaults.Chapter, NamingPatterns.Defaults.Issue, NamingPatterns.Defaults.Single,
                     NamingPatterns.Defaults.SeriesBook,
                 })
        {
            Assert.Empty(_namer.Validate(pattern));
        }
    }

    public static TheoryData<NamingInput, LibraryType, string, string, string> KavitaParserCases => new()
    {
        { DeathMarch, LibraryType.LightNovel, "Death March to the Parallel World Rhapsody", "1", Parser.DefaultChapter },
        { DeathMarch with { Volume = "1.5" }, LibraryType.LightNovel, "Death March to the Parallel World Rhapsody", "1.5", Parser.DefaultChapter },
        { DeathMarch with { Edition = "Revised Edition" }, LibraryType.LightNovel, "Death March to the Parallel World Rhapsody", "1", Parser.DefaultChapter },
        {
            new NamingInput { Kind = BookKind.Volume, Series = "Sword Art Online", Title = "Aincrad", Volume = "1", Year = "2014", Publisher = "Yen Press", Crc32 = "5E6F7A8B", Extension = "epub" },
            LibraryType.LightNovel, "Sword Art Online", "1", Parser.DefaultChapter
        },
        {
            new NamingInput { Kind = BookKind.Chapter, Series = "Solo Leveling", Number = "12", Volume = "2", Year = "2018", Publisher = "D&C Media", Crc32 = "A1B2C3D4", Extension = "cbz" },
            LibraryType.Manga, "Solo Leveling", "2", "12"
        },
        {
            new NamingInput { Kind = BookKind.Issue, Series = "Captain China", Number = "1", Year = "1950", StartYear = "1950", Publisher = "Avon", Crc32 = "A1B2C3D4", Extension = "cbz" },
            LibraryType.ComicVine, "Captain China", Parser.LooseLeafVolume, "1"
        },
        {
            new NamingInput { Kind = BookKind.Issue, Series = "Batman", Title = "I Am Gotham", Number = "12", Year = "2016", StartYear = "2016", Publisher = "DC Comics", Crc32 = "A1B2C3D4", Extension = "cbz" },
            LibraryType.ComicVine, "Batman", Parser.LooseLeafVolume, "12"
        },
        {
            new NamingInput { Kind = BookKind.Chapter, Series = "Solo Leveling", Title = "The Weakest Hunter", Number = "12", Year = "2018", Publisher = "D&C Media", Crc32 = "A1B2C3D4", Extension = "cbz" },
            LibraryType.Manhwa, "Solo Leveling", Parser.LooseLeafVolume, "12"
        },
        {
            new NamingInput { Kind = BookKind.Single, Title = "Single Book Title", Year = "2019", Publisher = "Publisher", Crc32 = "0C1D2E3F", Extension = "epub" },
            LibraryType.Book, "Single Book Title", Parser.LooseLeafVolume, Parser.DefaultChapter
        },
    };

    /// <summary>
    /// Kavita falls back on the file name for anything without metadata inside, so the names must parse right
    /// </summary>
    [Theory]
    [MemberData(nameof(KavitaParserCases))]
    public void KavitaParsesTheNamesBack(NamingInput input, LibraryType type, string series, string volume, string chapter)
    {
        var fileName = _namer.Build(input).FileName;

        Assert.Equal(series, Parser.ParseSeries(fileName, type));
        Assert.Equal(volume, Parser.ParseVolume(fileName, type));
        Assert.Equal(chapter, Parser.ParseChapter(fileName, type));
    }
}
