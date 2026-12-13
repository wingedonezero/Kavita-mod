using System.IO.Abstractions;
using System.IO.Compression;
using System.Text;
using Kavita.API.Services;
using Kavita.Database.Tests;
using Kavita.Services.Organizer;
using Kavita.Services.Reading;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: the Import listing reads files only and reports what to check
/// </summary>
public class ImportServiceTests(ITestOutputHelper output) : AbstractDbTest(output), IDisposable
{
    private readonly string _books = Path.Combine(Path.GetTempPath(), "kavita-mod-import-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_books)) Directory.Delete(_books, true);
    }

    private Kavita.API.Database.IUnitOfWork _unitOfWork = null!;

    private async Task<ImportService> CreateService()
    {
        var (unitOfWork, _, _) = await CreateDatabase();
        _unitOfWork = unitOfWork;
        var directoryService = new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem());
        var imageService = new ImageService(Substitute.For<ILogger<ImageService>>(), directoryService);
        var archiveService = new ArchiveService(Substitute.For<ILogger<ArchiveService>>(), directoryService, imageService,
            Substitute.For<IMediaErrorService>());
        var bookService = new BookService(Substitute.For<ILogger<BookService>>(), directoryService, imageService,
            Substitute.For<IMediaErrorService>(), unitOfWork);
        var readingItemService = new ReadingItemService(archiveService, bookService, imageService, directoryService,
            Substitute.For<ILogger<ReadingItemService>>(), Substitute.For<IMediaErrorService>());

        return new ImportService(Substitute.For<ILogger<ImportService>>(), unitOfWork, readingItemService,
            new Kavita.Services.Organizer.Naming.BookNamer());
    }

    private static void MakeCbz(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var stream = archive.CreateEntry("001.png").Open();
        stream.Write(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="));
    }

    [Fact]
    public async Task BooksFolder_MustExist_AndGetsAnImportFolder()
    {
        var service = await CreateService();

        await Assert.ThrowsAsync<ArgumentException>(() => service.SetBooksFolderAsync(Path.Combine(_books, "missing")));

        Directory.CreateDirectory(_books);
        var settings = await service.SetBooksFolderAsync(_books);

        Assert.True(Directory.Exists(Path.Combine(_books, "Import")));
        Assert.EndsWith("/Import", settings.ImportFolder);
        Assert.Equal(settings.ImportFolder, (await service.GetSettingsAsync()).ImportFolder);
    }

    [Fact]
    public async Task Listing_WithoutBooksFolder_SaysSo()
    {
        var service = await CreateService();

        var listing = await service.ListImportAsync();

        Assert.NotNull(listing.Error);
        Assert.Empty(listing.Items);
    }

    [Fact]
    public async Task Listing_ReportsWhatToCheck_AndSkipsHiddenFiles()
    {
        var service = await CreateService();
        Directory.CreateDirectory(_books);
        await service.SetBooksFolderAsync(_books);
        var import = Path.Combine(_books, "Import");

        MakeCbz(Path.Combine(import, "Series A", "Series A v01.cbz"));
        File.Copy(Path.Combine(import, "Series A", "Series A v01.cbz"), Path.Combine(import, "Series A v01 copy.cbz"));
        File.WriteAllText(Path.Combine(import, "book.mobi"), "not really a mobi");
        File.WriteAllBytes(Path.Combine(import, "empty.epub"), []);
        File.WriteAllText(Path.Combine(import, ".hidden.epub"), "hidden");
        Directory.CreateDirectory(Path.Combine(import, ".cache"));
        File.WriteAllText(Path.Combine(import, ".cache", "x.cbz"), "hidden folder");
        File.WriteAllText(Path.Combine(import, BookMetadataWriter.TempPrefix + "abc.tmp"), "temp");

        var listing = await service.ListImportAsync();
        var byName = listing.Items.ToDictionary(i => i.RelativePath);

        Assert.Null(listing.Error);
        Assert.Equal(["book.mobi", "empty.epub", "Series A v01 copy.cbz", "Series A/Series A v01.cbz"], byName.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList());

        var cbz = byName["Series A/Series A v01.cbz"];
        Assert.True(cbz.KavitaCanRead);
        Assert.Equal("Series A", cbz.Series);
        Assert.Equal("1", cbz.Volume);
        Assert.NotNull(cbz.FileCrc32);
        Assert.Contains(cbz.Warnings, w => w.Contains("Same content as Series A v01 copy.cbz"));
        Assert.Contains(cbz.Warnings, w => w.Contains("no metadata of its own"));

        Assert.False(byName["book.mobi"].KavitaCanRead);
        Assert.Contains(byName["book.mobi"].Warnings, w => w.Contains("cannot open .mobi"));
        Assert.Contains(byName["empty.epub"].Warnings, w => w.Contains("empty"));
    }

    [Fact]
    public async Task Draft_StartsFromTheFile_IsSaved_AndGivesANamePreview()
    {
        var service = await CreateService();
        Directory.CreateDirectory(_books);
        await service.SetBooksFolderAsync(_books);
        MakeCbz(Path.Combine(_books, "Import", "Captain China v01.cbz"));
        var comics = Path.Combine(_books, "Comics");
        Directory.CreateDirectory(comics);
        var library = new Kavita.Models.Builders.LibraryBuilder("Comics", Kavita.Models.Entities.Enums.LibraryType.ComicVine)
            .WithFolders([new Kavita.Models.Entities.FolderPath { Path = comics }]).Build();
        _unitOfWork.LibraryRepository.Add(library);
        await _unitOfWork.CommitAsync();

        var fromFile = await service.GetDraftAsync("Captain China v01.cbz");
        Assert.False(fromFile.Saved);
        Assert.Equal("Captain China", fromFile.Metadata.Series);

        await service.SaveDraftAsync(fromFile with
        {
            Metadata = fromFile.Metadata with { Volume = null, Number = "1", Publisher = "Avon", ReleaseDate = "1950" },
            LibraryId = library.Id,
            StartYear = "1950",
        });
        var saved = await service.GetDraftAsync("Captain China v01.cbz");
        Assert.True(saved.Saved);
        Assert.Equal("Avon", saved.Metadata.Publisher);
        Assert.True((await service.ListImportAsync()).Items.Single().HasDraft);

        var preview = await service.PreviewNameAsync(saved);
        Assert.Null(preview.Error);
        Assert.Equal("Captain China (1950)", preview.Folder);
        Assert.Equal("Captain China (1950) #001 - (Avon) (1950) (CRC32).cbz", preview.FileName);
        Assert.False(preview.TargetExists);

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetDraftAsync("../outside.cbz"));
        Assert.Equal("Choose a library", (await service.PreviewNameAsync(saved with { LibraryId = null })).Error);
    }
}
