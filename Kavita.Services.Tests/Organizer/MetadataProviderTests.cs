using Flurl.Http.Testing;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Providers;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: reading provider answers, with canned responses shaped like the real APIs (checked 13 December 2026)
/// </summary>
/// <remarks>The providers cache series in memory, shared by every test: these classes never run at once</remarks>
[Collection("Provider caches")]
public class MetadataProviderTests
{
    public MetadataProviderTests()
    {
        // The sample tests use the same ids with real answers; start each test with nothing cached
        RanobeDbProvider.ClearCache();
        MangaBakaProvider.ClearCache();
    }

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

    /// <summary>A series with a side book ("Ex") between its main volumes, as Death March has</summary>
    private const string RanobeSeriesWithSideBook = """
        {"series":{"id":9001,"title":"Side Book Series","c_start_date":20140399,
          "staff":[{"role_type":"author","name":"愛七ひろ","romaji":"Ainana Hiro"}],
          "books":[{"id":9101,"sort_order":1,"book_type":"main","title":"Side Book Series, Vol. 1","image":{"filename":"v1.jpg"},"c_release_dates":{"en":20170131}},
                   {"id":9102,"sort_order":2,"book_type":"main","title":"Side Book Series, Vol. 2"},
                   {"id":9103,"sort_order":3,"book_type":"sub","title":"Side Book Series Ex"},
                   {"id":9104,"sort_order":4,"book_type":"main","title":"Side Book Series, Vol. 3"}]}}
        """;

