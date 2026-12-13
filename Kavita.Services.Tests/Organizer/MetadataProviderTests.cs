using Flurl.Http.Testing;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Providers;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: reading provider answers, with canned responses shaped like the real APIs (checked 13 December 2026)
/// </summary>
public class MetadataProviderTests
{
    private const string RanobeBook = """
        {"book":{"id":12975,"lang":"en","title":"Death March, Vol. 2","romaji":null,"title_orig":"デスマーチ","c_release_date":20140799,
          "description":"Living in a gamelike world.\n\n[From [Yen Press](https://yenpress.com)]",
          "image":{"filename":"cover2.jpg"},
          "titles":[{"title":"Death March to the Parallel World Rhapsody, Vol. 2","lang":"en"}],
          "editions":[{"eid":0,"lang":null,"staff":[{"role_type":"author","name":"愛七ひろ","romaji":"Ainana Hiro"},{"role_type":"artist","name":"shri","romaji":null}]},
                      {"eid":1,"lang":"en","staff":[{"role_type":"translator","name":"Jenny McKeon","romaji":null}]}],
          "releases":[{"id":1,"lang":"ja","format":"print","isbn13":"9784040701585","release_date":20140799},
                      {"id":2,"lang":"en","format":"print","isbn13":"9780316504645","release_date":20170523},
                      {"id":3,"lang":"en","format":"digital","isbn13":"9780316556149","release_date":20170523}],
          "publishers":[{"name":"Yen Press","publisher_type":"publisher","lang":"en"}],
          "series":{"id":3464,"title":"Death March to the Parallel World Rhapsody","tags":[{"name":"action","ttype":"genre"},{"name":"isekai","ttype":"tag"}],"books":[]}}}
        """;

    private const string RanobeSeries = """
        {"series":{"id":3464,"title":"Death March to the Parallel World Rhapsody","c_start_date":20140399,
          "books":[{"id":12350,"sort_order":1},{"id":12975,"sort_order":2}]}}
        """;

    private const string RanobeRelease = """
        {"release":{"id":3,"publishers":[{"name":"Yen On","publisher_type":"imprint"},{"name":"Yen Press","publisher_type":"publisher"}],"books":[]}}
        """;

    [Fact]
    public async Task RanobeDb_Details_PreferredLanguageDigitalRelease()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/book/12975").RespondWith(RanobeBook);
        http.ForCallsTo("*/series/3464").RespondWith(RanobeSeries);
        http.ForCallsTo("*/release/3").RespondWith(RanobeRelease);

        var match = await new RanobeDbProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "ranobedb", ProviderId = "12975" });

        Assert.NotNull(match);
        var m = match.Metadata;
        Assert.Equal("Death March to the Parallel World Rhapsody, Vol. 2", m.Title);
        Assert.Equal("Death March to the Parallel World Rhapsody", m.Series);
        Assert.Equal("2", m.Volume);
        Assert.Equal(["Ainana Hiro"], m.Writers!);
        Assert.Equal(["Jenny McKeon"], m.Translators!);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("9780316556149", m.Isbn);
        Assert.Equal("2017-05-23", m.ReleaseDate);
        Assert.Equal("en", m.Language);
        Assert.Equal(["action"], m.Genres!);
        Assert.Equal("Living in a gamelike world.\n\n[From Yen Press]", m.Summary);
        Assert.Equal("2014", match.StartYear);
        Assert.Equal("https://images.ranobedb.org/cover2.jpg", match.CoverUrl);
        Assert.Contains(match.Notes, n => n.Contains("en digital"));
    }

    [Fact]
    public async Task RanobeDb_Details_UnknownDayAndNoRelease_FallBackToTheBook()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/book/12975").RespondWith(RanobeBook);
        http.ForCallsTo("*/series/3464").RespondWith(RanobeSeries);

        var match = await new RanobeDbProvider().GetDetailsAsync(
            new MetadataDetailsRequestDto { Provider = "ranobedb", ProviderId = "12975", Language = "de" });

        Assert.Null(match!.Metadata.Isbn);
        Assert.Equal("2014-07", match.Metadata.ReleaseDate);
        Assert.Contains(match.Notes, n => n.Contains("No de release"));
    }

    [Fact]
    public async Task OpenLibrary_Edition_ReadsPublisherIsbnLanguageAndDescription()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/books/OL1M.json").RespondWith("""
            {"key":"/books/OL1M","title":"Pride and Prejudice","publishers":["Penguin Books"],"publish_date":"Jun 01, 2003",
             "isbn_13":["9780141439518"],"isbn_10":["0141439513"],"languages":[{"key":"/languages/fre"}],
             "works":[{"key":"/works/OL1W"}],"covers":[12645114],
             "description":{"type":"/type/text","value":"A novel.\r\n--back cover"}}
            """);
        http.ForCallsTo("*/works/OL1W.json").RespondWith("""
            {"title":"Pride and Prejudice","authors":[{"author":{"key":"/authors/OL1A"}}],
             "subjects":["Courtship","Fiction, Romance, Historical","England -- Fiction","Sisters"]}
            """);
        http.ForCallsTo("*/authors/OL1A.json").RespondWith("""{"name":"Jane Austen"}""");

        var match = await new OpenLibraryProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "openlibrary", ProviderId = "OL1M" });

        var m = match!.Metadata;
        Assert.Equal("Pride and Prejudice", m.Title);
        Assert.Equal(["Jane Austen"], m.Writers!);
        Assert.Equal("Penguin Books", m.Publisher);
        Assert.Equal("9780141439518", m.Isbn);
        Assert.Equal("fr", m.Language);
        Assert.Equal("2003-06-01", m.ReleaseDate);
        Assert.Equal("A novel.\n--back cover", m.Summary);
        Assert.Equal(["Courtship", "Sisters"], m.Genres!);
        Assert.Equal("https://covers.openlibrary.org/b/id/12645114-M.jpg", match.CoverUrl);
    }

    [Fact]
    public async Task OpenLibrary_Search_ListsWorks()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/search.json*").RespondWith("""
            {"numFound":1,"docs":[{"key":"/works/OL66554W","title":"Pride and Prejudice","author_name":["Jane Austen"],
              "first_publish_year":1813,"cover_i":14348537,"edition_count":4042}]}
            """);

        var results = await new OpenLibraryProvider().SearchAsync(new MetadataSearchDto { Provider = "openlibrary", Query = "pride" });

        var work = Assert.Single(results);
        Assert.Equal("OL66554W", work.ProviderId);
        Assert.Equal(1813, work.Year);
        Assert.Equal("Jane Austen", work.Authors);
        http.ShouldHaveCalled("*/search.json*").WithHeader("User-Agent", PoliteHttp.UserAgent);
    }
}
