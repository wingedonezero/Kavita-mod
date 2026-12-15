using System.IO.Abstractions;
using System.IO.Compression;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Organizer;
using Kavita.API.Services.Scanner;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.Progress;
using Kavita.Models.Entities.User;
using Kavita.Services.Builders;
using Kavita.Services.Organizer;
using Kavita.Services.Reading;
using Kavita.Services.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: a series moved to another library is the same series there, with its progress, or nothing happens at all
/// </summary>
public class SeriesLibraryMoverTests : AbstractDbTest, IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _books = Path.Combine(Path.GetTempPath(), "kavita-mod-libmove-" + Guid.NewGuid().ToString("N"));
    private readonly IBookRecordIndex _index = Substitute.For<IBookRecordIndex>();
    private IUnitOfWork _unitOfWork = null!;
    private DataContext _context = null!;
    private ManagedLibraries _managed = null!;
    private int _manga, _other;
    private Series _series = null!;

    public SeriesLibraryMoverTests(ITestOutputHelper output) : base(output) => _output = output;

    public void Dispose()
    {
        if (Directory.Exists(_books)) Directory.Delete(_books, true);
    }

    private string At(string path) => Path.Combine(_books, path);
    private ScannerHelper Scanner => new(_unitOfWork, _output);
    private Task Scan(int libraryId) => Scanner.CreateServices(managedLibraries: _managed).ScanLibrary(libraryId, true);

    /// <summary>A Manga library with a scanned two-volume series that has reading progress, and another, empty library</summary>
    private async Task<SeriesLibraryMover> Setup(LibraryType other = LibraryType.Manhwa, FileTypeGroup reads = FileTypeGroup.Archive)
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        (_unitOfWork, _context) = (unitOfWork, context);
        context.OrganizerSetting.Add(new OrganizerSetting { Key = ImportService.BooksFolderKey, Value = _books });
        _manga = await AddLibrary("Manga", LibraryType.Manga, FileTypeGroup.Archive);
        _other = await AddLibrary("Other", other, reads);
        _managed = new ManagedLibraries(Substitute.For<ILogger<ManagedLibraries>>(), unitOfWork, Substitute.For<IMediaErrorService>());
        await PutBook("Manga/Solo Leveling (2018)/Solo Leveling Vol. 01.cbz", _manga);
        await PutBook("Manga/Solo Leveling (2018)/Solo Leveling Vol. 02.cbz", _manga);
        await Scan(_manga);

        _series = await Load();
        var chapter = _series.Volumes.First().Chapters.First();
        var user = new AppUserBuilder("reader", "reader@example.com").Build();
        user.Libraries = [await context.Library.SingleAsync(l => l.Id == _manga)];
        context.AppUser.Add(user);
        await context.SaveChangesAsync();
        context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = user.Id, ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = _series.Id, LibraryId = _manga, PagesRead = 1,
        });
        context.AppUserTableOfContent.Add(new AppUserTableOfContent
        {
            AppUserId = user.Id, ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = _series.Id, LibraryId = _manga, PageNumber = 1, Title = "Here",
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var directories = new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem());
        var archives = new ArchiveService(Substitute.For<ILogger<ArchiveService>>(), directories, Substitute.For<IImageService>(), Substitute.For<IMediaErrorService>());
        var reader = new ReadingItemService(archives, Substitute.For<IBookService>(), Substitute.For<IImageService>(), directories,
            Substitute.For<ILogger<ReadingItemService>>(), Substitute.For<IMediaErrorService>());
        return new SeriesLibraryMover(Substitute.For<ILogger<SeriesLibraryMover>>(), unitOfWork, reader, directories,
            Substitute.For<ILibraryWatcher>(), Substitute.For<ITaskScheduler>(), _index);
    }

    private async Task<int> AddLibrary(string name, LibraryType type, FileTypeGroup reads)
    {
        Directory.CreateDirectory(At(name));
        // The test database has a Manga library of its own
        var library = new LibraryBuilder(name == "Manga" ? "My Manga" : name, type).WithFolders([new FolderPath { Path = At(name) }]).Build();
        library.LibraryFileTypes = [new LibraryFileTypeGroup { FileTypeGroup = reads }];
        _context.Library.Add(library);
        await _context.SaveChangesAsync();
        return library.Id;
    }

    private async Task PutBook(string path, int libraryId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        using (var zip = ZipFile.Open(At(path), ZipArchiveMode.Create))
        {
            using var page = new StreamWriter(zip.CreateEntry("001.jpg").Open());
            page.Write(path);
        }
        _context.BookRecord.Add(new BookRecord { FilePath = Parser.NormalizePath(At(path)), DetailsJson = "{}", LibraryId = libraryId });
        await _context.SaveChangesAsync();
    }

    private async Task<Series> Load()
    {
        _context.ChangeTracker.Clear();
        return await _context.Series.AsNoTracking().Include(s => s.Volumes).ThenInclude(v => v.Chapters).ThenInclude(c => c.Files).AsSplitQuery().SingleAsync();
    }

    private static List<(int File, int Chapter)> Ids(Series series) =>
        series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files.Select(f => (f.Id, c.Id))).Order().ToList();

    private string[] Disk() => Directory.GetFiles(_books, "*", SearchOption.AllDirectories)
        .Select(f => Parser.NormalizePath(Path.GetRelativePath(_books, f))).Order(StringComparer.Ordinal).ToArray();

    private async Task NothingChanged()
    {
        Assert.Equal(["Manga/Solo Leveling (2018)/Solo Leveling Vol. 01.cbz", "Manga/Solo Leveling (2018)/Solo Leveling Vol. 02.cbz"],
            Disk().Where(p => p.StartsWith("Manga/")));
        var series = await Load();
        Assert.Equal((_series.Id, _manga), (series.Id, series.LibraryId));
        Assert.All(series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files), f => Assert.True(File.Exists(f.FilePath)));
        Assert.All(await _context.BookRecord.AsNoTracking().ToListAsync(), r => Assert.True(File.Exists(r.FilePath)));
        Assert.Equal(_manga, (await _context.AppUserProgresses.AsNoTracking().SingleAsync()).LibraryId);
    }

    [Fact]
    public async Task Moved_IsTheSameSeries_WithItsProgress_ThroughScansOfBothLibraries()
    {
        var mover = await Setup();

        var preview = await mover.PreviewAsync(_series.Id, _other);
        Assert.Null(preview.Problem);
        Assert.EndsWith("/Other/Solo Leveling (2018)", preview.NewFolder);
        Assert.Equal(2, preview.Books);
        Assert.Equal(["reader"], preview.LoseAccess);
        await NothingChanged();

        var result = await mover.MoveAsync(_series.Id, _other);

        Assert.Null(result.Problem);
        Assert.Equal(["Other/Solo Leveling (2018)/Solo Leveling Vol. 01.cbz", "Other/Solo Leveling (2018)/Solo Leveling Vol. 02.cbz"], Disk());
        Assert.Empty(Directory.GetFileSystemEntries(At("Manga")));
        _index.Received().Invalidate();

        await Scan(_manga);
        await Scan(_other);

        var after = await Load();
        Assert.Equal((_series.Id, _other), (after.Id, after.LibraryId));
        Assert.Equal(Ids(_series), Ids(after));
        Assert.EndsWith("/Other/Solo Leveling (2018)", after.FolderPath);
        var progress = await _context.AppUserProgresses.AsNoTracking().SingleAsync();
        Assert.Equal((_other, _series.Id, 1), (progress.LibraryId, progress.SeriesId, progress.PagesRead));
        Assert.Equal(_other, (await _context.AppUserTableOfContent.AsNoTracking().SingleAsync()).LibraryId);
        Assert.All(await _context.BookRecord.AsNoTracking().ToListAsync(), r => Assert.True(File.Exists(r.FilePath) && r.LibraryId == _other));
        Assert.Equal(2, Disk().Length); // neither scan sent anything to Import
    }

    [Fact]
    public async Task BookFiledSinceTheLastScan_GoesAlong()
    {
        var mover = await Setup();
        await PutBook("Manga/Solo Leveling (2018)/Solo Leveling Vol. 03.cbz", _manga);
        Assert.Null((await mover.MoveAsync(_series.Id, _other)).Problem);
        Assert.Equal(3, Disk().Count(p => p.StartsWith("Other/Solo Leveling (2018)/")));
        await Scan(_other);
        Assert.Equal(3, (await Load()).Volumes.Count);
    }

    [Fact]
    public async Task RecordsCannotBeSaved_EverythingIsPutBack()
    {
        var mover = await Setup();
        await _context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE UPDATE OF LibraryId ON AppUserTableOfContent BEGIN SELECT RAISE(ABORT, 'refused'); END");

        var result = await mover.MoveAsync(_series.Id, _other);

        Assert.Contains("everything was put back", result.Problem);
        Assert.Empty(Directory.GetFileSystemEntries(At("Other")));
        await NothingChanged();
        await Scan(_manga);
        await NothingChanged();
    }

    [Fact]
    public async Task OneFileCannotBeMoved_TheOthersArePutBack()
    {
        if (OperatingSystem.IsWindows()) return;
        var mover = await Setup();
        // A folder nothing can be taken out of: its book can be copied, but not removed
        var locked = At("Manga/Solo Leveling (2018)/zz");
        await PutBook("Manga/Solo Leveling (2018)/zz/Solo Leveling Vol. 03.cbz", _manga);
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var before = Disk();
        try
        {
            var result = await mover.MoveAsync(_series.Id, _other);
            Assert.Contains("everything was put back", result.Problem);
            Assert.Equal(before, Disk());
            Assert.Empty(Directory.GetFileSystemEntries(At("Other")));
            Assert.Equal(_manga, (await Load()).LibraryId);
            Assert.All(await _context.BookRecord.AsNoTracking().ToListAsync(), r => Assert.True(File.Exists(r.FilePath) && r.LibraryId == _manga));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task ComicsNamesSeriesDifferently_IsRefused()
    {
        var mover = await Setup(LibraryType.ComicVine);
        var result = await mover.MoveAsync(_series.Id, _other);
        Assert.Contains("differently", result.Problem);
        await NothingChanged();
    }

    [Fact]
    public async Task LibraryThatCannotReadTheFiles_IsRefused()
    {
        var mover = await Setup(reads: FileTypeGroup.Epub);
        Assert.Contains("not set to read CBZ", (await mover.MoveAsync(_series.Id, _other)).Problem);
        await NothingChanged();
    }

    [Fact]
    public async Task SameSeriesOrFolderAlreadyThere_IsRefused()
    {
        var mover = await Setup();
        Directory.CreateDirectory(At("Other/Solo Leveling (2018)"));
        await File.WriteAllTextAsync(At("Other/Solo Leveling (2018)/x.txt"), "x");
        Assert.Contains("already has a folder", (await mover.MoveAsync(_series.Id, _other)).Problem);
        await NothingChanged();

        Directory.Delete(At("Other/Solo Leveling (2018)"), true);
        var twin = new SeriesBuilder("Solo Leveling").Build();
        (twin.LibraryId, twin.Format) = (_other, MangaFormat.Archive);
        _context.Series.Add(twin);
        await _context.SaveChangesAsync();
        Assert.Contains("already has a series", (await mover.MoveAsync(_series.Id, _other)).Problem);
        Assert.Contains("already in", (await mover.MoveAsync(_series.Id, _manga)).Problem);
    }

    /// <summary>
    /// When a Kavita update adds another table that holds a series' library, MoveSeriesToLibraryAsync must move it too
    /// </summary>
    [Fact]
    public async Task EveryTableHoldingASeriesAndItsLibrary_IsHandled()
    {
        var (_, context, _) = await CreateDatabase();
        var tables = context.Model.GetEntityTypes()
            .Where(t => t.FindProperty("SeriesId") != null && t.FindProperty("LibraryId") != null)
            .Select(t => t.ClrType.Name).Order();
        Assert.Equal(["AppUserAnnotation", "AppUserProgress", "AppUserReadingSessionActivityData", "AppUserTableOfContent", "ScrobbleError", "ScrobbleEvent"], tables);
    }
}
