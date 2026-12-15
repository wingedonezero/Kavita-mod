using System.IO.Compression;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Services.Organizer;
using Kavita.Services.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: library folders only hold what came through Import; everything else goes there before a scan reads it
/// </summary>
public class ManagedLibrariesTests : AbstractDbTest, IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _books = Path.Combine(Path.GetTempPath(), "kavita-mod-managed-" + Guid.NewGuid().ToString("N"));
    private IUnitOfWork _unitOfWork = null!;
    private DataContext _context = null!;
    private Library _library = null!;

    public ManagedLibrariesTests(ITestOutputHelper output) : base(output) => _output = output;

    public void Dispose()
    {
        if (Directory.Exists(_books)) Directory.Delete(_books, true);
    }

    private string Manga(string path) => Path.Combine(_books, "Manga", path);
    private string Moved(string path) => Path.Combine(_books, "Import", "From libraries", "Manga", path);

    private async Task<ManagedLibraries> Setup(string folder = "Manga", LibraryType type = LibraryType.Manga)
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        (_unitOfWork, _context) = (unitOfWork, context);
        Directory.CreateDirectory(Path.Combine(_books, folder));
        Directory.CreateDirectory(Path.Combine(_books, "Import"));
        context.OrganizerSetting.Add(new OrganizerSetting { Key = ImportService.BooksFolderKey, Value = _books });
        _library = new LibraryBuilder("Manga", type).WithFolders([new FolderPath { Path = Path.Combine(_books, folder) }]).Build();
        _library.LibraryFileTypes = [new LibraryFileTypeGroup { FileTypeGroup = FileTypeGroup.Archive }];
        context.Library.Add(_library);
        await context.SaveChangesAsync();
        return new ManagedLibraries(Substitute.For<ILogger<ManagedLibraries>>(), unitOfWork, Substitute.For<IMediaErrorService>());
    }

    private static void Put(string path, string content = "content", bool justNow = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (!justNow) Age(path);
    }

    private static void Age(string path) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-1));

    private static void PutBook(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var page = new StreamWriter(zip.CreateEntry("001.jpg").Open());
            page.Write(path);
        }
        Age(path);
    }

    private async Task Record(string path)
    {
        _context.BookRecord.Add(new BookRecord { FilePath = Parser.NormalizePath(path), DetailsJson = "{}" });
        await _context.SaveChangesAsync();
    }

    private async Task<List<string>> Log() =>
        (await _unitOfWork.OrganizerRepository.GetLogAsync(100)).Select(e => $"{e.Action} {e.Reason} {Path.GetFileName(e.Path)}").Order().ToList();

    [Fact]
    public async Task OnlyBooksWithARecordStay()
    {
        var managed = await Setup();
        Put(Manga("Series (2017)/Known.cbz"));
        await Record(Manga("Series (2017)/Known.cbz"));
        Put(Manga("Series (2017)/Stranger.cbz"));
        Put(Manga("Loose.mobi"));
        Put(Manga("Series (2017)/metadata.opf"));

        var scan = await managed.TidyAsync(_library);

        Assert.Equal([Parser.NormalizePath(Manga("Series (2017)/Known.cbz"))], scan!.KnownPaths);
        Assert.True(File.Exists(Manga("Series (2017)/Known.cbz")));
        Assert.Equal("content", await File.ReadAllTextAsync(Moved("Series (2017)/Stranger.cbz")));
        Assert.True(File.Exists(Moved("Loose.mobi")));
        Assert.True(File.Exists(Moved("Series (2017)/metadata.opf")));
        Assert.Single(Directory.GetFiles(Manga(""), "*", SearchOption.AllDirectories));
        Assert.Equal(["moved unknown-book Loose.mobi", "moved unknown-book Stranger.cbz", "moved unknown-file metadata.opf"], await Log());
    }

    [Fact]
    public async Task JunkAndEmptyFoldersAreDeleted_ButNeverTheLibraryFolder()
    {
        var managed = await Setup();
        Put(Manga("A/B/.DS_Store"));
        Put(Manga("A/Thumbs.db"));
        Put(Manga("A/._page.cbz"));
        Put(Manga("A/.nothing"), "");
        Put(Manga("A/empty.cbz"), "");

        await managed.TidyAsync(_library);

        Assert.True(Directory.Exists(Manga("")));
        Assert.Empty(Directory.GetFileSystemEntries(Manga("")));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_books, "Import")));
        Assert.Equal(7, (await Log()).Count);
    }

    [Fact]
    public async Task AKnownBookIsLeftAlone_EvenWhenEmpty()
    {
        var managed = await Setup();
        Put(Manga("S/Broken.cbz"), "");
        await Record(Manga("S/Broken.cbz"));
        await managed.TidyAsync(_library);
        Assert.True(File.Exists(Manga("S/Broken.cbz")));
    }

    [Fact]
    public async Task FilesStillBeingCopied_Wait()
    {
        var managed = await Setup();
        Put(Manga("S/Copying.cbz"), justNow: true);

        var scan = await managed.TidyAsync(_library);
        Assert.Equal(1, scan!.Waiting);
        Assert.True(File.Exists(Manga("S/Copying.cbz")));

        Age(Manga("S/Copying.cbz"));
        Assert.Equal(0, (await managed.TidyAsync(_library))!.Waiting);
        Assert.True(File.Exists(Moved("S/Copying.cbz")));
    }

    [Fact]
    public async Task HiddenFilesLinksAndSystemFolders_ArePassedOver()
    {
        var managed = await Setup();
        Put(Manga("S/.kavitamod-tmp"));
        Put(Manga("@eaDir/thumb.jpg"));
        Put(Manga(".stfolder/marker"));
        Put(Manga("S/.kavitaignore"), "");
        var outside = Path.Combine(_books, "elsewhere");
        Put(Path.Combine(outside, "Other.cbz"));
        Directory.CreateSymbolicLink(Manga("link"), outside);

        await managed.TidyAsync(_library);

        Assert.Empty(await Log());
        Assert.True(File.Exists(Path.Combine(outside, "Other.cbz")));
        Assert.True(File.Exists(Manga("S/.kavitaignore")));
    }

    [Fact]
    public async Task SameNameAlreadyInImport_NothingIsOverwritten()
    {
        var managed = await Setup();
        Put(Moved("Book.cbz"), "first");
        Put(Manga("Book.cbz"), "second");
        await managed.TidyAsync(_library);
        Assert.Equal("first", await File.ReadAllTextAsync(Moved("Book.cbz")));
        Assert.Equal("second", await File.ReadAllTextAsync(Moved("Book (2).cbz")));
    }

    /// <summary>The library is on another drive than Import (/dev/shm is one on Linux), so the book is copied, checked and removed</summary>
    [Fact]
    public async Task LibraryOnAnotherDrive_TheBookArrivesWhole()
    {
        if (!Directory.Exists("/dev/shm")) return;
        var other = Path.Combine("/dev/shm", Path.GetFileName(_books));
        try
        {
            var managed = await Setup();
            Directory.Delete(Manga(""));
            var content = string.Concat(Enumerable.Repeat("a page of the book ", 50_000));
            Put(Path.Combine(other, "S", "Stranger.cbz"), content);
            Directory.CreateSymbolicLink(Manga("").TrimEnd('/'), other);

            await managed.TidyAsync(_library);

            Assert.Equal(content, await File.ReadAllTextAsync(Moved("S/Stranger.cbz")));
            Assert.Empty(Directory.GetFileSystemEntries(other));
            Assert.Single(Directory.GetFiles(Path.Combine(_books, "Import"), "*", SearchOption.AllDirectories)); // no partial copy left
        }
        finally
        {
            if (Directory.Exists(other)) Directory.Delete(other, true);
        }
    }

    [Theory]
    [InlineData("Import", LibraryType.Manga)]
    [InlineData("Import/Manga", LibraryType.Manga)]
    [InlineData("", LibraryType.Manga)] // the Books folder itself, which holds Import and every other library
    [InlineData("Pictures", LibraryType.Image)]
    public async Task OtherLibraries_AreNotManaged(string folder, LibraryType type)
    {
        var managed = await Setup(folder, type);
        Put(Path.Combine(_books, folder, "Stranger.cbz"));
        Assert.Null(await managed.TidyAsync(_library));
        Assert.True(File.Exists(Path.Combine(_books, folder, "Stranger.cbz")));
    }

    [Fact]
    public async Task NoBooksFolder_NothingIsManaged()
    {
        var managed = await Setup();
        await _context.OrganizerSetting.ExecuteDeleteAsync();
        Assert.Null(await managed.TidyAsync(_library));
        Assert.Equal(["Manga", "Manga"], (await managed.GetAsync()).NotManaged); // the test database has one of its own
    }

    [Fact]
    public async Task DeleteList_DeletesWhatIsOnIt()
    {
        var managed = await Setup();
        var saved = await managed.SetDeleteListAsync(["nfo", " *.OPF ", "cover.jpg", "", ".nfo"]);
        Assert.Equal([".nfo", ".OPF", "cover.jpg"], saved.DeleteList);
        Put(Manga("a.nfo"));
        Put(Manga("metadata.opf"));
        Put(Manga("Cover.jpg"));
        Put(Manga("art.jpg"));

        await managed.TidyAsync(_library);

        Assert.Equal(["deleted your-list Cover.jpg", "deleted your-list a.nfo", "deleted your-list metadata.opf", "moved unknown-file art.jpg"],
            (await Log()).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("epub")]
    [InlineData("*.CBZ")]
    [InlineData("book.pdf")]
    [InlineData("a/b.nfo")]
    [InlineData("*")]
    public async Task DeleteList_RefusesBooksAndPatterns(string entry)
    {
        var managed = await Setup();
        await Assert.ThrowsAsync<ArgumentException>(() => managed.SetDeleteListAsync([".nfo", entry]));
        Assert.Empty((await managed.GetAsync()).DeleteList);
    }

    [Fact]
    public async Task NewLibrary_GetsItsOwnFolderInTheBooksFolder()
    {
        var managed = await Setup();
        var folder = await managed.FolderForNewAsync("Manhwa");
        Assert.Equal(Parser.NormalizePath(Path.Combine(_books, "Manhwa")), folder!.Path);
        Assert.Null(folder.Problem);
        Assert.False(folder.HasFiles);
        Assert.False(Directory.Exists(folder.Path)); // asking makes nothing

        Put(Path.Combine(_books, "Manhwa", "Stranger.cbz"));
        Assert.True((await managed.FolderForNewAsync("Manhwa"))!.HasFiles);
        Assert.EndsWith("/What-If", (await managed.FolderForNewAsync("What/If"))!.Path); // always one folder, inside Books
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("..")]
    [InlineData("import")]
    [InlineData("Manga")] // the other library's folder
    public async Task NewLibrary_NamesThatCannotBeUsed(string name)
    {
        var managed = await Setup();
        Assert.NotNull((await managed.FolderForNewAsync(name))!.Problem);
    }

    [Fact]
    public async Task NewLibrary_WithoutABooksFolder_HasNone()
    {
        var managed = await Setup();
        await _context.OrganizerSetting.ExecuteDeleteAsync();
        Assert.Null(await managed.FolderForNewAsync("Manhwa"));
    }

    [Fact]
    public async Task Scan_OfAManhwaLibrary_WorksLikeManga()
    {
        var managed = await Setup("Manhwa", LibraryType.Manhwa);
        foreach (var number in new[] { "001", "002" })
        {
            var path = Path.Combine(_books, "Manhwa", "Solo Leveling", $"Solo Leveling Ch. {number}.cbz");
            PutBook(path);
            await Record(path);
        }

        await new ScannerHelper(_unitOfWork, _output).CreateServices(managedLibraries: managed).ScanLibrary(_library.Id);

        var series = await _context.Series.Include(s => s.Volumes).ThenInclude(v => v.Chapters).SingleAsync(s => s.LibraryId == _library.Id);
        Assert.Equal("Solo Leveling", series.Name);
        Assert.Equal(["1", "2"], series.Volumes.SelectMany(v => v.Chapters).Select(c => c.Range).Order());
    }

    [Theory]
    [InlineData(true, null, "Witcher, The")]
    [InlineData(true, "The Witcher", "Witcher, The")] // what Kavita gives for an EPUB without a sort name
    [InlineData(true, "Geralt 1", "Geralt 1")]
    [InlineData(false, null, "The Witcher")]
    public async Task Scan_SortsWithoutTheArticle_UnlessTyped_OrTheLibrarySaysNot(bool skipArticles, string? typed, string expected)
    {
        await Setup();
        _library.RemovePrefixForSortName = skipArticles;
        await _context.SaveChangesAsync();
        PutBook(Manga("The Witcher/The Witcher v01.cbz"));
        using (var zip = ZipFile.Open(Manga("The Witcher/The Witcher v01.cbz"), ZipArchiveMode.Update))
        {
            using var info = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open());
            info.Write($"<ComicInfo><Series>The Witcher</Series>{(typed == null ? "" : $"<SeriesSort>{typed}</SeriesSort>")}<Volume>1</Volume></ComicInfo>");
        }
        await new ScannerHelper(_unitOfWork, _output).CreateServices().ScanLibrary(_library.Id);
        Assert.Equal(expected, (await _context.Series.SingleAsync(s => s.LibraryId == _library.Id)).SortName);
    }

    /// <summary>The whole way through Kavita's own scanner</summary>
    [Fact]
    public async Task Scan_TakesInOnlyKnownBooks_AndDropsASeriesWhoseBooksWereMovedOut()
    {
        var managed = await Setup();
        PutBook(Manga("Known/Known v01.cbz"));
        PutBook(Manga("Stranger/Stranger v01.cbz"));
        var scanner = new ScannerHelper(_unitOfWork, _output);

        // Without managed folders Kavita takes in both
        await scanner.CreateServices().ScanLibrary(_library.Id);
        Assert.Equal(2, await _context.Series.CountAsync(s => s.LibraryId == _library.Id));

        await Record(Manga("Known/Known v01.cbz"));
        await scanner.CreateServices(managedLibraries: managed).ScanLibrary(_library.Id, true);
        Assert.Equal(["Known"], await _context.Series.Where(s => s.LibraryId == _library.Id).Select(s => s.Name).ToListAsync());
        Assert.True(File.Exists(Moved("Stranger/Stranger v01.cbz")));

        // One that is still copying is not taken in either
        PutBook(Manga("Late/Late v01.cbz"));
        File.SetLastWriteTimeUtc(Manga("Late/Late v01.cbz"), DateTime.UtcNow);
        await scanner.CreateServices(managedLibraries: managed).ScanLibrary(_library.Id, true);
        Assert.Equal(1, await _context.Series.CountAsync(s => s.LibraryId == _library.Id));
        Assert.True(File.Exists(Manga("Late/Late v01.cbz")));
    }

    [Fact]
    public async Task Scan_MovingTheLastBookOut_RemovesItsSeries()
    {
        var managed = await Setup();
        PutBook(Manga("Stranger/Stranger v01.cbz"));
        var scanner = new ScannerHelper(_unitOfWork, _output);
        await scanner.CreateServices().ScanLibrary(_library.Id);
        Assert.Equal(1, await _context.Series.CountAsync(s => s.LibraryId == _library.Id));

        await scanner.CreateServices(managedLibraries: managed).ScanLibrary(_library.Id, true);

        Assert.Equal(0, await _context.Series.CountAsync(s => s.LibraryId == _library.Id));
        Assert.Equal(0, await _context.MangaFile.CountAsync());
        Assert.True(File.Exists(Moved("Stranger/Stranger v01.cbz")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Scan_OfAnUnpluggedDrive_TouchesNothing(bool emptyFolder)
    {
        var managed = await Setup();
        PutBook(Manga("Known/Known v01.cbz"));
        await Record(Manga("Known/Known v01.cbz"));
        var scanner = new ScannerHelper(_unitOfWork, _output).CreateServices(managedLibraries: managed);
        await scanner.ScanLibrary(_library.Id);

        Directory.Delete(Manga(""), true);
        if (emptyFolder) Directory.CreateDirectory(Manga(""));
        await scanner.ScanLibrary(_library.Id, true);

        Assert.Equal(1, await _context.Series.CountAsync(s => s.LibraryId == _library.Id));
        Assert.Empty(await Log());
    }

    /// <summary>
    /// Kavita-mod on v0.9.2: an empty library with no series is not a lost drive. It ends as Kavita's "scanned, and
    /// empty" outcome; an empty folder that still has series stays the warning it was.
    /// </summary>
    [Theory]
    [InlineData(false, Kavita.Models.Entities.Enums.ScanOutcome.CompletedEmpty)]
    [InlineData(true, Kavita.Models.Entities.Enums.ScanOutcome.RootEmpty)]
    public async Task Scan_OfAnEmptyLibrary_OnlyWarnsWhenThereAreSeriesToLose(bool hadSeries, Kavita.Models.Entities.Enums.ScanOutcome expected)
    {
        var managed = await Setup();
        var scanner = new ScannerHelper(_unitOfWork, _output).CreateServices(managedLibraries: managed);
        if (hadSeries)
        {
            PutBook(Manga("Known/Known v01.cbz"));
            await Record(Manga("Known/Known v01.cbz"));
            await scanner.ScanLibrary(_library.Id);
            Directory.Delete(Manga("Known"), true);
        }

        await scanner.ScanLibrary(_library.Id);

        var library = await _context.Library.AsNoTracking().FirstAsync(l => l.Id == _library.Id);
        Assert.Equal(expected, library.ScanInfo.LastOutcome);
        Assert.Equal(hadSeries ? 1 : 0, await _context.Series.CountAsync(s => s.LibraryId == _library.Id));
    }

    /// <summary>
    /// Kavita-mod on v0.9.2: the new scanner decides what changed from one listing of each folder. A file a managed
    /// library does not know (here: still being copied, so not yet moved out) is not in that listing for an ordinary
    /// scan either, so it is not read and does not make its folder look changed.
    /// </summary>
    [Fact]
    public async Task Scan_NotForced_LeavesAFileStillBeingCopiedUnread()
    {
        var managed = await Setup();
        PutBook(Manga("Known/Known v01.cbz"));
        await Record(Manga("Known/Known v01.cbz"));
        // The tidy-up is the real one; only its "files are waiting" count is hidden from the scanner, so this test does
        // not leave a scan scheduled in the job storage all tests share (other tests would see their library as busy)
        var quiet = Substitute.For<Kavita.API.Services.Organizer.IManagedLibraries>();
        quiet.TidyAsync(Arg.Any<Library>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns(async call => (await managed.TidyAsync(call.Arg<Library>()))! with { Waiting = 0 });
        var scanner = new ScannerHelper(_unitOfWork, _output).CreateServices(managedLibraries: quiet);
        await scanner.ScanLibrary(_library.Id);

        PutBook(Manga("Known/Known v02.cbz"));
        File.SetLastWriteTimeUtc(Manga("Known/Known v02.cbz"), DateTime.UtcNow);
        await scanner.ScanLibrary(_library.Id);

        Assert.True(File.Exists(Manga("Known/Known v02.cbz")));
        Assert.Equal(["Known v01.cbz"], (await _context.MangaFile.Select(f => f.FilePath).ToListAsync()).Select(Path.GetFileName));
    }
}
