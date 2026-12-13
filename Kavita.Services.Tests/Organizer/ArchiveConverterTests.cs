using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using Kavita.Services.Organizer;
using SharpCompress.Archives;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: repacking CBR, CB7 and CBT as CBZ keeps every file byte for byte
/// </summary>
public class ArchiveConverterTests : IDisposable
{
    private static readonly string TestData = Path.Join(Directory.GetCurrentDirectory(), "../../../Test Data/ArchiveService");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kavita-mod-convert-" + Guid.NewGuid().ToString("N"));

    public ArchiveConverterTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    [Theory]
    [InlineData("ComicInfos/ComicInfo_duplicateInfos.rar")]
    [InlineData("ComicInfos/ComicInfo_outside_root_SharpCompress.cb7")]
    public void RealArchives_RepackedByteForByte(string relative)
    {
        var source = Path.Join(TestData, relative);
        var target = Path.Join(_dir, "out.cbz");
        Assert.True(ArchiveConverter.NeedsConversion(source));

        var result = ArchiveConverter.ToCbz(source, target);

        Assert.True(result.Success, result.Error);
        Assert.Equal(Hashes(source), ZipHashes(target));
        Assert.False(ArchiveConverter.NeedsConversion(target));
    }

    [Fact]
    public void Tar_RepackedByteForByte_ImagesStored()
    {
        var source = Path.Join(_dir, "issue.cbt");
        using (var stream = File.Create(source))
        using (var tar = new TarWriter(stream))
        {
            foreach (var (name, text) in new[] { ("001.jpg", "page one"), ("sub/002.png", "page two"), ("notes.txt", "hello") })
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) };
                tar.WriteEntry(entry);
            }
        }
        var target = Path.Join(_dir, "issue.cbz");

        var result = ArchiveConverter.ToCbz(source, target);

        Assert.True(result.Success, result.Error);
        Assert.Equal(3, result.Files);
        Assert.Equal(Hashes(source), ZipHashes(target));
        using var zip = ZipFile.OpenRead(target);
        Assert.Equal(zip.GetEntry("001.jpg")!.Length, zip.GetEntry("001.jpg")!.CompressedLength); // stored, not recompressed
    }

    [Fact]
    public void EmptyRar_FailsCleanly()
    {
        var target = Path.Join(_dir, "empty.cbz");

        var result = ArchiveConverter.ToCbz(Path.Join(TestData, "Archives/winrar.rar"), target);

        Assert.False(result.Success);
        Assert.Contains("empty or damaged", result.Error);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void NotAnArchive_FailsAndLeavesNothingBehind()
    {
        var source = Path.Join(_dir, "broken.cbr");
        File.WriteAllText(source, "this is not a rar file");
        var target = Path.Join(_dir, "broken.cbz");

        var result = ArchiveConverter.ToCbz(source, target);

        Assert.False(result.Success);
        Assert.False(File.Exists(target));
        Assert.True(File.Exists(source));
    }

    private static Dictionary<string, string> Hashes(string path)
    {
        using var archive = ArchiveFactory.OpenArchive(path);
        return archive.Entries.Where(e => !e.IsDirectory)
            .ToDictionary(e => e.Key!.Replace('\\', '/').TrimStart('/'), e =>
            {
                using var s = e.OpenEntryStream();
                return Convert.ToHexString(SHA256.HashData(s));
            });
    }

    private static Dictionary<string, string> ZipHashes(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Where(e => e.Name != string.Empty).ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            return Convert.ToHexString(SHA256.HashData(s));
        });
    }
}
