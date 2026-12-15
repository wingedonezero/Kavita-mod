using Flurl.Http.Testing;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Providers;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: each provider read against real answers saved from its API (14 December 2026, in
/// Test Data/ProviderSamples), checking that every field it gives lands in the right place in the book's record.
/// The full field-by-field mapping is in docs: provider field, record field, and which file formats can hold it.
/// </summary>
/// <remarks>The providers cache series in memory, shared by every test: these classes never run at once</remarks>
[Collection("Provider caches")]
public class ProviderSampleTests
{
    public ProviderSampleTests()
    {
        // Other tests use the same ids with made-up answers; start each test with nothing cached
        RanobeDbProvider.ClearCache();
        MangaBakaProvider.ClearCache();
    }

    private static string Sample(string name) =>
        File.ReadAllText(Path.Join(Directory.GetCurrentDirectory(), "../../../Test Data/ProviderSamples", name));

    [Fact]
    public async Task RanobeDb_RealBook_MapsEveryField()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/book/12350").RespondWith(Sample("ranobedb-book-12350.json"));
        http.ForCallsTo("*/series/3464").RespondWith(Sample("ranobedb-series-3464.json"));
        http.ForCallsTo("*/release/*").RespondWith(Sample("ranobedb-release-24300.json"));

        var match = await new RanobeDbProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "ranobedb", ProviderId = "12350" });
        var m = match!.Metadata;

        Assert.Equal("Death March to the Parallel World Rhapsody", m.Series);
        Assert.Equal("1", m.Volume);
        Assert.Equal(["Hiro Ainana"], m.Writers!);
        Assert.Equal(["shri"], m.Illustrators!);
        Assert.Equal(["Jenny McKeon"], m.Translators!);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("Yen On", m.Imprint);
        Assert.Equal("KADOKAWA", m.OriginalPublisher);
        Assert.Equal("2014-03", m.OriginalReleaseDate);
        Assert.Equal("ja", m.OriginalLanguage);
        Assert.Equal("デスマーチからはじまる異世界狂想曲", m.LocalizedSeries);
        Assert.Equal("Death March kara Hajimaru Isekai Kyousoukyoku", m.RomanizedSeries);
        Assert.Equal("Death March kara Hajimaru Isekai Kyousoukyoku", m.RomanizedTitle);
        Assert.Equal("light-novel", m.SeriesType);
        Assert.NotNull(m.Isbn);
        Assert.NotNull(m.PageCount);
        Assert.Equal("ongoing", m.Status);
        Assert.Contains("Action", m.Genres!);
        Assert.Equal("Q21015467", m.Identifiers!["wikidata"]);
        Assert.Equal("86345", m.Identifiers["anilist"]);
        Assert.True(m.Identifiers.ContainsKey("ranobedb-release"));
        Assert.Contains(m.WebLinks!, l => l.Contains("yenpress.com"));
    }

    [Fact]
    public async Task AniList_RealSeries_MapsEveryField()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*graphql.anilist.co*").RespondWith(Sample("anilist-media-104973.json"));

        var match = await new AniListProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "anilist", ProviderId = "104973" });
        var m = match!.Metadata;

        Assert.Equal("The Reason Why Raeliana Ended Up at the Duke's Mansion", m.Series);
        Assert.Equal("그녀가 공작저로 가야 했던 사정", m.LocalizedSeries);
        Assert.Equal("Geunyeoga Gongjakjeoro Gaya Haetdeon Sajeong", m.RomanizedSeries);
        Assert.Contains("Why Raeliana Ended Up at the Duke's Mansion", m.OtherSeriesNames!);
        Assert.Equal(81, m.Rating);
        Assert.Equal("manhwa", m.SeriesType);
        Assert.Equal("ltr", m.ReadingDirection);
        Assert.Equal("ko", m.OriginalLanguage);
        Assert.Equal("Raeliana McMillan", m.Characters![0]);
        Assert.NotEmpty(m.Writers!);
        Assert.NotEmpty(m.Genres!);
        Assert.Equal("104973", m.Identifiers!["anilist"]);
    }

    [Fact]
    public async Task MangaBaka_RealVolume_MapsEveryField()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/series/3938/works*").RespondWith(Sample("mangabaka-works-3938.json"));
        http.ForCallsTo("*/series/3938").RespondWith(Sample("mangabaka-series-3938.json"));
        var provider = new MangaBakaProvider();
        // The series is read first, as the series window does, so the provider knows which series the work is in
        var series = await provider.GetSeriesAsync(new MetadataDetailsRequestDto { Provider = "mangabaka", ProviderId = "3938" });
        Assert.Equal("manhwa", series!.SeriesType); // suggests the Manhwa library

        var match = await provider.GetDetailsAsync(new MetadataDetailsRequestDto
        {
            Provider = "mangabaka", ProviderId = "019dca9c-48c9-71b4-82f5-be88c410579e",
        });
        var m = match!.Metadata;

        Assert.Equal("1", m.Volume);
        Assert.Equal("9781975341084", m.Isbn);
        Assert.Equal("2022-06-28", m.ReleaseDate);
        Assert.Equal(272, m.PageCount);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("Daum", m.OriginalPublisher);
        Assert.Equal("Geunyeoga Gongjagjeolo Gaya Haessdeon Sajeong", m.RomanizedSeries);
        Assert.NotEmpty(m.OtherSeriesNames!);
        Assert.Equal(82.7, m.Rating);
        Assert.Equal("manhwa", m.SeriesType);
        Assert.Equal("ltr", m.ReadingDirection);
        Assert.Equal("print", m.ReleaseFormat);
        Assert.Equal("26016", m.Identifiers!["ann"]);
        Assert.Equal("104973", m.Identifiers["anilist"]);
        Assert.Contains(m.WebLinks!, l => l.Contains("yenpress.com"));
    }

    [Fact]
    public async Task OpenLibrary_RealEdition_MapsEveryField()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/books/OL37023159M.json").RespondWith(Sample("openlibrary-edition-OL37023159M.json"));
        http.ForCallsTo("*/works/OL27207908W.json").RespondWith(Sample("openlibrary-work-OL27207908W.json"));
        http.ForCallsTo("*/authors/OL6655521A.json").RespondWith(Sample("openlibrary-author-OL6655521A.json"));
        http.ForCallsTo("*/authors/OL10192819A.json").RespondWith(Sample("openlibrary-author-OL10192819A.json"));

        var match = await new OpenLibraryProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "openlibrary", ProviderId = "OL37023159M" });
        var m = match!.Metadata;

        Assert.StartsWith("Why Raeliana Ended Up at the Duke's Mansion", m.Title);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("2022-06-21", m.ReleaseDate);
        Assert.Equal("9781975341084", m.Isbn);
        Assert.Equal(304, m.PageCount);
        Assert.Equal("print", m.ReleaseFormat);
        Assert.Equal(2, m.Writers!.Count);
        Assert.Equal("OL37023159M", m.Identifiers!["openlibrary"]);
        Assert.Equal("OL27207908W", m.Identifiers["openlibrary-work"]);
    }
}

