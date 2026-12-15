using Parser = Kavita.Services.Scanner.Parser;
using Kavita.API.Services.Organizer;
using System.Text.Json;
using System.IO.Abstractions;
using System.IO.Compression;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Scanner;
using Kavita.Database;
using Microsoft.EntityFrameworkCore;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Services.Builders;
using Kavita.Services.Organizer;
using Kavita.Services.Organizer.Naming;
using Kavita.Services.Reading;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: Apply writes the details, names the book with its real CRC32, files it and queues a scan,
/// and changes nothing when a check fails or warnings are not confirmed
/// </summary>
public class ImportApplyServiceTests(ITestOutputHelper output) : AbstractDbTest(output), IDisposable
{
    private readonly string _books = Path.Combine(Path.GetTempPath(), "kavita-mod-apply-" + Guid.NewGuid().ToString("N"));
    private IUnitOfWork _unitOfWork = null!;
    private ImportService _import = null!;
    private ArchiveService _archive = null!;
    private readonly ITaskScheduler _scheduler = Substitute.For<ITaskScheduler>();
    private readonly IBookRecordIndex _records = Substitute.For<IBookRecordIndex>();
    private ReadingItemService _readingItems = null!;
    private Library _comics = null!;

    public void Dispose()
    {
        if (Directory.Exists(_books)) Directory.Delete(_books, true);
    }

    private DataContext _context = null!;

