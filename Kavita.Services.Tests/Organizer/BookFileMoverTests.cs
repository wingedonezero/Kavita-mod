using Kavita.Models.Entities.User;
using System.IO.Abstractions;
using Kavita.API.Database;
using Kavita.API.Repositories;
using Kavita.API.Services.Scanner;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Progress;
using Kavita.Services.Organizer;
using Kavita.Services.Scanner;
using Kavita.Services.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: the organizer's own moves must keep the series, chapter and file records, and reading progress,
/// through Kavita's series scan and library scan
/// </summary>
public class BookFileMoverTests(ITestOutputHelper output) : AbstractDbTest(output)
{
    private const string TestCase = "Flat Series with Specials Folder - Manga.json";
    private const string SeriesFolder = "My Dress-Up Darling";

    private async Task<(IUnitOfWork UnitOfWork, DataContext Context, ScannerService Scanner, BookFileMover Mover, Library Library)> Setup()
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        var helper = new ScannerHelper(unitOfWork, output);
        var library = await helper.GenerateScannerData(TestCase);
        var scanner = helper.CreateServices();
        await scanner.ScanLibrary(library.Id);

        var directoryService = new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem());
        var mover = new BookFileMover(Substitute.For<ILogger<BookFileMover>>(), unitOfWork, directoryService,
            Substitute.For<IFolderWatchService>());

        return (unitOfWork, context, scanner, mover, library);
    }

    private static async Task<Series> LoadSeries(DataContext context)
    {
        context.ChangeTracker.Clear();

        return await context.Series
            .Include(s => s.Volumes).ThenInclude(v => v.Chapters).ThenInclude(c => c.Files)
            .AsSplitQuery()
            .SingleAsync();
    }

    private static MangaFile Volume1File(Series series) =>
        series.Volumes.Single(v => v.MinNumber == 1).Chapters.Single().Files.Single();

    private static async Task AddProgress(DataContext context, Series series, MangaFile file)
    {
        var chapter = series.Volumes.SelectMany(v => v.Chapters).Single(c => c.Files.Any(f => f.Id == file.Id));
        var user = await context.AppUser.FirstAsync();
        context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = user.Id, ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = series.Id,
            LibraryId = series.LibraryId, PagesRead = 3,
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task MoveFile_KeepsRecordsAndProgress_ThroughSeriesAndLibraryScans()
    {
        var (_, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);
        await AddProgress(context, series, file);
        var (seriesId, fileId, chapterId) = (series.Id, file.Id, file.ChapterId);
        var oldPath = file.FilePath;

        var result = await mover.MoveFileAsync(fileId, $"{SeriesFolder}/My Dress-Up Darling Vol. 01.cbz");

        Assert.True(result.Success, result.Error);
        Assert.False(File.Exists(oldPath));
        Assert.True(File.Exists(result.NewPath));

        await scanner.ScanSeries(seriesId);
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        var after = await LoadSeries(context);
        var movedFile = Volume1File(after);
        Assert.Equal(seriesId, after.Id);
        Assert.Equal(fileId, movedFile.Id);
        Assert.Equal(chapterId, movedFile.ChapterId);
        Assert.EndsWith("/My Dress-Up Darling Vol. 01.cbz", movedFile.FilePath);
        Assert.Single(await context.AppUserProgresses.Where(p => p.ChapterId == chapterId && p.PagesRead == 3).ToListAsync());
    }

    [Fact]
    public async Task MoveSeriesFolder_SurvivesScanSeries_WhichOtherwiseDeletesTheSeries()
    {
        var (_, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);
        await AddProgress(context, series, file);
        var seriesId = series.Id;
        var fileIds = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).Order().ToList();
        var chapterId = file.ChapterId;
        var root = library.Folders.First().Path;

        var result = await mover.MoveSeriesFolderAsync(seriesId, "My Dress-Up Darling (2018)");

        Assert.True(result.Success, result.Error);
        Assert.False(Directory.Exists(Path.Join(root, SeriesFolder)));
        Assert.True(File.Exists(Path.Join(root, "My Dress-Up Darling (2018)", "Specials", "Official Anime Fanbook SP05 (2024) (Digital).cbz")));

        await scanner.ScanSeries(seriesId);
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        var after = await LoadSeries(context);
        Assert.Equal(seriesId, after.Id);
        Assert.Equal(fileIds, after.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).Order().ToList());
        Assert.All(after.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files),
            f => Assert.Contains("/My Dress-Up Darling (2018)/", f.FilePath));
        Assert.Contains("My Dress-Up Darling (2018)", after.FolderPath);
        Assert.Single(await context.AppUserProgresses.Where(p => p.ChapterId == chapterId).ToListAsync());
    }

    /// <summary>
    /// Control: the same rename done outside the organizer. On Kavita 0.9.1.4 Scan Series then deleted the series and
    /// its progress. Kavita 0.9.2's Scan Series no longer deletes a series whose files it cannot find, and its library
    /// scan finds the series again by name, so the series and its progress survive. What is still lost is each file's
    /// own record: the files come back with new ids, so their checksum history starts over. That is what the mover
    /// still prevents. If the last assertion ever fails, Kavita keeps file records too and the tests above prove less.
    /// </summary>
    [Fact]
    public async Task Control_FolderRenamedOutsideTheOrganizer_FilesGetNewRecords()
    {
        var (_, context, scanner, _, library) = await Setup();
        var series = await LoadSeries(context);
        await AddProgress(context, series, Volume1File(series));
        var fileIds = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).Order().ToList();
        var root = library.Folders.First().Path;

        Directory.Move(Path.Join(root, SeriesFolder), Path.Join(root, "My Dress-Up Darling (2018)"));
        await scanner.ScanSeries(series.Id);

        context.ChangeTracker.Clear();
        Assert.True(await context.Series.AnyAsync(s => s.Id == series.Id));

        await scanner.ScanLibrary(library.Id);

        var after = await LoadSeries(context);
        var afterIds = after.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).Order().ToList();
        output.WriteLine($"series {series.Id}->{after.Id}; files [{string.Join(",", fileIds)}] -> [{string.Join(",", afterIds)}]; progress {await context.AppUserProgresses.CountAsync()}");
        Assert.Equal(series.Id, after.Id);
        Assert.Single(await context.AppUserProgresses.ToListAsync());
        Assert.NotEqual(fileIds, afterIds);
    }

    /// <summary>
    /// Kavita 0.9.2's ordinary scan keeps a file whose size and write time match the database, without reading it.
    /// A file the organizer renamed must still be read at its new name, as the earlier scanner did: here its new name
    /// puts it in another volume. (Renamed outside the mark, 0.9.2 leaves it in volume 1.)
    /// </summary>
    [Fact]
    public async Task MoveFile_IsReadAgainByAnOrdinaryScan()
    {
        var (_, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);
        await Task.Delay(1100); // 0.9.2 only trusts a file written in an earlier second than the last scan

        var result = await mover.MoveFileAsync(file.Id, $"{SeriesFolder}/My Dress-Up Darling v09.cbz");
        Assert.True(result.Success, result.Error);

        await scanner.ScanLibrary(library.Id);

        var after = await LoadSeries(context);
        Assert.Equal(series.Id, after.Id);
        Assert.DoesNotContain(after.Volumes, v => v.MinNumber == 1);
        var moved = after.Volumes.Single(v => v.MinNumber == 9).Chapters.Single().Files.Single();
        Assert.EndsWith("/My Dress-Up Darling v09.cbz", moved.FilePath);
        Assert.NotEqual(DateTime.UnixEpoch, moved.FileLastWriteTimeUtc);
    }

    [Fact]
    public async Task MoveFile_IntoNewFolder_RemovesTheEmptyOldFolder()
    {
        var (_, context, _, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var special = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files)
            .Single(f => f.FilePath.Contains("/Specials/"));
        var root = library.Folders.First().Path;

        var result = await mover.MoveFileAsync(special.Id, $"{SeriesFolder}/Extras/Official Anime Fanbook SP05 (2024) (Digital).cbz");

        Assert.True(result.Success, result.Error);
        Assert.False(Directory.Exists(Path.Join(root, SeriesFolder, "Specials")));
        Assert.True(Directory.Exists(Path.Join(root, SeriesFolder)));
    }

    [Fact]
    public async Task MoveFile_TakesTheBookRecordAlong()
    {
        var (unitOfWork, context, _, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var special = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files)
            .Single(f => f.FilePath.Contains("/Specials/"));
        unitOfWork.OrganizerRepository.AddBookRecord(new BookRecord
        {
            FilePath = special.FilePath, DetailsJson = "{}", CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow,
        });
        await unitOfWork.CommitAsync();
        var root = library.Folders.First().Path;

        var result = await mover.MoveFileAsync(special.Id, $"{SeriesFolder}/Extras/Fanbook.cbz");

        Assert.True(result.Success, result.Error);
        var record = await context.BookRecord.SingleAsync();
        Assert.Equal(Kavita.Services.Scanner.Parser.NormalizePath(Path.Join(root, SeriesFolder, "Extras", "Fanbook.cbz")), record.FilePath);
        Assert.Equal(special.Id, record.MangaFileId);
    }

    [Theory]
    [InlineData("My Dress-Up Darling/My Dress-Up Darling v02.cbz", "already exists")]
    [InlineData("../outside.cbz", "'.' or '..'")]
    [InlineData("My Dress-Up Darling/Bad: Name.cbz", "not a clean name")]
    [InlineData("My Dress-Up Darling/Other.epub", "extension")]
    [InlineData("/absolute/path.cbz", "relative")]
    public async Task MoveFile_RefusesUnsafeTargets_AndLeavesEverythingAlone(string target, string expectedError)
    {
        var (_, context, _, mover, _) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);

        var result = await mover.MoveFileAsync(file.Id, target);

        Assert.False(result.Success);
        Assert.Contains(expectedError, result.Error);
        Assert.True(File.Exists(file.FilePath));
        Assert.Equal(file.FilePath, Volume1File(await LoadSeries(context)).FilePath);
    }

    private static async Task MoveAll(BookFileMover mover, Series series, Func<string, string> newRelative)
    {
        foreach (var file in series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).ToList())
        {
            var result = await mover.MoveFileAsync(file.Id, newRelative(file.FilePath));
            Assert.True(result.Success, result.Error);
        }
    }

    private static string Renamed(string path) =>
        Path.GetFileName(Path.GetDirectoryName(path)) == "Specials"
            ? $"Sono Bisque Doll/Specials/{Path.GetFileName(path)}"
            : $"Sono Bisque Doll/{Path.GetFileName(path).Replace("My Dress-Up Darling", "Sono Bisque Doll")}";

    /// <summary>
    /// A series with no localized name renamed by the organizer: the series mover renames Kavita's series first, so
    /// the scan keeps it, its chapters and the reading progress
    /// </summary>
    [Fact]
    public async Task SeriesRenamed_WithTheSeriesMover_KeepsSeriesAndProgress()
    {
        var (unitOfWork, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);
        await AddProgress(context, series, file);
        var (seriesId, chapterId) = (series.Id, file.ChapterId);
        var fileIds = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).ToList();

        await MoveAll(mover, series, Renamed);
        await new SeriesMover(Substitute.For<ILogger<SeriesMover>>(), unitOfWork)
            .ApplyAsync(fileIds.Select(id => new SeriesMove(id, seriesId, "Sono Bisque Doll", null)).ToList());
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        context.ChangeTracker.Clear();
        var after = await context.Series.Include(s => s.Volumes).ThenInclude(v => v.Chapters).SingleAsync();
        Assert.Equal(seriesId, after.Id);
        Assert.Equal("Sono Bisque Doll", after.Name);
        Assert.Contains(after.Volumes.SelectMany(v => v.Chapters), c => c.Id == chapterId);
        Assert.Single(await context.AppUserProgresses.Where(p => p.ChapterId == chapterId && p.SeriesId == seriesId).ToListAsync());
    }

    /// <summary>
    /// The same rename when the books disagree on the localized name: still the same series, so what is set on the
    /// series itself (its own cover, its locks) stays
    /// </summary>
    [Fact]
    public async Task SeriesRenamed_BooksWithDifferentLocalizedNames_IsStillTheSameSeries()
    {
        var (unitOfWork, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);
        await AddProgress(context, series, file);
        series.CoverImage = "my-own-cover.png";
        series.CoverImageLocked = true;
        await context.SaveChangesAsync();
        var (seriesId, chapterId) = (series.Id, file.ChapterId);
        var fileIds = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).ToList();

        await MoveAll(mover, series, Renamed);
        await new SeriesMover(Substitute.For<ILogger<SeriesMover>>(), unitOfWork)
            .ApplyAsync(fileIds.Select((id, i) => new SeriesMove(id, seriesId, "Sono Bisque Doll", i == 0 ? null : "Localized " + i)).ToList());
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        context.ChangeTracker.Clear();
        var after = await context.Series.SingleAsync();
        Assert.Equal(seriesId, after.Id);
        Assert.Equal("Sono Bisque Doll", after.Name);
        Assert.True(after.CoverImageLocked);
        Assert.Equal("my-own-cover.png", after.CoverImage);
        Assert.Single(await context.AppUserProgresses.Where(p => p.ChapterId == chapterId && p.SeriesId == seriesId).ToListAsync());
    }

    /// <summary>Control: the same rename without the series mover loses the series and its progress</summary>
    [Fact]
    public async Task SeriesRenamed_WithoutTheSeriesMover_LosesProgress()
    {
        var (_, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        await AddProgress(context, series, Volume1File(series));
        var seriesId = series.Id;

        await MoveAll(mover, series, Renamed);
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        context.ChangeTracker.Clear();
        var after = await context.Series.SingleAsync();
        Assert.NotEqual(seriesId, after.Id);
        Assert.Empty(await context.AppUserProgresses.ToListAsync());
    }

    /// <summary>One book moved to another series keeps its chapter and reading progress there</summary>
    [Fact]
    public async Task BookMovedToAnotherSeries_KeepsItsProgress()
    {
        var (unitOfWork, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var file = Volume1File(series);
        await AddProgress(context, series, file);
        var (seriesId, fileId, chapterId) = (series.Id, file.Id, file.ChapterId);

        // A bookmark too: the book was alone in its volume, which goes once the book has moved
        var user = await context.AppUser.FirstAsync();
        context.AppUserBookmark.Add(new AppUserBookmark
        {
            AppUserId = user.Id, Page = 2, SeriesId = seriesId, VolumeId = series.Volumes.Single(v => v.Chapters.Any(c => c.Id == chapterId)).Id,
            ChapterId = chapterId, FileName = "bookmark.jpg",
        });
        await context.SaveChangesAsync();

        var moved = await mover.MoveFileAsync(fileId, "Other Series/Other Series v01.cbz");
        Assert.True(moved.Success, moved.Error);
        await new SeriesMover(Substitute.For<ILogger<SeriesMover>>(), unitOfWork)
            .ApplyAsync([new SeriesMove(fileId, seriesId, "Other Series", null)]);
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        context.ChangeTracker.Clear();
        var all = await context.Series.Include(s => s.Volumes).ThenInclude(v => v.Chapters).ThenInclude(c => c.Files).ToListAsync();
        var other = all.Single(s => s.Name == "Other Series");
        var original = all.Single(s => s.Id == seriesId);
        Assert.Contains(other.Volumes.SelectMany(v => v.Chapters), c => c.Id == chapterId);
        Assert.DoesNotContain(original.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files), f => f.Id == fileId);
        var progress = Assert.Single(await context.AppUserProgresses.Where(p => p.ChapterId == chapterId).ToListAsync());
        Assert.Equal(other.Id, progress.SeriesId);
        var bookmark = Assert.Single(await context.AppUserBookmark.Where(b => b.ChapterId == chapterId).ToListAsync());
        Assert.Equal(other.Id, bookmark.SeriesId);
    }

    /// <summary>
    /// Every book of a series moved into another series that already exists: the emptied series goes, and its
    /// reader's rating and want-to-read mark go to the series it was merged into
    /// </summary>
    [Fact]
    public async Task SeriesMergedIntoAnother_HandsOverRatingAndWantToRead()
    {
        var (unitOfWork, context, scanner, mover, library) = await Setup();
        var series = await LoadSeries(context);
        var seriesId = series.Id;
        var user = await context.AppUser.FirstAsync();
        context.AppUserRating.Add(new AppUserRating { AppUserId = user.Id, SeriesId = seriesId, Rating = 4, HasBeenRated = true });
        context.Set<AppUserWantToRead>().Add(new AppUserWantToRead { AppUserId = user.Id, SeriesId = seriesId });
        await context.SaveChangesAsync();
        var files = series.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).ToList();
        var seriesMover = new SeriesMover(Substitute.For<ILogger<SeriesMover>>(), unitOfWork);

        // First one book starts "Other Series", then the rest of the series joins it
        // The scanner reads the series from the file name here, so the names change with it
        static string Into(string path) => Path.GetFileName(Path.GetDirectoryName(path)) == "Specials"
            ? "Other Series/Specials/" + Path.GetFileName(path)
            : "Other Series/" + Path.GetFileName(path).Replace("My Dress-Up Darling", "Other Series");
        var first = files.First(f => !f.FilePath.Contains("/Specials/"));
        files.Remove(first);
        files.Insert(0, first);
        Assert.True((await mover.MoveFileAsync(first.Id, Into(first.FilePath))).Success);
        await seriesMover.ApplyAsync([new SeriesMove(first.Id, seriesId, "Other Series", null)]);
        context.ChangeTracker.Clear();
        foreach (var file in files.Skip(1))
        {
            Assert.True((await mover.MoveFileAsync(file.Id, Into(file.FilePath))).Success);
        }
        // Each book with its own localized name: the hand-over must not depend on them agreeing
        await seriesMover.ApplyAsync(files.Skip(1).Select(f => new SeriesMove(f.Id, seriesId, "Other Series", "Localized " + f.Id)).ToList());
        await scanner.ScanLibrary(library.Id, forceUpdate: true);

        context.ChangeTracker.Clear();
        var other = await context.Series.SingleAsync();
        Assert.Equal("Other Series", other.Name);
        Assert.NotEqual(seriesId, other.Id);
        Assert.Equal(other.Id, (await context.AppUserRating.SingleAsync()).SeriesId);
        Assert.Equal(other.Id, (await context.Set<AppUserWantToRead>().SingleAsync()).SeriesId);
    }
}