    [Fact]
    public async Task RanobeDb_SeriesSearch_NumbersOnlyMainVolumes_SideBooksHaveNone()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/series?q=*").RespondWith("""
            {"series":[{"id":9001,"sim_score":1,"title":"Side Book Series","c_start_date":20140399,"c_num_books":4,"olang":"ja",
                        "book":{"image":{"filename":"v1.jpg"}}}]}
            """);
        http.ForCallsTo("*/series/9001").RespondWith(RanobeSeriesWithSideBook);
        var provider = new RanobeDbProvider();

        var found = await provider.SearchSeriesAsync(new MetadataSearchDto { Provider = "ranobedb", Query = "side book" });
        var listed = Assert.Single(found);
        Assert.Equal("Side Book Series", listed.Title);
        Assert.Equal(4, listed.BookCount);
        Assert.Empty(listed.Books);

        var series = await provider.GetSeriesAsync(new MetadataDetailsRequestDto { Provider = "ranobedb", ProviderId = "9001" });
        Assert.NotNull(series);
        Assert.Equal("9001", series!.ProviderId);
        Assert.Equal(2014, series.StartYear);
        Assert.Equal("Hiro Ainana", series.Authors); // given name first, as English covers print it
        Assert.Equal(["1", "2", null, "3"], series.Books.Select(b => b.Volume));
        Assert.Equal([false, false, true, false], series.Books.Select(b => b.IsExtra));
        Assert.Equal(2017, series.Books[0].Year);
        Assert.Equal("2017-01-31", series.Books[0].ReleaseDate);
        Assert.Equal([true, false, false, false], series.Books.Select(b => b.InLanguage));
    }

    [Fact]
    public async Task RanobeDb_Details_AfterASideBook_GivesThePrintedVolumeNumber()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/book/9104").RespondWith(RanobeBook.Replace("\"id\":12975", "\"id\":9104").Replace("\"id\":3464", "\"id\":9001"));
        http.ForCallsTo("*/series/9001").RespondWith(RanobeSeriesWithSideBook);
        http.ForCallsTo("*/release/3").RespondWith(RanobeRelease);

        var match = await new RanobeDbProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "ranobedb", ProviderId = "9104" });

        Assert.Equal("3", match!.Metadata.Volume);
    }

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
        Assert.Equal(["Hiro Ainana"], m.Writers!); // given name first, as English covers print it
        Assert.Equal(["Jenny McKeon"], m.Translators!);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("9780316556149", m.Isbn);
        Assert.Equal("2017-05-23", m.ReleaseDate);
        Assert.Equal("en", m.Language);
        Assert.Equal(["Action"], m.Genres!);
        Assert.Equal(["Isekai"], m.Tags!);
        Assert.Equal(["shri"], m.Illustrators!);
        Assert.Equal("Living in a gamelike world.", m.Summary);
        Assert.Equal("12975", m.Identifiers!["ranobedb"]);
        Assert.Equal("3464", m.Identifiers!["ranobedb-series"]);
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

    /// <summary>Shaped like AniList's real answer for this manhwa (checked 13 December 2026)</summary>
    private const string AniListRaeliana = """
        {"data":{"Media":{"id":104973,"idMal":118646,"format":"MANGA","countryOfOrigin":"KR","status":"FINISHED","volumes":9,
          "isAdult":false,"siteUrl":"https://anilist.co/manga/104973",
          "title":{"romaji":"Geunyeoga Gongjakjeoro Gaya Haetdeon Sajeong","english":"The Reason Why Raeliana Ended Up at the Duke's Mansion","native":"그녀가 공작저로 가야 했던 사정"},
          "synonyms":["Why Raeliana Ended Up at the Duke's Mansion"],
          "description":"Raeliana is <i>reborn</i> in a novel&#039;s world...<br><br>\nShe will survive, no matter what!<br><br>\n(Source: Yen Press)",
          "startDate":{"year":2017,"month":7,"day":10},
          "genres":["Comedy","Drama","Mystery","Romance"],
          "tags":[{"name":"Isekai","rank":90,"isMediaSpoiler":false,"isGeneralSpoiler":false,"isAdult":false,"category":"Setting-Universe"},
                  {"name":"Full Color","rank":95,"isMediaSpoiler":false,"isGeneralSpoiler":false,"isAdult":false,"category":"Technical"},
                  {"name":"Secret Identity","rank":70,"isMediaSpoiler":true,"isGeneralSpoiler":false,"isAdult":false,"category":"Theme-Other"},
                  {"name":"Nobility","rank":40,"isMediaSpoiler":false,"isGeneralSpoiler":false,"isAdult":false,"category":"Theme-Other"}],
          "staff":{"edges":[{"role":"Story & Art","node":{"name":{"full":"Go-Rae"}}},{"role":"Original Story","node":{"name":{"full":"Milcha"}}},
                            {"role":"Translator (English)","node":{"name":{"full":"David Odell"}}}]},
          "coverImage":{"extraLarge":"https://img.example/cover.jpg"},
          "externalLinks":[{"site":"Yen Press","url":"https://yenpress.com/series/raeliana","type":"INFO","language":"English"},
                           {"site":"Official Site","url":"https://page.kakao.com/x","type":"INFO","language":"Korean"},
                           {"site":"Tappytoon","url":"https://tappytoon.com/x","type":"STREAMING","language":"English"}]}}}
        """;

    [Fact]
    public async Task AniList_Details_MapsTheSeries_ByTheResearchedRules()
    {
        using var http = new HttpTest();
        http.ForCallsTo("https://graphql.anilist.co").RespondWith(AniListRaeliana);

        var match = await new AniListProvider().GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "anilist", ProviderId = "104973" });

        var m = match!.Metadata;
        Assert.Equal("The Reason Why Raeliana Ended Up at the Duke's Mansion", m.Series);
        Assert.Equal("그녀가 공작저로 가야 했던 사정", m.LocalizedSeries);
        Assert.Equal("Raeliana is reborn in a novel's world...\n\nShe will survive, no matter what!", m.Summary);
        Assert.Equal(["Go-Rae", "Milcha"], m.Writers!);
        Assert.Equal(["Go-Rae"], m.Pencillers!);
        Assert.Equal(["David Odell"], m.Translators!);
        Assert.Equal(["Isekai"], m.Tags!); // no spoiler, technical or low-rank tags
        Assert.Equal(["Comedy", "Drama", "Mystery", "Romance"], m.Genres!);
        Assert.Equal("completed", m.Status);
        Assert.Equal(9, m.Count);
        Assert.Equal("ko", m.OriginalLanguage);
        Assert.Equal("en", m.Language);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Null(m.Volume); // AniList knows the series only
        Assert.Null(m.AgeRating);
        Assert.Equal("104973", m.Identifiers!["anilist"]);
        Assert.Equal("118646", m.Identifiers!["mal"]);
        Assert.Contains("https://yenpress.com/series/raeliana", m.WebLinks!);
        Assert.DoesNotContain("https://tappytoon.com/x", m.WebLinks!);
        Assert.Equal("2017", match.StartYear);

        var series = await new AniListProvider().GetSeriesAsync(new MetadataDetailsRequestDto { Provider = "anilist", ProviderId = "104973" });
        Assert.False(series!.PerVolume);
        Assert.Equal("Manhwa · Completed · 9 volumes", series.Note);
    }

    /// <summary>Trimmed from MangaBaka's real answers for this manhwa (13 December 2026)</summary>
    private const string MangaBakaSeries = """
        {"status":200,"data":{"id":9938,"state":"active","canonical_url":"https://mangabaka.org/manhwa/9938/Raeliana",
          "title":"Why Raeliana Ended Up at the Duke’s Mansion","native_title":"그녀가 공작저로 가야 했던 사정","romanized_title":"Geunyeoga",
          "cover":{"raw":{"url":"https://images.example/c"}},"authors":["Go-Rae","Milcha"],"artists":["Go-Rae"],
          "description":"Eunha Park thought...\n\n*Source: Yen Press, Vol. 1*","year":2017,"status":"completed",
          "content_rating":"safe","type":"manhwa","original_language":"ko","final_volume":"9",
          "publishers":[{"name":"Kakao","type":"Original","language":"ko"},{"name":"Yen Press","type":"English","language":"en","note":"9 Volumes"}],
          "genres":["fantasy","romance"],
          "tags_v2":[{"name":"Fake Engagement","is_spoiler":false,"is_genre":false,"weight":"defining","content_rating":"safe"},
                     {"name":"Terrorism","is_spoiler":true,"is_genre":false,"weight":"defining","content_rating":"safe"},
                     {"name":"Romance","is_spoiler":false,"is_genre":true,"weight":"core","content_rating":"safe"},
                     {"name":"Guns","is_spoiler":false,"is_genre":false,"weight":"incidental","content_rating":"safe"}],
          "source":{"anilist":{"id":104973},"my_anime_list":{"id":118646},"manga_updates":{"id":"d5ohj6w"},"kitsu":{"id":54519}}}}
        """;

    private const string MangaBakaWorks = """
        {"status":200,"pagination":{"next":null},"data":[
          {"id":"w1p","series_id":9938,"count_type":"main","sequence_string":"1","sequence_numeric":1,"release_date":"2022-06-28",
           "identifiers":[{"id":"9781975341084","name":"isbn"}],"pages":272,"description":{"desc":"Vol 1 blurb."},
           "links":[{"type":"publisher","link":"https://yenpress.com/titles/1"}],
           "collections":[{"medium":"paperback","language":{"iso":"en"},"publisher":{"name":"Yen Press"}}]},
          {"id":"w1d","series_id":9938,"count_type":"main","sequence_string":"1","sequence_numeric":1,"release_date":"2022-06-28",
           "identifiers":[{"id":"9781975341091","name":"isbn"}],"pages":272,"description":{"desc":"Vol 1 blurb."},
           "links":[],"collections":[{"medium":"digital","language":{"iso":"en"},"publisher":{"name":"Yen Press"}}]},
          {"id":"w2d","series_id":9938,"count_type":"main","sequence_string":"2","sequence_numeric":2,"release_date":"2022-11-22",
           "identifiers":[{"id":"9781975341114","name":"isbn"}],"pages":272,"description":null,
           "links":[],"collections":[{"medium":"digital","language":{"iso":"en"},"publisher":{"name":"Yen Press"}}]},
          {"id":"wfr","series_id":9938,"count_type":"main","sequence_string":"1","sequence_numeric":1,"release_date":"2023-01-01",
           "identifiers":[],"collections":[{"medium":"paperback","language":{"iso":"fr"},"publisher":{"name":"Kbooks"}}]}]}
        """;

    [Fact]
    public async Task MangaBaka_ListsEachVolume_DigitalFirst_AndMapsTheDetails()
    {
        using var http = new HttpTest();
        http.ForCallsTo("*/series/9938").RespondWith(MangaBakaSeries);
        http.ForCallsTo("*/series/9938/works*").RespondWith(MangaBakaWorks);
        var provider = new MangaBakaProvider();

        var series = await provider.GetSeriesAsync(new MetadataDetailsRequestDto { Provider = "mangabaka", ProviderId = "9938" });

        Assert.True(series!.PerVolume);
        Assert.Equal("Why Raeliana Ended Up at the Duke's Mansion", series.Title); // straight apostrophe
        Assert.Equal(["w1d", "w2d"], series.Books.Select(b => b.ProviderId)); // English only, digital preferred
        Assert.Equal(["1", "2"], series.Books.Select(b => b.Volume));
        Assert.Equal("Manhwa · Completed · 9 volumes", series.Note);

        var match = await provider.GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "mangabaka", ProviderId = "w1d" });
        var m = match!.Metadata;
        Assert.Equal("1", m.Volume);
        Assert.Equal("9781975341091", m.Isbn);
        Assert.Equal("2022-06-28", m.ReleaseDate);
        Assert.Equal("digital", m.ReleaseFormat);
        Assert.Equal("Yen Press", m.Publisher);
        Assert.Equal("Vol 1 blurb.", m.Summary);
        Assert.Equal(["Go-Rae", "Milcha"], m.Writers!);
        Assert.Equal(["Go-Rae"], m.Pencillers!);
        Assert.Equal(["Fantasy", "Romance"], m.Genres!);
        Assert.Equal(["Fake Engagement"], m.Tags!); // no spoilers, genres or minor tags
        Assert.Equal(9, m.Count);
        Assert.Equal("ko", m.OriginalLanguage);
        Assert.Equal("104973", m.Identifiers!["anilist"]);
        Assert.Equal("d5ohj6w", m.Identifiers!["mangaupdates"]);
        Assert.Equal("9938", m.Identifiers!["mangabaka"]);
        Assert.Equal("w1d", m.Identifiers!["mangabaka-work"]);

        // The series alone: its own summary without the closing source note
        var seriesOnly = await provider.GetDetailsAsync(new MetadataDetailsRequestDto { Provider = "mangabaka", ProviderId = "9938" });
        Assert.Equal("Eunha Park thought...", seriesOnly!.Metadata.Summary);
        Assert.Null(seriesOnly.Metadata.Volume);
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
