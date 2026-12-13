using System.IO.Compression;
using System.Text;
using Kavita.Services.Organizer;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: content fingerprints must ignore metadata and packaging, but not content
/// </summary>
public class FileFingerprintTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kavita-mod-fp-" + Guid.NewGuid().ToString("N"));

    private const string Container =
        """<?xml version="1.0"?><container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""";

    public FileFingerprintTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private string MakeEpub(string name, string publisher = "Publisher A", string chapterText = "Chapter one",
        bool mimetypeFirst = true, CompressionLevel level = CompressionLevel.Optimal, bool reverseOrder = false)
    {
        var path = Path.Combine(_dir, name);
        var entries = new List<(string Name, string Text)>
        {
            ("META-INF/container.xml", Container),
            ("OEBPS/content.opf", $"<package version=\"3.0\"><metadata><dc:publisher>{publisher}</dc:publisher></metadata></package>"),
            ("OEBPS/chapter1.xhtml", $"<html><body><p>{chapterText}</p></body></html>"),
            ("OEBPS/chapter2.xhtml", "<html><body><p>Chapter two</p></body></html>"),
        };
        if (reverseOrder) entries.Reverse();

        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        if (mimetypeFirst) WriteEntry(archive, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        foreach (var (entryName, text) in entries)
        {
            WriteEntry(archive, entryName, text, level);
        }
        if (!mimetypeFirst) WriteEntry(archive, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);

        return path;
    }

    private static void WriteEntry(ZipArchive archive, string name, string text, CompressionLevel level)
    {
        var entry = archive.CreateEntry(name, level);
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(text));
    }

    [Fact]
    public void Crc32_MatchesKnownValue()
    {
        var path = Path.Combine(_dir, "check.txt");
        File.WriteAllText(path, "123456789");

        var (crc, sha, bytes) = FileFingerprint.HashWholeFile(path);

        Assert.Equal("CBF43926", crc);
        Assert.Equal("15e2b0d3c33891ebb0f1ef609ec419420c20e320ce94c65fbc8c3312448eb225", sha);
        Assert.Equal(9, bytes);
    }

    [Fact]
    public void Epub_MetadataEdit_KeepsFingerprint_ChangesFileChecksum()
    {
        var path = MakeEpub("book.epub");
        var before = FileFingerprint.Compute(path);

        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var opf = archive.GetEntry("OEBPS/content.opf")!;
            using var stream = opf.Open();
            stream.SetLength(0);
            stream.Write(Encoding.UTF8.GetBytes("<package version=\"3.0\"><metadata><dc:publisher>Publisher B</dc:publisher></metadata></package>"));
        }
        var after = FileFingerprint.Compute(path);

        Assert.StartsWith("z1:", before.ContentFingerprint);
        Assert.Equal(before.ContentFingerprint, after.ContentFingerprint);
        Assert.NotEqual(before.FileCrc32, after.FileCrc32);
        Assert.NotEqual(before.FileSha256, after.FileSha256);
    }

    [Fact]
    public void Epub_ContentEdit_ChangesFingerprint()
    {
        var original = FileFingerprint.Compute(MakeEpub("a.epub"));
        var edited = FileFingerprint.Compute(MakeEpub("b.epub", chapterText: "Chapter one, edited"));

        Assert.NotEqual(original.ContentFingerprint, edited.ContentFingerprint);
    }

    [Fact]
    public void Epub_Repacked_KeepsFingerprint()
    {
        var original = FileFingerprint.Compute(MakeEpub("a.epub"));
        var repacked = FileFingerprint.Compute(MakeEpub("b.epub", mimetypeFirst: false,
            level: CompressionLevel.NoCompression, reverseOrder: true));

        Assert.Equal(original.ContentFingerprint, repacked.ContentFingerprint);
        Assert.NotEqual(original.FileSha256, repacked.FileSha256);
    }

    [Fact]
    public void Cbz_ComicInfoEdit_KeepsFingerprint()
    {
        string Make(string name, string series)
        {
            var path = Path.Combine(_dir, name);
            using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
            WriteEntry(archive, "001.jpg", "image one", CompressionLevel.NoCompression);
            WriteEntry(archive, "002.jpg", "image two", CompressionLevel.NoCompression);
            WriteEntry(archive, "ComicInfo.xml", $"<ComicInfo><Series>{series}</Series></ComicInfo>", CompressionLevel.Optimal);
            return path;
        }

        var a = FileFingerprint.Compute(Make("a.cbz", "Series A"));
        var b = FileFingerprint.Compute(Make("b.cbz", "Series B"));

        Assert.Equal(a.ContentFingerprint, b.ContentFingerprint);
        Assert.NotEqual(a.FileCrc32, b.FileCrc32);
    }

    [Fact]
    public void ZipWithWrongExtension_IsStillTreatedAsZip()
    {
        var epub = MakeEpub("a.epub");
        var renamed = Path.Combine(_dir, "a.cbr");
        File.Copy(epub, renamed);

        Assert.Equal(FileFingerprint.Compute(epub).ContentFingerprint, FileFingerprint.Compute(renamed).ContentFingerprint);
    }

    [Fact]
    public void NonZip_UsesWholeFileHash()
    {
        var path = Path.Combine(_dir, "book.pdf");
        File.WriteAllText(path, "%PDF-1.7 not really a pdf");

        var result = FileFingerprint.Compute(path);

        Assert.Equal($"f1:{result.FileSha256}", result.ContentFingerprint);
        Assert.Null(result.Error);
    }

    [Fact]
    public void BrokenZip_ReportsError_KeepsFileChecksums()
    {
        var path = Path.Combine(_dir, "broken.epub");
        File.WriteAllBytes(path, [(byte)'P', (byte)'K', 3, 4, 1, 2, 3, 4, 5, 6, 7, 8]);

        var result = FileFingerprint.Compute(path);

        Assert.Null(result.ContentFingerprint);
        Assert.NotNull(result.Error);
        Assert.Equal(8, result.FileCrc32.Length);
    }
}
