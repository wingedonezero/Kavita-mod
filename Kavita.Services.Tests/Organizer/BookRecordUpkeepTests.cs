using Kavita.API.Services.Organizer;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Services.Builders;
using Kavita.Services.Organizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Tests.Organizer;

/// <summary>
/// Kavita-mod: a book's record outlives its file by 30 days, and is never removed because a drive is not connected
/// </summary>
public class BookRecordUpkeepTests(ITestOutputHelper output) : AbstractDbTest(output), IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _library = Path.Combine(Path.GetTempPath(), "kavita-mod-upkeep-" + Guid.NewGuid().ToString("N"));
    private readonly Clock _clock = new();
    private readonly IBookRecordIndex _index = Substitute.For<IBookRecordIndex>();
    private DataContext _context = null!;

    public void Dispose()
    {
        if (Directory.Exists(_library)) Directory.Delete(_library, true);
    }

    private async Task<BookRecordUpkeep> Setup()
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        _context = context;
        Directory.CreateDirectory(_library);
        await File.WriteAllTextAsync(Path.Combine(_library, "another book.cbz"), "x");
        context.Library.Add(new LibraryBuilder("Books", LibraryType.Book).WithFolders([new FolderPath { Path = _library }]).Build());
        context.BookRecord.Add(new BookRecord
        {
            FilePath = Parser.NormalizePath(Book), DetailsJson = "{}", ContentFingerprint = "print",
        });
        await context.SaveChangesAsync();
        return new BookRecordUpkeep(Substitute.For<ILogger<BookRecordUpkeep>>(), unitOfWork, _index, _clock);
    }

    private string Book => Path.Combine(_library, "book.cbz");

    private Task<BookRecord?> Record() => _context.BookRecord.AsNoTracking().SingleOrDefaultAsync();

    [Fact]
    public async Task FileGone_RecordIsKeptFor30Days_ThenRemoved()
    {
        var upkeep = await Setup();
        Assert.Equal(0, await upkeep.RemoveLongGoneAsync());
        Assert.Equal(_clock.Now.UtcDateTime, (await Record())!.MissingSinceUtc);

        _clock.Now = _clock.Now.AddDays(29);
        Assert.Equal(0, await upkeep.RemoveLongGoneAsync());
        Assert.NotNull(await Record());
        _index.DidNotReceive().Invalidate();

        _clock.Now = _clock.Now.AddDays(1);
        Assert.Equal(1, await upkeep.RemoveLongGoneAsync());
        Assert.Null(await Record());
        _index.Received(1).Invalidate();
    }

    [Fact]
    public async Task FileComesBack_TheCountStartsAgain()
    {
        var upkeep = await Setup();
        await upkeep.RemoveLongGoneAsync();

        await File.WriteAllTextAsync(Book, "book");
        _clock.Now = _clock.Now.AddDays(40);
        await upkeep.RemoveLongGoneAsync();
        Assert.Null((await Record())!.MissingSinceUtc);

        File.Delete(Book);
        Assert.Equal(0, await upkeep.RemoveLongGoneAsync());
        Assert.NotNull(await Record());
    }

    [Theory]
    [InlineData(true)] // an empty mount point
    [InlineData(false)] // no folder at all
    public async Task LibraryFolderNotConnected_NothingIsCountedOrRemoved(bool emptyFolder)
    {
        var upkeep = await Setup();
        Directory.Delete(_library, true);
        if (emptyFolder) Directory.CreateDirectory(_library);

        await upkeep.RemoveLongGoneAsync();
        _clock.Now = _clock.Now.AddDays(400);
        Assert.Equal(0, await upkeep.RemoveLongGoneAsync());
        Assert.Null((await Record())!.MissingSinceUtc);
    }

    [Fact]
    public async Task SameBookStillInALibraryUnderAnotherName_IsKept()
    {
        var upkeep = await Setup();
        var moved = Path.Combine(_library, "another book.cbz");
        var chapter = new ChapterBuilder("1").WithFile(new MangaFileBuilder(moved, MangaFormat.Archive).Build()).Build();
        chapter.Files.First().ContentFingerprint = "print";
        var library = await _context.Library.SingleAsync(l => l.Name == "Books");
        library.Series = [new SeriesBuilder("Series").WithVolume(new VolumeBuilder("1").WithChapter(chapter).Build()).Build()];
        await _context.SaveChangesAsync();

        await upkeep.RemoveLongGoneAsync();
        _clock.Now = _clock.Now.AddDays(60);
        Assert.Equal(0, await upkeep.RemoveLongGoneAsync());
        Assert.NotNull(await Record());
    }
}
