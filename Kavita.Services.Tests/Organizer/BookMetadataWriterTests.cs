using System.IO.Abstractions;
using System.IO.Compression;
using System.Text;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer;
using Kavita.Services.Organizer.Metadata;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: metadata written into EPUB and CBZ must be read back by Kavita itself, must not change the content
/// fingerprint, and must leave the original untouched on failure
/// </summary>
public class BookMetadataWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kavita-mod-writer-" + Guid.NewGuid().ToString("N"));
    private readonly BookMetadataWriter _writer = new(Substitute.For<ILogger<BookMetadataWriter>>());
    private readonly BookService _bookService;
    private readonly ArchiveService _archiveService;

    private const string Container =
        """<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""";

    private const string Epub2Opf = """
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://www.idpf.org/2007/opf" unique-identifier="id" version="2.0">
          <metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">
            <dc:title>Old Title</dc:title>
            <dc:creator opf:role="aut">Old Author</dc:creator>
            <dc:creator opf:role="ill">Some Illustrator</dc:creator>
            <dc:language>en</dc:language>
            <dc:identifier id="id">http://example.org/book/1</dc:identifier>
            <!-- keep this comment -->
            <meta name="cover" content="cover-image"/>
          </metadata>
          <manifest><item id="c1" href="chapter1.xhtml" media-type="application/xhtml+xml"/></manifest>
          <spine><itemref idref="c1"/></spine>
        </package>
        """;

    private const string Epub3Opf = """
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://www.idpf.org/2007/opf" unique-identifier="pub-id" version="3.0">
          <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:title id="t1">Old Title</dc:title>
            <meta refines="#t1" property="title-type">main</meta>
            <dc:creator id="c1">Old Author</dc:creator>
            <meta refines="#c1" property="role" scheme="marc:relators">aut</meta>
            <dc:language>en</dc:language>
            <dc:identifier id="pub-id">urn:uuid:12345678-1234-1234-1234-123456789012</dc:identifier>
            <meta property="belongs-to-collection" id="s1">Old Series</meta>
            <meta refines="#s1" property="collection-type">series</meta>
            <meta refines="#s1" property="group-position">9</meta>
            <meta property="dcterms:modified">2020-01-01T00:00:00Z</meta>
          </metadata>
          <manifest>
            <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="c1" href="chapter1.xhtml" media-type="application/xhtml+xml"/>
          </manifest>
          <spine><itemref idref="c1"/></spine>
        </package>
        """;

    private static readonly BookMetadata Sample = new()
    {
        Title = "Pride and Prejudice",
        Series = "Austen Novels",
        Volume = "2",
        Writers = ["Jane Austen"],
        Translators = ["A Translator"],
        Publisher = "Test House",
        Language = "en",
        ReleaseDate = "1813-01-28",
        Summary = "A novel of manners.",
        Isbn = "978-0-14-143951-8",
        Genres = ["Romance", "Classics"],
    };

    public BookMetadataWriterTests()
    {
        Directory.CreateDirectory(_dir);
        var directoryService = new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem());
        var imageService = new ImageService(Substitute.For<ILogger<ImageService>>(), directoryService);
        _bookService = new BookService(Substitute.For<ILogger<BookService>>(), directoryService, imageService,
            Substitute.For<IMediaErrorService>(), Substitute.For<IUnitOfWork>());
        _archiveService = new ArchiveService(Substitute.For<ILogger<ArchiveService>>(), directoryService, imageService,
            Substitute.For<IMediaErrorService>());
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private string MakeEpub(string name, string opf, bool mimetypeFirst = true)
    {
        var path = Path.Combine(_dir, name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        if (mimetypeFirst) Write(archive, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        Write(archive, "META-INF/container.xml", Container, CompressionLevel.Optimal);
        if (!mimetypeFirst) Write(archive, "mimetype", "application/epub+zip", CompressionLevel.Optimal);
        Write(archive, "OEBPS/content.opf", opf.Trim(), CompressionLevel.Optimal);
        Write(archive, "OEBPS/chapter1.xhtml",
            "<?xml version=\"1.0\"?><html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>c</title></head><body><p>It is a truth universally acknowledged.</p></body></html>",
            CompressionLevel.Optimal);
        Write(archive, "OEBPS/nav.xhtml",
            "<?xml version=\"1.0\"?><html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\"><head><title>n</title></head><body><nav epub:type=\"toc\"><ol><li><a href=\"chapter1.xhtml\">One</a></li></ol></nav></body></html>",
            CompressionLevel.Optimal);

        return path;
    }

    private static void Write(ZipArchive archive, string name, string text, CompressionLevel level)
    {
        using var stream = archive.CreateEntry(name, level).Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }

    private string MakeCbz(string name, string? comicInfo)
    {
        var path = Path.Combine(_dir, name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        Write(archive, "pages/001.jpg", "image one", CompressionLevel.NoCompression);
        Write(archive, "pages/002.jpg", "image two", CompressionLevel.NoCompression);
        if (comicInfo != null) Write(archive, "ComicInfo.xml", comicInfo, CompressionLevel.Optimal);

        return path;
    }

    private static string Opf(string path) =>
        Encoding.UTF8.GetString(ZipPackaging.ReadEntry(path, "OEBPS/content.opf")!);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Epub_KavitaReadsBackWhatWasWritten(bool epub3)
    {
        var path = MakeEpub("book.epub", epub3 ? Epub3Opf : Epub2Opf);
        var before = FileFingerprint.Compute(path);

        var result = _writer.Write(path, Sample);

        Assert.True(result.Success, result.Error);
        Assert.False(result.PackagingFixed);
        Assert.Equal(before.ContentFingerprint, result.ContentFingerprint);
        Assert.NotEqual(before.FileCrc32, result.FileCrc32After);

        var info = _bookService.GetComicInfo(path);
        Assert.NotNull(info);
        Assert.Equal("Pride and Prejudice", info.Title);
        Assert.Equal("Austen Novels", info.Series);
        Assert.Equal("2", info.Volume);
        Assert.Contains("Jane Austen", info.Writer);
        Assert.DoesNotContain("Old Author", info.Writer);
        // Kavita-mod: Kavita's reader now honours EPUB 2 opf:role too, so a translator is never read as a writer
        Assert.Contains("A Translator", info.Translator);
        Assert.DoesNotContain("A Translator", info.Writer);
        if (!epub3) Assert.Contains("opf:role=\"trl\">A Translator", Opf(path));
        Assert.Equal("Test House", info.Publisher);
        Assert.Equal("en", info.LanguageISO);
        Assert.Equal(1813, info.Year);
        Assert.Equal(1, info.Month);
        Assert.Equal(28, info.Day);
        Assert.Equal("A novel of manners.", info.Summary);
        Assert.Equal("9780141439518", info.Isbn);
        Assert.Contains("romance", info.Genre);
    }

    [Fact]
    public void Epub2_KeepsUnrelatedMetadata_AndUniqueIdentifier()
    {
        var path = MakeEpub("book.epub", Epub2Opf);

        Assert.True(_writer.Write(path, Sample).Success);
        var opf = Opf(path);

        Assert.Contains("<!-- keep this comment -->", opf);
        Assert.Contains("Some Illustrator", opf);
        Assert.Contains("<meta name=\"cover\" content=\"cover-image\"", opf);
        Assert.Contains("<metadata xmlns:dc=", opf); // prefixes kept as written, not rewritten to opf:metadata
        Assert.DoesNotContain("<opf:meta", opf);
        Assert.Contains("http://example.org/book/1", opf);
        Assert.Contains("opf:role=\"aut\">Jane Austen", opf);
        Assert.Contains("name=\"calibre:series\" content=\"Austen Novels\"", opf);
        Assert.Contains("opf:scheme=\"ISBN\">9780141439518", opf);
    }

    [Fact]
    public void Epub_OnlyTheMetadataBlockChanges()
    {
        var path = MakeEpub("book.epub", Epub2Opf);
        var before = Opf(path);

        Assert.True(_writer.Write(path, Sample).Success);
        var after = Opf(path);

        static string Outside(string opf) =>
            opf[..opf.IndexOf("<metadata", StringComparison.Ordinal)] + opf[opf.IndexOf("</metadata>", StringComparison.Ordinal)..];

        Assert.Equal(Outside(before), Outside(after));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", after);
        Assert.Contains("<dc:language>en</dc:language>", after);
        Assert.Contains("<meta name=\"cover\" content=\"cover-image\"/>", after); // own empty-element style kept
    }

    [Fact]
    public void Epub3_ReplacesSeriesAndUpdatesModified()
    {
        var path = MakeEpub("book.epub", Epub3Opf);

        Assert.True(_writer.Write(path, Sample).Success);
        var opf = Opf(path);

        Assert.DoesNotContain("Old Series", opf);
        Assert.DoesNotContain(">9<", opf);
        Assert.Contains("property=\"belongs-to-collection\"", opf);
        Assert.Contains("property=\"group-position\">2<", opf);
        Assert.DoesNotContain("2020-01-01T00:00:00Z", opf);
        Assert.Contains("urn:uuid:12345678-1234-1234-1234-123456789012", opf);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(opf, "dcterms:modified"));
    }

    [Fact]
    public void Epub_WritingTwice_GivesTheSameResult()
    {
        var path = MakeEpub("book.epub", Epub3Opf);
        Assert.True(_writer.Write(path, Sample).Success);
        var first = System.Text.RegularExpressions.Regex.Replace(Opf(path), @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z", "");

        Assert.True(_writer.Write(path, Sample).Success);
        var second = System.Text.RegularExpressions.Regex.Replace(Opf(path), @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z", "");

        Assert.Equal(first, second);
    }

    [Fact]
    public void Epub_NullFieldsAreLeftAlone()
    {
        var path = MakeEpub("book.epub", Epub3Opf);

        Assert.True(_writer.Write(path, new BookMetadata { Publisher = "Only This" }).Success);
        var info = _bookService.GetComicInfo(path)!;

        Assert.Equal("Old Title", info.Title);
        Assert.Equal("Old Series", info.Series);
        Assert.Equal("9", info.Volume);
        Assert.Equal("Only This", info.Publisher);
    }

    [Fact]
    public void Epub_BadPackaging_IsFixed_ContentUnchanged()
    {
        var path = MakeEpub("book.epub", Epub3Opf, mimetypeFirst: false);
        Assert.False(ZipPackaging.HasCorrectEpubPackaging(path));
        var before = FileFingerprint.Compute(path);

        var result = _writer.Write(path, Sample);

        Assert.True(result.Success, result.Error);
        Assert.True(result.PackagingFixed);
        Assert.True(ZipPackaging.HasCorrectEpubPackaging(path));
        Assert.Equal(before.ContentFingerprint, FileFingerprint.Compute(path).ContentFingerprint);
        Assert.Null(ZipPackaging.VerifyAllEntries(path));
        Assert.Equal("Pride and Prejudice", _bookService.GetComicInfo(path)!.Title);
    }

    [Fact]
    public void Cbz_WithoutComicInfo_GetsOne_KavitaReadsIt()
    {
        var path = MakeCbz("issue.cbz", null);
        var before = FileFingerprint.Compute(path);

        var result = _writer.Write(path, Sample with { Number = "3" });

        Assert.True(result.Success, result.Error);
        Assert.Equal(before.ContentFingerprint, result.ContentFingerprint);
        var info = _archiveService.GetComicInfo(path);
        Assert.NotNull(info);
        Assert.Equal("Austen Novels", info.Series);
        Assert.Equal("3", info.Number);
        Assert.Equal("2", info.Volume);
        Assert.Equal("Test House", info.Publisher);
        Assert.Equal(1813, info.Year);
    }

    [Fact]
    public void Cbz_ExistingComicInfo_KeepsUnknownElements_AndOrder()
    {
        var path = MakeCbz("issue.cbz", """
            <?xml version="1.0" encoding="utf-8"?>
            <ComicInfo>
              <Series>Old</Series>
              <Notes>Scanned by someone</Notes>
              <PageCount>2</PageCount>
              <CustomThing>keep me</CustomThing>
            </ComicInfo>
            """);

        Assert.True(_writer.Write(path, new BookMetadata { Series = "New", Title = "A Title", Publisher = "Pub" }).Success);
        var xml = Encoding.UTF8.GetString(ZipPackaging.ReadEntry(path, "ComicInfo.xml")!);

        Assert.Contains("<CustomThing>keep me</CustomThing>", xml);
        Assert.Contains("<Notes>Scanned by someone</Notes>", xml);
        Assert.True(xml.IndexOf("<Title>", StringComparison.Ordinal) < xml.IndexOf("<Series>", StringComparison.Ordinal));
        Assert.True(xml.IndexOf("<Publisher>", StringComparison.Ordinal) < xml.IndexOf("<PageCount>", StringComparison.Ordinal));
        Assert.Equal("New", _archiveService.GetComicInfo(path)!.Series);
    }

    private static readonly BookMetadata Full = Sample with
    {
        Illustrators = ["shri"],
        Tags = ["isekai", "harem"],
        OriginalTitle = "デスマーチ 2",
        OriginalLanguage = "ja",
        LocalizedSeries = "デスマーチからはじまる異世界狂想曲",
        Identifiers = new Dictionary<string, string> { ["ranobedb"] = "12975", ["anilist"] = "86345" },
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Epub_PeopleAsContributors_IdsTagsAndOriginalTitle(bool epub3)
    {
        var path = MakeEpub("book.epub", epub3 ? Epub3Opf : Epub2Opf);

        Assert.True(_writer.Write(path, Full).Success);
        var opf = Opf(path);

        // Only writers are dc:creator; other readers show every creator as an author
        Assert.Contains(">Jane Austen</dc:creator>", opf);
        Assert.Contains(">A Translator</dc:contributor>", opf);
        Assert.Contains(">shri</dc:contributor>", opf);
        Assert.DoesNotContain("Some Illustrator", opf);
        Assert.Contains("<dc:subject>isekai</dc:subject>", opf);
        Assert.Contains("<dc:subject>Romance</dc:subject>", opf);
        if (epub3)
        {
            Assert.Contains(">ranobedb:12975</dc:identifier>", opf);
            Assert.Contains(">anilist:86345</dc:identifier>", opf);
            Assert.Contains("property=\"alternate-script\" xml:lang=\"ja\">デスマーチ 2</meta>", opf);
            Assert.Contains("property=\"alternate-script\" xml:lang=\"ja\">デスマーチからはじまる異世界狂想曲</meta>", opf);
        }
        else
        {
            Assert.Contains("opf:scheme=\"ranobedb\">12975</dc:identifier>", opf);
            Assert.DoesNotContain("alternate-script", opf);
        }

        // Kavita reads them back: translator, and the illustrator among the artists
        var info = _bookService.GetComicInfo(path)!;
        Assert.Equal("Jane Austen", info.Writer);
        Assert.Contains("A Translator", info.Translator);
        Assert.Contains("shri", info.CoverArtist);

        // Writing again replaces rather than repeats
        Assert.True(_writer.Write(path, Full).Success);
        var again = Opf(path);
        Assert.Equal(1, CountOf(again, ">shri</dc:contributor>"));
        Assert.Equal(1, CountOf(again, epub3 ? ">ranobedb:12975<" : ">12975<"));
    }

    [Fact]
    public void Epub_NewTitle_DropsStaleSortTitle()
    {
        var opf = Epub2Opf.Replace("<meta name=\"cover\"", "<meta name=\"calibre:title_sort\" content=\"Old Title, The\"/><meta name=\"cover\"");
        var path = MakeEpub("book.epub", opf);

        Assert.True(_writer.Write(path, Sample).Success);

        Assert.DoesNotContain("Old Title, The", Opf(path));
    }

    [Fact]
    public void Cbz_FollowsTheSchema_ForOtherReaders()
    {
        var path = MakeCbz("issue.cbz", null);

        Assert.True(_writer.Write(path, Full with
        {
            Volume = "2.5",
            Isbn = "0-316-55614-9",
            Writers = ["Oda, Eiichiro"],
            AgeRating = "Teen",
            WebLinks = ["https://example.org/a book"],
        }).Success);
        var xml = Encoding.UTF8.GetString(ZipPackaging.ReadEntry(path, "ComicInfo.xml")!);

        Assert.DoesNotContain("<Volume>", xml); // not a whole number
        Assert.Contains("<GTIN>9780316556149</GTIN>", xml); // ISBN-10 as ISBN-13
        Assert.Contains("<Writer>Oda Eiichiro</Writer>", xml); // a comma would make two people
        Assert.Contains("<Penciller>shri</Penciller>", xml);
        Assert.Contains("<Tags>isekai, harem</Tags>", xml);
        Assert.Contains("<AgeRating>Teen</AgeRating>", xml);
        Assert.Contains("<LocalizedSeries>デスマーチからはじまる異世界狂想曲</LocalizedSeries>", xml);
        Assert.Contains("<Web>https://example.org/a%20book https://ranobedb.org/book/12975 https://anilist.co/manga/86345</Web>", xml);
        Assert.True(xml.IndexOf("<LocalizedSeries>", StringComparison.Ordinal) < xml.IndexOf("<Summary>", StringComparison.Ordinal));

        var info = _archiveService.GetComicInfo(path)!;
        Assert.Equal("isekai, harem", info.Tags);
        Assert.Equal("9780316556149", info.GTIN);
    }

    private static int CountOf(string text, string part) =>
        (text.Length - text.Replace(part, string.Empty).Length) / part.Length;

    [Fact]
    public void Failure_LeavesOriginalUntouched_AndNoTempFiles()
    {
        var path = MakeEpub("book.epub", Epub3Opf);
        var before = File.ReadAllBytes(path);

        var result = _writer.Write(path, Sample with { ReleaseDate = "not a date" });

        Assert.False(result.Success);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(_dir, BookMetadataWriter.TempPrefix + "*"));
    }

    [Fact]
    public void NonZip_IsRefused()
    {
        var path = Path.Combine(_dir, "book.pdf");
        File.WriteAllText(path, "%PDF-1.7");

        Assert.False(_writer.Write(path, Sample).Success);
    }

    [Fact]
    public void Backup_KeepsTheOriginal()
    {
        var path = MakeEpub("book.epub", Epub3Opf);
        var original = File.ReadAllBytes(path);
        var backup = Path.Combine(_dir, "backup", "book.epub");

        var result = _writer.Write(path, Sample, backup);

        Assert.True(result.Success, result.Error);
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.NotEqual(original, File.ReadAllBytes(path));
    }
}