/// <summary>Kavita-mod: the fields added 14 December, as ComicInfo holds them</summary>
public class ComicInfoNewFieldsTests
{
    [Theory]
    [InlineData("rtl", "manga", "YesAndRightToLeft")]
    [InlineData("ltr", "manhwa", "Yes")]
    [InlineData(null, "comic", "No")]
    [InlineData(null, "light-novel", null)]
    public void Manga_FollowsReadingDirectionAndType(string? direction, string? type, string? expected)
    {
        Assert.Equal(expected, Kavita.Services.Organizer.Metadata.ComicInfoEditor.Manga(direction, type));
    }

    [Fact]
    public void Rating_IsWrittenOnComicInfosFiveStarScale_AndReadingDirectionAsManga()
    {
        var xml = System.Text.Encoding.UTF8.GetString(Kavita.Services.Organizer.Metadata.ComicInfoEditor.Apply(null,
            new BookMetadata { Series = "S", Rating = 82.7, ReadingDirection = "rtl", PageCount = 272 }));

        Assert.Contains("<CommunityRating>4.1</CommunityRating>", xml);
        Assert.Contains("<Manga>YesAndRightToLeft</Manga>", xml);
        // A printed page count is not the number of images in the file: it stays in the record only
        Assert.DoesNotContain("<PageCount>", xml);
    }
}