    private async Task<ImportApplyService> Setup()
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        _unitOfWork = unitOfWork;
        _context = context;
        var directoryService = new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem());
        _archive = new ArchiveService(Substitute.For<ILogger<ArchiveService>>(), directoryService, Substitute.For<IMediaErrorService>());
        var bookService = new BookService(Substitute.For<ILogger<BookService>>(), directoryService,
            Substitute.For<IMediaErrorService>(), unitOfWork);
        var readingItems = new ReadingItemService(_archive, bookService, directoryService,
            Substitute.For<ILogger<ReadingItemService>>());
        _readingItems = new ReadingItemService(_archive, bookService, directoryService,
            Substitute.For<ILogger<ReadingItemService>>(), _records);
        _import = new ImportService(Substitute.For<ILogger<ImportService>>(), unitOfWork, readingItems, new BookNamer(), SeriesFolders());

        Directory.CreateDirectory(Path.Combine(_books, "Comics"));
        await _import.SetBooksFolderAsync(_books);
        _comics = new LibraryBuilder("Comics", LibraryType.ComicVine)
            .WithFolders([new FolderPath { Path = Path.Combine(_books, "Comics") }]).Build();
        unitOfWork.LibraryRepository.Add(_comics);
        await unitOfWork.CommitAsync();

        return new ImportApplyService(Substitute.For<ILogger<ImportApplyService>>(), unitOfWork, _import,
            new BookMetadataWriter(Substitute.For<ILogger<BookMetadataWriter>>()), new BookNamer(),
            Substitute.For<IFolderWatchService>(), _scheduler, _records, SeriesFolders());
    }

    private BookFileMover Mover() => new(Substitute.For<ILogger<BookFileMover>>(), _unitOfWork,
        new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem()), Substitute.For<IFolderWatchService>(), _records);

    private SeriesFolderNamer SeriesFolders() => new(_unitOfWork, new BookNamer(), Mover());

    private string Import(string relative) => Path.Combine(_books, "Import", relative);

    private void MakeCbz(string relative, string image = "image one")
    {
        var path = Import(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var stream = archive.CreateEntry("001.jpg", CompressionLevel.NoCompression).Open();
        stream.Write(System.Text.Encoding.UTF8.GetBytes(image));
    }

    private async Task SaveDraft(string relative, BookMetadata? metadata = null)
    {
        var draft = await _import.GetDraftAsync(relative);
        await _import.SaveDraftAsync(draft with
        {
            Metadata = metadata ?? new BookMetadata { Series = "Captain China", Number = "1", Publisher = "Avon", ReleaseDate = "1950" },
            LibraryId = _comics.Id,
            StartYear = "1950",
        });
    }

    [Fact]
    public async Task Apply_WritesDetails_FilesWithRealCrc_ForgetsDraft_QueuesScan()
    {
        var service = await Setup();
        MakeCbz("Drop/CaptainChina-1950.cbz");
        await SaveDraft("Drop/CaptainChina-1950.cbz");

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "Drop/CaptainChina-1950.cbz" });

        Assert.True(result.Success, result.Error);
        Assert.True(result.MetadataWritten);
        Assert.Equal($"Captain China (1950) #001 - (Avon) (1950) ({result.FileCrc32}).cbz", Path.GetFileName(result.TargetPath));
        Assert.True(File.Exists(result.TargetPath));
        Assert.Equal(result.FileCrc32, FileFingerprint.HashWholeFile(result.TargetPath!).Crc32);
        Assert.False(Directory.Exists(Import("Drop")));
        Assert.True(Directory.Exists(Path.Combine(_books, "Import")));

        var info = _archive.GetComicInfo(result.TargetPath!);
        Assert.Equal("Captain China", info!.Series);
        Assert.Equal("1", info.Number);
        Assert.Equal("Avon", info.Publisher);

        Assert.Null(await _unitOfWork.OrganizerRepository.GetImportDraftAsync("Drop/CaptainChina-1950.cbz"));
        await _scheduler.Received(1).EnqueueScanLibrary(_comics.Id);
    }

    [Fact]
    public async Task ApplyMany_FilesEachBook_LeavesFailuresInImport_ScansOnce()
    {
        var service = await Setup();
        MakeCbz("Set/one.cbz", "image one");
        MakeCbz("Set/two.cbz", "image two");
        MakeCbz("Set/no-details.cbz", "image three");
        await SaveDraft("Set/one.cbz", new BookMetadata { Series = "Captain China", Number = "1", ReleaseDate = "1950" });
        await SaveDraft("Set/two.cbz", new BookMetadata { Series = "Captain China", Number = "2", ReleaseDate = "1950" });

        var results = await service.ApplyManyAsync(new ImportApplyBatchRequestDto
        {
            RelativePaths = ["Set/one.cbz", "Set/two.cbz", "Set/no-details.cbz"],
        });

        Assert.Equal(3, results.Count);
        Assert.True(results[0].Result.Success, results[0].Result.Error);
        Assert.True(results[1].Result.Success, results[1].Result.Error);
        Assert.False(results[2].Result.Success);
        Assert.True(File.Exists(results[0].Result.TargetPath));
        Assert.True(File.Exists(results[1].Result.TargetPath));
        Assert.True(File.Exists(Import("Set/no-details.cbz")));
        await _scheduler.Received(1).EnqueueScanLibrary(_comics.Id);
    }

    [Fact]
    public async Task Apply_KeepsARecord_WithEveryDetail_TheIds_AndWhereEachCameFrom()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        var draft = await _import.GetDraftAsync("a.cbz");
        await _import.SaveDraftAsync(draft with
        {
            Metadata = new BookMetadata
            {
                Series = "Captain China", Number = "1", ReleaseDate = "1950",
                Tags = ["adventure serial"], Status = "completed", AgeRating = "Everyone",
            },
            LibraryId = _comics.Id,
            ProviderIds = new Dictionary<string, string> { ["comicvine"] = "123" },
            Sources = new Dictionary<string, string> { ["series"] = "comicvine", ["number"] = "manual" },
        });

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });

        Assert.True(result.Success, result.Error);
        var record = await _unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(Parser.NormalizePath(result.TargetPath!));
        Assert.NotNull(record);
        Assert.Equal(_comics.Id, record.LibraryId);
        Assert.Equal(result.FileCrc32, record.FileCrc32);
        Assert.NotNull(record.ContentFingerprint);
        var details = JsonSerializer.Deserialize<BookMetadata>(record.DetailsJson, BookRecordJson.Options)!;
        Assert.Equal(["Adventure Serial"], details.Tags!); // the shared casing rule
        Assert.Equal("completed", details.Status);
        Assert.Equal("123", details.Identifiers!["comicvine"]);
        Assert.Contains("\"number\":\"manual\"", record.SourcesJson);
        _records.Received().Invalidate();

        // The file holds what ComicInfo can, including the id as a link
        var info = _archive.GetComicInfo(result.TargetPath!)!;
        Assert.Equal("Adventure Serial", info.Tags);
        Assert.Contains("https://comicvine.gamespot.com/issue/4000-123/", info.Web);
    }

    private LibraryBookService LibraryBooks() => new(Substitute.For<ILogger<LibraryBookService>>(), _unitOfWork, _import,
        new BookMetadataWriter(Substitute.For<ILogger<BookMetadataWriter>>()),
        Mover(), Substitute.For<IFolderWatchService>(), _scheduler, _records, seriesFolders: SeriesFolders());

    /// <summary>Puts a file into the Comics library as Kavita's scan would, as one chapter of a series</summary>
    private async Task<(Series Series, MangaFile File)> AddToLibrary(string path, string seriesName)
    {
        var file = new MangaFileBuilder(Kavita.Services.Scanner.Parser.NormalizePath(path), MangaFormat.Archive).Build();
        var series = new SeriesBuilder(seriesName)
            .WithVolume(new VolumeBuilder("0").WithChapter(new ChapterBuilder("1").WithFile(file).Build()).Build()).Build();
        series.FolderPath = Kavita.Services.Scanner.Parser.NormalizePath(Path.GetDirectoryName(path)!);
        _comics.Series = [series];
        _unitOfWork.LibraryRepository.Update(_comics);
        await _unitOfWork.CommitAsync();

        return (series, file);
    }

    [Fact]
    public async Task LibraryBook_Edited_IsWrittenRenamedAndKeepsItsFileRecord()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        await SaveDraft("a.cbz");
        var filed = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });
        Assert.True(filed.Success, filed.Error);
        var (series, file) = await AddToLibrary(filed.TargetPath!, "Captain China");
        var books = LibraryBooks();

        var book = await books.GetAsync(file.Id);
        Assert.True(book.HasRecord);
        Assert.True(book.CanHoldMetadata);
        Assert.Equal(file.Id, book.Draft.FileId);
        Assert.Equal("Captain China", book.Draft.Metadata.Series);
        Assert.Equal("1950", book.Draft.StartYear);

        var result = await books.SaveAsync(book.Draft with
        {
            Metadata = book.Draft.Metadata with { Number = "2", Title = "The Jade Idol" },
        });

        Assert.True(result.Success, result.Error);
        Assert.True(result.MetadataWritten);
        Assert.NotEqual(filed.TargetPath, result.TargetPath);
        Assert.False(File.Exists(filed.TargetPath));
        Assert.True(File.Exists(result.TargetPath));
        Assert.Contains("#002", Path.GetFileName(result.TargetPath!));
        Assert.Equal("2", _archive.GetComicInfo(result.TargetPath!)!.Number);

        // Kavita's file keeps its id at the new path; the record follows it and holds the new details
        var moved = await _unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(series.Id);
        Assert.Equal(result.TargetPath, moved!.Volumes.Single().Chapters.Single().Files.Single(f => f.Id == file.Id).FilePath);
        // Kavita 0.9.2's scanner is told to read the file again (see ScanMarks)
        Assert.Equal(DateTime.UnixEpoch, moved.Volumes.Single().Chapters.Single().Files.Single(f => f.Id == file.Id).FileLastWriteTimeUtc);
        var record = await _unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(result.TargetPath!);
        Assert.NotNull(record);
        Assert.Equal(file.Id, record.MangaFileId);
        Assert.Contains("The Jade Idol", record.DetailsJson);
        Assert.Null(await _unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(filed.TargetPath!));
        await _scheduler.Received().EnqueueScanSeries(_comics.Id, series.Id, true);
    }

    [Fact]
    public async Task LibraryBook_WithoutARecord_StartsFromTheFileAndGetsOne()
    {
        var service = await Setup();
        var path = Path.Combine(_books, "Comics", "Old Series", "old name.cbz");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        MakeCbz("x.cbz");
        File.Move(Import("x.cbz"), path);
        var (_, file) = await AddToLibrary(path, "Old Series");
        var books = LibraryBooks();

        var book = await books.GetAsync(file.Id);
        Assert.False(book.HasRecord);
        Assert.Equal("Old Series", book.Draft.Metadata.Series); // the series Kavita put it in

        var result = await books.SaveAsync(book.Draft with { Metadata = book.Draft.Metadata with { Number = "1", ReleaseDate = "1950" } });

        Assert.True(result.Success, result.Error);
        Assert.Equal("Old Series", _archive.GetComicInfo(result.TargetPath!)!.Series);
        var record = await _unitOfWork.OrganizerRepository.GetBookRecordByPathAsync(result.TargetPath!);
        Assert.Equal(file.Id, record!.MangaFileId);
    }

    [Fact]
    public async Task LibrarySeries_MatchedAgain_SavesEveryBookAndScansOnce()
    {
        await Setup();
        var folder = Path.Combine(_books, "Comics", "Old Series");
        Directory.CreateDirectory(folder);
        var files = new List<MangaFile>();
        var series = new SeriesBuilder("Old Series").Build();
        series.FolderPath = Kavita.Services.Scanner.Parser.NormalizePath(folder);
        foreach (var n in new[] { "1", "2" })
        {
            MakeCbz($"x{n}.cbz", "image " + n);
            var path = Path.Combine(folder, $"old {n}.cbz");
            File.Move(Import($"x{n}.cbz"), path);
            var file = new MangaFileBuilder(Kavita.Services.Scanner.Parser.NormalizePath(path), MangaFormat.Archive).Build();
            files.Add(file);
            series.Volumes.Add(new VolumeBuilder("0").WithChapter(new ChapterBuilder(n).WithFile(file).Build()).Build());
        }
        // A file Kavita still lists but which is gone from disk is left out, not an error
        series.Volumes.Add(new VolumeBuilder("0").WithChapter(new ChapterBuilder("3")
            .WithFile(new MangaFileBuilder(Path.Combine(folder, "gone.cbz"), MangaFormat.Archive).Build()).Build()).Build());
        _comics.Series = [series];
        _unitOfWork.LibraryRepository.Update(_comics);
        await _unitOfWork.CommitAsync();
        var books = LibraryBooks();

        var listed = await books.GetSeriesAsync(series.Id);
        Assert.Equal(2, listed.Books.Count);
        Assert.Single(listed.Missing);
        Assert.Equal(["1", "2"], listed.Books.Select(b => b.KavitaNumber).Order().ToArray());

        var drafts = listed.Books.Select(b => b.Draft with
        {
            Metadata = b.Draft.Metadata with { Series = "New Series", Number = b.KavitaNumber, Publisher = "Avon" },
            ProviderIds = new Dictionary<string, string> { ["comicvine"] = "9" + b.KavitaNumber },
        }).ToList();
        var results = await books.SaveManyAsync(drafts);

        Assert.All(results, r => Assert.True(r.Result.Success, r.Result.Error));
        Assert.All(results, r => Assert.Contains("New Series", r.Result.TargetPath));
        Assert.Equal("Avon", _archive.GetComicInfo(results[0].Result.TargetPath!)!.Publisher);
        // The books changed series, so the library is scanned, once
        await _scheduler.Received(1).EnqueueScanLibrary(_comics.Id);
        await _scheduler.DidNotReceive().EnqueueScanSeries(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<bool>());
    }

    [Fact]
    public async Task LibraryBook_ThatCannotBeNamed_IsLeftUntouched()
    {
        await Setup();
        var path = Path.Combine(_books, "Comics", "Old Series", "old name.cbz");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        MakeCbz("x.cbz");
        File.Move(Import("x.cbz"), path);
        var before = File.ReadAllBytes(path);
        var (_, file) = await AddToLibrary(path, "Old Series");
        var books = LibraryBooks();
        var book = await books.GetAsync(file.Id);

        var result = await books.SaveAsync(book.Draft with { Metadata = book.Draft.Metadata with { Series = null, Title = null } });

        Assert.False(result.Success);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Apply_WithoutAMatch_KeepsEverythingTheFileAlreadySays()
    {
        // A CBZ that already carries details: filing it without matching must not strip any of them
        var service = await Setup();
        var path = Import("a.cbz");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var image = zip.CreateEntry("001.jpg").Open()) image.Write([1, 2, 3]);
            using var info = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open());
            info.Write("""
                <?xml version="1.0" encoding="utf-8"?>
                <ComicInfo>
                  <Series>Captain China</Series><Number>1</Number><Year>1950</Year><Month>3</Month><Day>14</Day>
                  <Writer>Jane Doe</Writer><Penciller>John Roe</Penciller><Tags>Pulp, Adventure Serial</Tags>
                  <Genre>Action</Genre><Publisher>Avon</Publisher>
                </ComicInfo>
                """);
        }

        var draft = await _import.GetDraftAsync("a.cbz");
        await _import.SaveDraftAsync(draft with { LibraryId = _comics.Id });
        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });

        Assert.True(result.Success, result.Error);
        var after = _archive.GetComicInfo(result.TargetPath!)!;
        Assert.Equal("John Roe", after.Penciller);
        Assert.Contains("Pulp", after.Tags);
        Assert.Equal(3, after.Month);
        Assert.Equal(14, after.Day);
    }

    [Fact]
    public async Task Apply_WithoutAMatch_KeepsAnEpubsIllustratorsAndFullDate()
    {
        var service = await Setup();
        var path = Import("fables.epub");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Join(Directory.GetCurrentDirectory(), "Test Data/AesopsFables.epub"), path);
        // The file already says who illustrated it and when it came out, to the day
        Assert.True(new BookMetadataWriter(Substitute.For<ILogger<BookMetadataWriter>>()).Write(path, new BookMetadata
        {
            Title = "Fables", Writers = ["Aesop"], Illustrators = ["Arthur Rackham"], ReleaseDate = "1912-10-01", Language = "en",
        }).Success);

        var draft = await _import.GetDraftAsync("fables.epub");
        await _import.SaveDraftAsync(draft with { LibraryId = _comics.Id, Kind = BookKind.Single });
        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "fables.epub" });

        Assert.True(result.Success, result.Error);
        var after = Kavita.Services.Organizer.Metadata.BookMetadataReader.Read(result.TargetPath!).Current!;
        Assert.Equal(["Arthur Rackham"], after.Illustrators!);
        Assert.Equal("1912-10-01", after.ReleaseDate);
        Assert.Equal(["Aesop"], after.Writers!);
    }

    /// <summary>Makes the database itself refuse the record of any book filed with this number</summary>
    private Task RefuseRecordOf(string number) => _context.Database.ExecuteSqlRawAsync(
        "CREATE TRIGGER refuse BEFORE INSERT ON BookRecord WHEN NEW.FilePath LIKE '%#" + number + "%' BEGIN SELECT RAISE(ABORT, 'refused'); END");

    [Fact]
    public async Task Apply_RecordCannotBeSaved_PutsTheFileBack_AndTheNextBookIsUnaffected()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        MakeCbz("b.cbz", "image two");
        await SaveDraft("a.cbz");
        await SaveDraft("b.cbz", new BookMetadata { Series = "Captain China", Number = "2", Publisher = "Avon", ReleaseDate = "1950" });
        await RefuseRecordOf("001");

        var results = await service.ApplyManyAsync(new ImportApplyBatchRequestDto { RelativePaths = ["a.cbz", "b.cbz"] });

        Assert.False(results[0].Result.Success);
        Assert.Contains("put back in Import", results[0].Result.Error);
        Assert.True(File.Exists(Import("a.cbz")));
        Assert.NotNull(await _unitOfWork.OrganizerRepository.GetImportDraftAsync("a.cbz"));
        // The refused record is not tried again with the next book's
        Assert.True(results[1].Result.Success, results[1].Result.Error);
        var filed = Assert.Single(Directory.GetFiles(Path.Combine(_books, "Comics"), "*", SearchOption.AllDirectories));
        Assert.Equal(Parser.NormalizePath(results[1].Result.TargetPath!), Parser.NormalizePath(filed));
        Assert.Equal(Parser.NormalizePath(filed), (await _context.BookRecord.AsNoTracking().SingleAsync()).FilePath);
    }

    [Fact]
    public async Task Apply_RecordCannotBeSaved_ARepackedArchiveKeepsItsOriginal()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        using (var tar = new System.Formats.Tar.TarWriter(File.Create(Import("c.cbt"))))
        {
            var page = Path.Combine(_books, "001.jpg");
            File.WriteAllText(page, "image three");
            tar.WriteEntry(page, "001.jpg");
            File.Delete(page);
        }
        File.Delete(Import("a.cbz"));
        var before = File.ReadAllBytes(Import("c.cbt"));
        await SaveDraft("c.cbt");
        await RefuseRecordOf("001");

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "c.cbt" });

        Assert.False(result.Success);
        Assert.Contains("put back in Import", result.Error);
        Assert.Equal(before, File.ReadAllBytes(Import("c.cbt")));
        Assert.Equal([Import("c.cbt")], Directory.GetFiles(Path.Combine(_books, "Import")));
        Assert.Empty(Directory.GetFiles(Path.Combine(_books, "Comics"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task BookThatComesBack_IsKnown_AndFiledAgainFromItsRecord()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        var draft = await _import.GetDraftAsync("a.cbz");
        await _import.SaveDraftAsync(draft with
        {
            Metadata = new BookMetadata { Series = "Captain China", Number = "1", ReleaseDate = "1950", Tags = ["Adventure"] },
            LibraryId = _comics.Id,
            StartYear = "1950",
            ProviderIds = new Dictionary<string, string> { ["comicvine"] = "123" },
        });
        var first = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });
        Assert.True(first.Success, first.Error);

        // The book leaves the library under some other name and turns up in Import again
        File.Move(first.TargetPath!, Import("came back.cbz"));

        var item = (await _import.ListImportAsync()).Items.Single(i => i.RelativePath == "came back.cbz");
        Assert.NotNull(item.Known);
        Assert.Equal("record", item.Known.Source);
        Assert.False(item.Known.StillInLibrary);
        Assert.Equal("Captain China", item.Known.Series);

        var returning = await _import.GetDraftAsync("came back.cbz");
        Assert.True(returning.FromRecord);
        Assert.Equal(_comics.Id, returning.LibraryId);
        Assert.Equal("1950", returning.StartYear);
        Assert.Equal(["Adventure"], returning.Metadata.Tags!);

        // Filed again without opening the editor, with no duplicate question, and one record left
        var again = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "came back.cbz" });
        Assert.True(again.Success, again.Error);
        Assert.False(again.NeedsConfirmation);
        Assert.Equal(first.TargetPath, again.TargetPath);
        var records = await _unitOfWork.OrganizerRepository.GetBookRecordsByFingerprintAsync(
            FileFingerprint.Compute(again.TargetPath!).ContentFingerprint!);
        Assert.Single(records);
    }

    [Fact]
    public async Task BookKnownOnlyToTheLibrary_ComingBack_IsNotADuplicate()
    {
        // The first run: Kavita still has the book's entry, its file moved to Import, and no organizer record yet
        var service = await Setup();
        MakeCbz("a.cbz");
        var gone = new MangaFileBuilder(Path.Combine(_books, "Comics", "Old Name", "a.cbz"), MangaFormat.Archive).Build();
        gone.ContentFingerprint = FileFingerprint.Compute(Import("a.cbz")).ContentFingerprint;
        _comics.Series = [new SeriesBuilder("Old Name")
            .WithVolume(new VolumeBuilder("0").WithChapter(new ChapterBuilder("1").WithFile(gone).Build()).Build()).Build()];
        _unitOfWork.LibraryRepository.Update(_comics);
        await _unitOfWork.CommitAsync();

        var item = (await _import.ListImportAsync()).Items.Single();
        Assert.Equal("library", item.Known!.Source);
        Assert.False(item.Known.StillInLibrary);
        Assert.True(item.Matches.Single(m => m.Kind != "series-name").FileMissing);
        var draft = await _import.GetDraftAsync("a.cbz");
        Assert.Equal(_comics.Id, draft.LibraryId); // its library, kept
        Assert.Equal("Old Name", draft.Metadata.Series);

        await SaveDraft("a.cbz");
        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });

        Assert.True(result.Success, result.Error);
        Assert.False(result.NeedsConfirmation);
        Assert.Contains(result.Warnings, w => w.StartsWith("Coming back to Comics"));
    }

    [Fact]
    public async Task SecondCopy_OfABookStillInTheLibrary_IsNotTreatedAsComingBack()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        await SaveDraft("a.cbz");
        var filed = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });
        Assert.True(filed.Success, filed.Error);

        File.Copy(filed.TargetPath!, Import("copy.cbz"));

        var item = (await _import.ListImportAsync()).Items.Single(i => i.RelativePath == "copy.cbz");
        Assert.True(item.Known!.StillInLibrary);
        Assert.False((await _import.GetDraftAsync("copy.cbz")).FromRecord);
    }

    [Fact]
    public async Task Scan_UsesTheRecord_EvenWithLibraryMetadataOff()
    {
        await Setup();
        MakeCbz("Drop/Some name 5.cbz");
        var path = Import("Drop/Some name 5.cbz");
        _records.Find(Parser.NormalizePath(path)).Returns(BookRecordIndex.ToComicInfo(new BookMetadata
        {
            Series = "From The Record", Volume = "3", Tags = ["kept apart"], Genres = ["action"], Illustrators = ["An Artist"],
        }));

        var info = _readingItems.ParseFile(path, Path.GetDirectoryName(path)!, _books, LibraryType.Manga, enableMetadata: false).Info;

        Assert.NotNull(info);
        Assert.Equal("From The Record", info.Series);
        Assert.Equal("3", info.Volumes);
        Assert.Equal("kept apart", info.ComicInfo!.Tags);
        Assert.Equal("action", info.ComicInfo.Genre);
        Assert.Equal("An Artist", info.ComicInfo.CoverArtist);
    }

    [Fact]
    public async Task Apply_WithoutSavedDetails_DoesNothing()
    {
        var service = await Setup();
        MakeCbz("a.cbz");

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });

        Assert.False(result.Success);
        Assert.True(File.Exists(Import("a.cbz")));
    }

    [Fact]
    public async Task Apply_BookAlreadyInALibrary_AsksFirst_ThenFilesWhenConfirmed()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        var fingerprint = FileFingerprint.Compute(Import("a.cbz")).ContentFingerprint;
        // The library's copy is really there on disk: a second copy, which must be asked about
        var elsewhere = Path.Combine(_books, "Comics", "Captain China", "a.cbz");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        File.Copy(Import("a.cbz"), elsewhere);
        var existing = new MangaFileBuilder(elsewhere, MangaFormat.Archive).Build();
        existing.ContentFingerprint = fingerprint;
        _comics.Series = [new SeriesBuilder("Captain China")
            .WithVolume(new VolumeBuilder("0").WithChapter(new ChapterBuilder("1").WithFile(existing).Build()).Build()).Build()];
        _unitOfWork.LibraryRepository.Update(_comics);
        await _unitOfWork.CommitAsync();
        await SaveDraft("a.cbz");
        var before = File.ReadAllBytes(Import("a.cbz"));

        var asked = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });

        Assert.False(asked.Success);
        Assert.True(asked.NeedsConfirmation);
        Assert.Contains(asked.Warnings, w => w.Contains("already in Comics"));
        Assert.Equal(before, File.ReadAllBytes(Import("a.cbz")));

        var filed = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz", Confirmed = true });

        Assert.True(filed.Success, filed.Error);
        Assert.False(File.Exists(Import("a.cbz")));
    }

    [Fact]
    public async Task Apply_SameDetails_DifferentContent_BothFiled_TheCrc32KeepsThemApart()
    {
        var service = await Setup();
        MakeCbz("a.cbz");
        MakeCbz("b.cbz", "image two");
        await SaveDraft("a.cbz");
        await SaveDraft("b.cbz");
        Assert.True((await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" })).Success);

        var second = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "b.cbz" });

        // Different content gives a different CRC32 and so a different name; both are filed
        Assert.True(second.Success, second.Error);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_books, "Comics", "Captain China (1950)")).Length);
    }

    [Fact]
    public async Task Apply_FormatThatCannotHoldDetails_IsFiledByName_WithANote()
    {
        var service = await Setup();
        var pdf = Import("captain.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(pdf)!);
        File.WriteAllText(pdf, "%PDF-1.4 not really a pdf");
        await SaveDraft("captain.pdf");
        var before = File.ReadAllBytes(pdf);

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "captain.pdf" });

        Assert.True(result.Success, result.Error);
        Assert.False(result.MetadataWritten);
        Assert.Contains(result.Warnings, w => w.Contains("kept in the organizer's record"));
        Assert.Equal(before, File.ReadAllBytes(result.TargetPath!));
        Assert.EndsWith(".pdf", result.TargetPath);
    }

    [Fact]
    public async Task Apply_SeriesAlreadyInTheLibrary_JoinsItsExistingFolder()
    {
        var service = await Setup();
        var existingFolder = Path.Combine(_books, "Comics", "Captain China (1949)");
        Directory.CreateDirectory(existingFolder);
        var series = new SeriesBuilder("Captain China").Build();
        series.FolderPath = Kavita.Services.Scanner.Parser.NormalizePath(existingFolder);
        series.LowestFolderPath = series.FolderPath;
        _comics.Series = [series];
        _unitOfWork.LibraryRepository.Update(_comics);
        await _unitOfWork.CommitAsync();
        MakeCbz("a.cbz");
        await SaveDraft("a.cbz");

        var preview = await _import.PreviewNameAsync(await _import.GetDraftAsync("a.cbz"));
        Assert.True(preview.ExistingSeriesFolder);
        Assert.Equal("Captain China (1949)", preview.Folder);

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" });

        Assert.True(result.Success, result.Error);
        Assert.StartsWith(Kavita.Services.Scanner.Parser.NormalizePath(existingFolder) + "/", result.TargetPath);
        Assert.False(Directory.Exists(Path.Combine(_books, "Comics", "Captain China (1950)")));
    }

    /// <summary>Files a book with or without a start year; returns where it went</summary>
    private async Task<string> FileBook(ImportApplyService service, string number, string? startYear, string series = "Captain China", string? edition = null)
    {
        var name = $"{series} {number} {startYear}.cbz";
        MakeCbz(name, $"image {series} {number} {startYear}");
        var draft = await _import.GetDraftAsync(name);
        await _import.SaveDraftAsync(draft with
        {
            Metadata = new BookMetadata { Series = series, Number = number }, LibraryId = _comics.Id, StartYear = startYear, Edition = edition,
        });
        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = name, Confirmed = true });
        Assert.True(result.Success, result.Error);
        Assert.Empty(result.Warnings.Where(w => w.Contains("start year")));
        Assert.True(File.Exists(result.TargetPath));
        return result.TargetPath!;
    }

    private string Folder(string path) => Path.GetFileName(Path.GetDirectoryName(path)!);
    private string[] SeriesFoldersOnDisk() => Directory.GetDirectories(Path.Combine(_books, "Comics")).Select(d => Path.GetFileName(d)!).Order().ToArray();

    private async Task EveryRecordPointsAtItsFile() =>
        Assert.All(await _context.BookRecord.AsNoTracking().ToListAsync(), r => Assert.True(File.Exists(r.FilePath), r.FilePath));

    [Fact]
    public async Task SeriesFolder_LibraryBookGetsAStartYear_FolderIsRenamed_EveryBookKeepsItsPlace()
    {
        var service = await Setup();
        var path = await FileBook(service, "1", null);
        Assert.Equal("Captain China", Folder(path));
        var (series, file) = await AddToLibrary(path, "Captain China (1950)");
        // Filed since the last scan: Kavita has no file for it yet, only its record
        var unscanned = await FileBook(service, "2", null);

        var books = LibraryBooks();
        var book = await books.GetAsync(file.Id);
        Assert.Equal("Captain China", (await books.PreviewNameAsync(book.Draft)).Folder);
        Assert.Equal("Captain China (1950)", (await books.PreviewNameAsync(book.Draft with { StartYear = "1950" })).Folder);
        Assert.Equal(["Captain China"], SeriesFoldersOnDisk()); // a preview changes nothing
        var result = await books.SaveAsync(book.Draft with { StartYear = "1950" });

        Assert.True(result.Success, result.Error);
        Assert.Equal("Captain China (1950)", Folder(result.TargetPath!));
        Assert.True(File.Exists(result.TargetPath));
        Assert.Equal(["Captain China (1950)"], SeriesFoldersOnDisk());
        Assert.True(File.Exists(Path.Combine(_books, "Comics", "Captain China (1950)", Path.GetFileName(unscanned))));
        await EveryRecordPointsAtItsFile();
        var after = await _context.MangaFile.AsNoTracking().SingleAsync();
        Assert.Equal((file.Id, result.TargetPath), (after.Id, after.FilePath));
        Assert.EndsWith("/Captain China (1950)", (await _context.Series.AsNoTracking().SingleAsync(s => s.Id == series.Id)).FolderPath);
    }

    [Fact]
    public async Task SeriesFolder_NextBookFiledWithAStartYear_JoinsTheSeriesAndItsFolderGetsTheYear()
    {
        var service = await Setup();
        await AddToLibrary(await FileBook(service, "1", null), "Captain China");

        var path = await FileBook(service, "2", "1950");

        Assert.Equal("Captain China (1950)", Folder(path));
        Assert.Equal(["Captain China (1950)"], SeriesFoldersOnDisk());
        await EveryRecordPointsAtItsFile();
    }

    [Fact]
    public async Task SeriesFolder_WrongYearCorrected_FolderFollows_OnlyOnceItsBooksAgree()
    {
        var service = await Setup();
        var first = await FileBook(service, "1", "1905");
        var (_, file) = await AddToLibrary(first, "Captain China (1905)");
        var second = await FileBook(service, "2", "1905");
        var books = LibraryBooks();

        await books.SaveAsync((await books.GetAsync(file.Id)).Draft with { StartYear = "1950" });
        Assert.Equal(["Captain China (1905)"], SeriesFoldersOnDisk()); // the other book still says 1905

        (await _context.BookRecord.SingleAsync(r => r.FilePath.EndsWith(Path.GetFileName(second)))).StartYear = "1950";
        await _context.SaveChangesAsync();
        await books.SaveAsync((await books.GetAsync(file.Id)).Draft);
        Assert.Equal(["Captain China (1950)"], SeriesFoldersOnDisk());
        await EveryRecordPointsAtItsFile();
    }

    [Fact]
    public async Task SeriesFolder_YearRemoved_OrFolderNamedOtherwise_IsKept()
    {
        var service = await Setup();
        var (_, file) = await AddToLibrary(await FileBook(service, "1", "1950"), "Captain China (1950)");
        var books = LibraryBooks();
        await books.SaveAsync((await books.GetAsync(file.Id)).Draft with { StartYear = null });
        Assert.Equal(["Captain China (1950)"], SeriesFoldersOnDisk());

        Assert.True((await Mover().MoveSeriesFolderAsync(_comics.Series.First().Id, "My own name")).Success);
        await books.SaveAsync((await books.GetAsync(file.Id)).Draft with { StartYear = "1951" });
        Assert.Equal(["My own name"], SeriesFoldersOnDisk());
    }

    /// <summary>Kavita calls a comic series "Captain China (1950)", so its folder is found through the records</summary>
    [Fact]
    public async Task ComicSeries_NextIssueWithoutAYear_JoinsTheExistingFolder()
    {
        var service = await Setup();
        await AddToLibrary(await FileBook(service, "1", "1950"), "Captain China (1950)");
        Assert.Equal("Captain China (1950)", Folder(await FileBook(service, "2", null)));
        Assert.Equal(["Captain China (1950)"], SeriesFoldersOnDisk());
    }

    [Fact]
    public async Task ComicSeries_SameNameFromAnotherYear_StaysApart()
    {
        var service = await Setup();
        await FileBook(service, "1", "1940", "Batman");
        await FileBook(service, "1", "2016", "Batman");
        Assert.Equal(["Batman (1940)", "Batman (2016)"], SeriesFoldersOnDisk());

        // Which one is meant cannot be told, so it goes to neither
        Assert.Equal("Batman", Folder(await FileBook(service, "5", null, "Batman")));
        Assert.Equal(["Batman", "Batman (1940)", "Batman (2016)"], SeriesFoldersOnDisk());
    }

    [Fact]
    public async Task SeriesFolder_AlreadyTaken_SaysSo_AndTheBookIsStillSaved()
    {
        var service = await Setup();
        var (_, file) = await AddToLibrary(await FileBook(service, "1", null), "Captain China");
        Directory.CreateDirectory(Path.Combine(_books, "Comics", "Captain China (1950)"));
        var books = LibraryBooks();

        var result = await books.SaveAsync((await books.GetAsync(file.Id)).Draft with { StartYear = "1950" });

        Assert.True(result.Success, result.Error);
        Assert.Contains(result.Warnings, w => w.Contains("start year") && w.Contains("already exists"));
        Assert.Equal("Captain China", Folder(result.TargetPath!));
        await EveryRecordPointsAtItsFile();
    }

    /// <summary>A book filed where Kavita would never read it would be in the library and not show up</summary>
    [Fact]
    public async Task Apply_LibraryDoesNotReadThisKindOfFile_StaysInImport()
    {
        var service = await Setup();
        _comics.LibraryFileTypes = [new LibraryFileTypeGroup { FileTypeGroup = FileTypeGroup.Epub }];
        _unitOfWork.LibraryRepository.Update(_comics);
        await _unitOfWork.CommitAsync();
        MakeCbz("a.cbz");
        await SaveDraft("a.cbz");

        var result = await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz", Confirmed = true });

        Assert.False(result.Success);
        Assert.Contains("Comics is not set to read CBZ files", result.Error);
        Assert.True(File.Exists(Import("a.cbz")));

        _comics.LibraryFileTypes.Add(new LibraryFileTypeGroup { FileTypeGroup = FileTypeGroup.Archive });
        await _unitOfWork.CommitAsync();
        Assert.True((await service.ApplyAsync(new ImportApplyRequestDto { RelativePath = "a.cbz" })).Success);
    }

    private NamingService Naming() => new(Substitute.For<ILogger<NamingService>>(), _unitOfWork, new BookNamer(), Mover());

    [Fact]
    public async Task Naming_SavedPatterns_AreUsedWhenFiling_AndOnlyChangesAreKept()
    {
        var service = await Setup();
        var naming = Naming();
        var saved = await naming.SaveAsync(new NamingPatterns { Issue = " {Series} No. {Number}< ({Crc32})> " });
        Assert.Equal("{Series} No. {Number}< ({Crc32})>", saved.Patterns.Issue);
        Assert.Equal(NamingPatterns.Defaults.Volume, saved.Patterns.Volume);
        Assert.Equal("Batman No. 1 (5E6F7A8B).cbz", saved.Check.Examples["issue"][0]);
        Assert.DoesNotContain("volume", await _unitOfWork.OrganizerRepository.GetSettingAsync("NamingPatterns"));

        Assert.StartsWith("Captain China No. 1 (", Path.GetFileName(await FileBook(service, "1", "1950")));

        await naming.SaveAsync(new NamingPatterns());
        Assert.StartsWith("Captain China (1950) #002", Path.GetFileName(await FileBook(service, "2", "1950")));
    }

    [Theory]
    [InlineData("{Series}", "{Number}")] // every issue would get one name
    [InlineData("{Series}/{Number}", "/")]
    [InlineData("{Sereis} {Number}", "Unknown")]
    [InlineData("", "{Number}")]
    public async Task Naming_ProblemPatterns_AreRefused_WithoutHidingTheOthersExamples(string issue, string expected)
    {
        await Setup();
        var naming = Naming();
        var check = naming.Check(new NamingPatterns { Issue = issue });
        Assert.Contains(expected, Assert.Single(check.Problems["issue"]));
        Assert.False(check.Examples.ContainsKey("issue"));
        Assert.Equal(6, check.Examples.Count);
        await Assert.ThrowsAsync<ArgumentException>(() => naming.SaveAsync(new NamingPatterns { Issue = issue }));
        Assert.Equal(new NamingPatterns(), (await naming.GetAsync()).Patterns);
    }

    /// <summary>Puts every filed book into Kavita as a scan would, as one series</summary>
    private async Task<Series> Scanned(string seriesName, params string[] paths)
    {
        var volume = new VolumeBuilder("0");
        foreach (var (path, i) in paths.Select((p, i) => (p, i)))
        {
            volume.WithChapter(new ChapterBuilder((i + 1).ToString()).WithFile(
                new MangaFileBuilder(Kavita.Services.Scanner.Parser.NormalizePath(path), MangaFormat.Archive).Build()).Build());
        }
        var series = new SeriesBuilder(seriesName).WithVolume(volume.Build()).Build();
        series.LowestFolderPath = series.FolderPath = Kavita.Services.Scanner.Parser.NormalizePath(Path.GetDirectoryName(paths[0])!);
        series.LibraryId = _comics.Id;
        _context.Series.Add(series);
        await _context.SaveChangesAsync();
        await _unitOfWork.OrganizerRepository.LinkBookRecordsToFilesAsync();
        return series;
    }

    [Fact]
    public async Task Renames_AreListedFirst_ThenDone_WithTheSameFilesAndRecords()
    {
        var service = await Setup();
        var first = await FileBook(service, "1", "1950");
        var second = await FileBook(service, "2", "1950");
        var series = await Scanned("Captain China (1950)", first, second);
        var ids = await _context.MangaFile.AsNoTracking().Select(f => f.Id).Order().ToListAsync();
        var naming = Naming();
        Assert.Empty(await naming.PreviewRenamesAsync()); // names already follow the patterns

        await naming.SaveAsync(new NamingPatterns { SeriesFolder = "{Series}< [{StartYear}]>", Issue = "{Series} {Number:000}< ({Crc32})>" });
        var plan = Assert.Single(await naming.PreviewRenamesAsync());
        Assert.Equal(("Captain China (1950)", "Captain China [1950]"), (plan.Folder, plan.NewFolder));
        Assert.Equal(2, plan.Files.Count);
        Assert.StartsWith("Captain China 001 (", plan.Files[0].NewName);
        Assert.Empty(plan.Problems);
        Assert.True(File.Exists(first)); // only listed

        var result = await naming.RenameSeriesAsync(series.Id);

        Assert.Equal(3, result.Renamed);
        Assert.Empty(result.Problems);
        Assert.Equal(["Captain China [1950]"], SeriesFoldersOnDisk());
        Assert.Equal(plan.Files.Select(f => f.NewName).Order(),
            Directory.GetFiles(Path.Combine(_books, "Comics", "Captain China [1950]")).Select(f => Path.GetFileName(f)!).Order());
        await EveryRecordPointsAtItsFile();
        var files = await _context.MangaFile.AsNoTracking().ToListAsync();
        Assert.Equal(ids, files.Select(f => f.Id).Order());
        Assert.All(files, f => Assert.True(File.Exists(f.FilePath)));
        Assert.Empty(await naming.PreviewRenamesAsync());
    }

    [Fact]
    public async Task Renames_TwoBooksWithOneName_NeitherIsTouched()
    {
        var service = await Setup();
        var first = await FileBook(service, "1", "1950");
        var second = await FileBook(service, "2", "1950");
        var series = await Scanned("Captain China (1950)", first, second);
        foreach (var record in _context.BookRecord) record.DetailsJson = record.DetailsJson.Replace("\"number\":\"2\"", "\"number\":\"1\"");
        await _context.SaveChangesAsync();
        var naming = Naming();
        await naming.SaveAsync(new NamingPatterns { Issue = "{Series} {Number:000}" });

        var plan = Assert.Single(await naming.PreviewRenamesAsync());
        Assert.Empty(plan.Files);
        Assert.Contains("would both be called Captain China 001.cbz", Assert.Single(plan.Problems));
        await naming.RenameSeriesAsync(series.Id);
        Assert.True(File.Exists(first) && File.Exists(second));
    }

    [Fact]
    public async Task Renames_BooksThatDisagreeOnTheStartYear_KeepTheirFolder()
    {
        var service = await Setup();
        var first = await FileBook(service, "1", "1950");
        var second = await FileBook(service, "2", "1950");
        await Scanned("Captain China (1950)", first, second);
        (await _context.BookRecord.FirstAsync()).StartYear = "1951";
        await _context.SaveChangesAsync();
        var naming = Naming();
        await naming.SaveAsync(new NamingPatterns { SeriesFolder = "{Series}< [{StartYear}]>" });
        Assert.All(await naming.PreviewRenamesAsync(), p => Assert.Null(p.NewFolder));
    }

    /// <summary>The file holds the sort name; the record and the editor do not, so a later rename leaves nothing stale</summary>
    [Fact]
    public async Task SortName_IsWrittenIntoTheFile_AndFollowsARename()
    {
        var service = await Setup();
        var path = await FileBook(service, "1", "1994", "The Witcher");
        Assert.Equal("Witcher, The", _archive.GetComicInfo(path)!.SeriesSort);
        Assert.Null(Kavita.Services.Organizer.Metadata.BookMetadataReader.Read(path).Current!.SeriesSort);
        var (_, file) = await AddToLibrary(path, "The Witcher");
        var books = LibraryBooks();
        var draft = (await books.GetAsync(file.Id)).Draft;
        Assert.Null(draft.Metadata.SeriesSort);
        Assert.Equal("Witcher, The", (await books.PreviewNameAsync(draft)).SeriesSort);

        var renamed = await books.SaveAsync(draft with { Metadata = draft.Metadata with { Series = "Geralt" } });
        Assert.True(renamed.Success, renamed.Error);
        Assert.True(string.IsNullOrEmpty(_archive.GetComicInfo(renamed.TargetPath!)!.SeriesSort));
    }
}