/// <summary>Kavita-mod: reading back what the writers put into files, for the editor's "in the file" markers</summary>
public class BookMetadataReaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "kavita-mod-reader-" + Guid.NewGuid().ToString("N"));

    public BookMetadataReaderTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        GC.SuppressFinalize(this);
    }

    private static readonly BookMetadata Details = new()
    {
        Title = "Vol. 1", Series = "Death March", Volume = "1", Writers = ["Hiro Ainana"], Translators = ["Jenny McKeon"],
        Illustrators = ["shri"], Publisher = "Yen Press", Imprint = "Yen On", Language = "en", ReleaseDate = "2017-01-31",
        Summary = "A programmer wakes up in a fantasy world.", Isbn = "9780316556132", Genres = ["Action"], Tags = ["Isekai"],
        OriginalTitle = "デスマーチ", OriginalLanguage = "ja", LocalizedSeries = "デスマーチ", Rating = 80, ReadingDirection = "rtl",
        Identifiers = new Dictionary<string, string> { ["ranobedb"] = "12350" },
    };

    private static BookMetadataWriteResult Write(string path) =>
        new Kavita.Services.Organizer.BookMetadataWriter(NSubstitute.Substitute.For<Microsoft.Extensions.Logging.ILogger<Kavita.Services.Organizer.BookMetadataWriter>>())
            .Write(path, Details);

    [Fact]
    public void Epub3_ReadsBackWhatWasWritten()
    {
        var path = Path.Combine(_folder, "book.epub");
        File.Copy(Path.Join(Directory.GetCurrentDirectory(), "Test Data/AesopsFables.epub"), path);
        Assert.True(Write(path).Success);

        var read = Kavita.Services.Organizer.Metadata.BookMetadataReader.Read(path);

        Assert.Equal("EPUB 3", read.Format);
        var m = read.Current!;
        Assert.Equal("Vol. 1", m.Title);
        Assert.Equal("Death March", m.Series);
        Assert.Equal("1", m.Volume);
        Assert.Equal(["Hiro Ainana"], m.Writers!);
        Assert.Equal(["Jenny McKeon"], m.Translators!);
        Assert.Equal(["shri"], m.Illustrators!);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("2017-01-31", m.ReleaseDate);
        Assert.Equal("9780316556132", m.Isbn);
        Assert.Contains("Isekai", m.Tags!);
        Assert.Equal("デスマーチ", m.OriginalTitle);
        Assert.Equal("デスマーチ", m.LocalizedSeries);
        Assert.Equal("12350", m.Identifiers!["ranobedb"]);
        // An EPUB has no place for these; the editor shows them as kept in the record only
        Assert.DoesNotContain("imprint", read.Holds);
        Assert.DoesNotContain("rating", read.Holds);
    }

    [Fact]
    public void Cbz_ReadsBackWhatWasWritten()
    {
        var path = Path.Combine(_folder, "book.cbz");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        using (var stream = zip.CreateEntry("001.jpg").Open()) stream.Write([1, 2, 3]);
        Assert.True(Write(path).Success);

        var read = Kavita.Services.Organizer.Metadata.BookMetadataReader.Read(path);

        Assert.Equal("ComicInfo", read.Format);
        var m = read.Current!;
        Assert.Equal("Death March", m.Series);
        Assert.Equal("Yen On", m.Imprint);
        Assert.Equal(["shri"], m.Illustrators!);
        Assert.Equal(80, m.Rating);
        Assert.Equal("rtl", m.ReadingDirection);
        Assert.Equal("2017-01-31", m.ReleaseDate);
        Assert.Contains("imprint", read.Holds);
        Assert.DoesNotContain("originalTitle", read.Holds);
    }
}

/// <summary>Kavita-mod: values a file holds in forms other than the editor's own</summary>
public class OddFileValuesTests
{
    [Theory]
    [InlineData("2017-01-31T00:00:00Z", "2017-01-31")]
    [InlineData("2017-01", "2017-01")]
    [InlineData("January 31, 2017", "2017-01-31")]
    [InlineData("Spring 2015", "2015")]
    [InlineData("unknown", null)]
    public void FileDates_BecomeTheEditorsForm(string inFile, string? expected)
    {
        Assert.Equal(expected, Kavita.Services.Organizer.Metadata.BookMetadataReader.Date(inFile));
    }

    [Theory]
    [InlineData("761941333355", "761941333355")]             // a comic's 12-digit UPC
    [InlineData("76194133335500111", "76194133335500111")]   // with its 5-digit add-on
    [InlineData("0-316-55613-6", "9780316556132")]           // an ISBN-10 becomes its ISBN-13
    public void ComicInfo_TakesAnyTradeNumber(string gtin, string written)
    {
        var xml = System.Text.Encoding.UTF8.GetString(Kavita.Services.Organizer.Metadata.ComicInfoEditor.Apply(null,
            new BookMetadata { Series = "S", Isbn = gtin }));

        Assert.Contains($"<GTIN>{written}</GTIN>", xml);
    }
}

/// <summary>Kavita-mod: ComicInfo dates and ISBNs a file may hold in odd forms</summary>
public class OddComicInfoTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "kavita-mod-odd-" + Guid.NewGuid().ToString("N") + ".cbz");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
        GC.SuppressFinalize(this);
    }

    private string Read(string comicInfo)
    {
        using (var zip = System.IO.Compression.ZipFile.Open(_path, System.IO.Compression.ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open())) writer.Write(comicInfo);
        return Kavita.Services.Organizer.Metadata.BookMetadataReader.Read(_path).Current?.ReleaseDate ?? "(none)";
    }

    [Theory]
    [InlineData("<Year>1950?</Year><Month>3</Month>", "1950-03")]
    [InlineData("<Year>-1</Year>", "(none)")]
    [InlineData("<Year>1950</Year><Month>Spring</Month><Day>4</Day>", "1950")]
    public void OddYears_ReadAsAYearOrNothing(string fields, string expected)
    {
        Assert.Equal(expected, Read($"<ComicInfo><Series>S</Series>{fields}</ComicInfo>"));
    }

    [Theory]
    [InlineData("book.epub", "12345", true)]
    [InlineData("book.epub", "978-0-316-55613-2", false)]
    [InlineData("book.cbz", "761941333355", false)]
    [InlineData("book.cbz", "none", true)]
    public void IsbnThatCannotBeWritten_IsSaid(string file, string isbn, bool said)
    {
        Assert.Equal(said, Kavita.Services.Organizer.BookFiling.IsbnNotWritten(file, isbn) != null);
    }
}
