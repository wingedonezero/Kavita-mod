using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services.Organizer;
using Kavita.Common.Extensions;
using Kavita.Models.Entities;
using Kavita.Models.Organizer;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer.Naming;

/// <inheritdoc cref="INamingService"/>
public class NamingService(ILogger<NamingService> logger, IUnitOfWork unitOfWork, IBookNamer bookNamer, IBookFileMover bookFileMover)
    : INamingService
{
    private const string SettingKey = "NamingPatterns";

    /// <summary>Each pattern: its name, how to read it, how to set it, what it must contain, and whether it names a folder</summary>
    private static readonly (string Name, Func<NamingPatterns, string> Get, Func<NamingPatterns, string, NamingPatterns> Set, string Needs, bool Folder)[] All =
    [
        ("seriesFolder", p => p.SeriesFolder, (p, v) => p with { SeriesFolder = v }, "Series", true),
        ("volume", p => p.Volume, (p, v) => p with { Volume = v }, "Volume", false),
        ("chapter", p => p.Chapter, (p, v) => p with { Chapter = v }, "Number", false),
        ("issue", p => p.Issue, (p, v) => p with { Issue = v }, "Number", false),
        ("seriesBook", p => p.SeriesBook, (p, v) => p with { SeriesBook = v }, "Title", false),
        ("singleFolder", p => p.SingleFolder, (p, v) => p with { SingleFolder = v }, "Title", true),
        ("single", p => p.Single, (p, v) => p with { Single = v }, "Title", false),
    ];

    private static readonly NamingInput Volume = new()
    {
        Kind = BookKind.Volume, Series = "Reincarnated as a Sword", Title = "The Cursed Island", Volume = "3", Year = "2020", StartYear = "2016",
        Publisher = "Seven Seas", Writer = "Yuu Tanaka", Format = "Digital", Language = "en", Crc32 = "5E6F7A8B", Extension = "epub",
    };
    private static readonly NamingInput Chapter = new()
    {
        Kind = BookKind.Chapter, Series = "Omniscient Reader", Number = "7", Year = "2020", StartYear = "2020", Publisher = "Webtoon",
        Writer = "Sing Shong", Format = "Digital", Language = "en", Crc32 = "5E6F7A8B", Extension = "cbz",
    };
    private static readonly NamingInput Issue = new()
    {
        Kind = BookKind.Issue, Series = "Batman", Title = "I Am Gotham", Number = "1", Year = "2016", StartYear = "2016", Publisher = "DC Comics",
        Writer = "Tom King", Format = "Digital", Language = "en", Crc32 = "5E6F7A8B", Extension = "cbz",
    };
    private static readonly NamingInput SeriesBook = new()
    {
        Kind = BookKind.SeriesBook, Series = "The Witcher", Title = "Blood of Elves", Volume = "1", Year = "2009", StartYear = "1994",
        Publisher = "Orbit", Writer = "Andrzej Sapkowski", Format = "Print", Language = "en", Crc32 = "5E6F7A8B", Extension = "epub",
    };
    private static readonly NamingInput Single = new()
    {
        Kind = BookKind.Single, Title = "Project Hail Mary", Year = "2021", Publisher = "Ballantine Books", Writer = "Andy Weir",
        Format = "Digital", Language = "en", Crc32 = "5E6F7A8B", Extension = "epub",
    };

    private static readonly Dictionary<string, NamingInput[]> Samples = new()
    {
        ["seriesFolder"] = [Volume, Volume with { Edition = "Deluxe Edition" }],
        ["volume"] = [Volume, Volume with { Title = null, Volume = "1.5" }, Volume with { Title = null, Volume = "1-2", Edition = "Deluxe Edition" }],
        ["chapter"] = [Chapter, Chapter with { Volume = "2", Title = "The Weakest Reader" }],
        ["issue"] = [Issue, Issue with { Title = null, Number = "50", Year = "2018" }],
        ["seriesBook"] = [SeriesBook],
        ["singleFolder"] = [Single],
        ["single"] = [Single],
    };

    public static async Task<NamingPatterns> LoadAsync(IUnitOfWork unitOfWork, CancellationToken ct = default)
    {
        var json = await unitOfWork.OrganizerRepository.GetSettingAsync(SettingKey, ct);
        var patterns = new NamingPatterns();
        if (string.IsNullOrEmpty(json)) return patterns;

        // Only patterns that were changed are kept, so the others follow the defaults
        var changed = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        return All.Where(p => changed.ContainsKey(p.Name)).Aggregate(patterns, (all, p) => p.Set(all, changed[p.Name]));
    }

    /// <summary>A book's details as the patterns use them</summary>
    public static NamingInput InputFor(BookMetadata m, BookKind kind, string? startYear, string? edition, string? crc32, string extension)
    {
        var date = m.ReleaseDate?.Trim();
        var format = m.ReleaseFormat?.Trim();
        return new NamingInput
        {
            Kind = kind,
            Series = m.Series,
            Title = m.Title,
            Volume = m.Volume,
            Number = m.Number,
            Year = string.IsNullOrEmpty(date) ? null : date[..Math.Min(4, date.Length)],
            StartYear = startYear,
            Publisher = m.Publisher,
            Writer = m.Writers?.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w)),
            Format = string.IsNullOrEmpty(format) ? null : char.ToUpperInvariant(format[0]) + format[1..],
            Language = m.Language,
            Edition = edition,
            Crc32 = crc32,
            Extension = extension,
        };
    }

    public async Task<NamingSettingsDto> GetAsync(CancellationToken ct = default)
    {
        var patterns = await LoadAsync(unitOfWork, ct);
        return new NamingSettingsDto { Patterns = patterns, Tokens = NamePattern.Tokens.ToList(), Check = Check(patterns) };
    }

    public NamingCheckDto Check(NamingPatterns patterns)
    {
        var problems = new Dictionary<string, IList<string>>();
        var examples = new Dictionary<string, IList<string>>();
        foreach (var pattern in All)
        {
            var text = pattern.Get(patterns) ?? string.Empty;
            var found = bookNamer.Validate(text).ToList();
            if (found.Count == 0)
            {
                // Without it, different books would get the same name
                if (!NamePattern.Parse(text).Uses(pattern.Needs)) found.Add($"It needs {{{pattern.Needs}}}, or different {(pattern.Folder ? "series or books" : "books")} would get the same name");
                if (!pattern.Folder && text.Contains('/')) found.Add("A file name cannot contain /; folders go in the folder pattern");
            }
            if (found.Count > 0)
            {
                problems[pattern.Name] = found;
                continue;
            }

            // Each on its own, so a problem in another pattern does not hide this one's examples
            var alone = pattern.Set(new NamingPatterns(), text);
            examples[pattern.Name] = Samples[pattern.Name].Select(s => bookNamer.Build(s, alone))
                .Select(n => pattern.Folder ? n.Folder : n.FileName).ToList();
        }

        return new NamingCheckDto { Problems = problems, Examples = examples };
    }

    public async Task<NamingSettingsDto> SaveAsync(NamingPatterns patterns, CancellationToken ct = default)
    {
        var trimmed = All.Aggregate(patterns, (all, p) => p.Set(all, (p.Get(all) ?? string.Empty).Trim()));
        var problems = Check(trimmed).Problems;
        if (problems.Count > 0) throw new ArgumentException(string.Join("; ", problems.Values.SelectMany(p => p)));

        var defaults = new NamingPatterns();
        var changed = All.Where(p => p.Get(trimmed) != p.Get(defaults)).ToDictionary(p => p.Name, p => p.Get(trimmed));
        await unitOfWork.OrganizerRepository.SetSettingAsync(SettingKey, changed.Count == 0 ? null : JsonSerializer.Serialize(changed), ct);
        await unitOfWork.CommitAsync(ct);
        logger.LogInformation("[Naming] Patterns saved, {Count} changed from the defaults", changed.Count);

        return await GetAsync(ct);
    }

    public async Task<IList<SeriesRenameDto>> PreviewRenamesAsync(CancellationToken ct = default)
    {
        var patterns = await LoadAsync(unitOfWork, ct);
        var books = await unitOfWork.OrganizerRepository.GetFiledBooksAsync(null, ct);
        return books.GroupBy(b => b.SeriesId).Select(s => Plan(s.ToList(), patterns))
            .Where(p => p.NewFolder != null || p.Files.Count > 0 || p.Problems.Count > 0)
            .OrderBy(p => p.LibraryName, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.SeriesName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<SeriesRenameResultDto> RenameSeriesAsync(int seriesId, CancellationToken ct = default)
    {
        var books = await unitOfWork.OrganizerRepository.GetFiledBooksAsync(seriesId, ct);
        if (books.Count == 0) return new SeriesRenameResultDto(0, ["The series has no books filed through Import"]);

        var plan = Plan(books, await LoadAsync(unitOfWork, ct));
        var problems = plan.Problems.ToList();
        var renamed = 0;
        foreach (var file in plan.Files)
        {
            var moved = await bookFileMover.MoveFileAsync(file.FileId, plan.Folder + "/" + file.NewName, ct);
            if (moved.Success) renamed++;
            else problems.Add($"{file.Name}: {moved.Error}");
        }
        if (plan.NewFolder != null)
        {
            var moved = await bookFileMover.MoveSeriesFolderAsync(seriesId, plan.NewFolder, ct);
            if (moved.Success) renamed++;
            else problems.Add($"{plan.Folder}: {moved.Error}");
        }

        return new SeriesRenameResultDto(renamed, problems);
    }

    /// <summary>What the patterns would name a series' files and folder</summary>
    private SeriesRenameDto Plan(IList<FiledBook> books, NamingPatterns patterns)
    {
        var problems = new List<string>();
        var files = new List<FileRenameDto>();
        var details = new List<(FiledBook Book, BookMetadata Details, BookKind Kind)>();
        foreach (var book in books.OrderBy(b => b.Record.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(book.Record.FilePath);
            try
            {
                var m = JsonSerializer.Deserialize<BookMetadata>(book.Record.DetailsJson, BookRecordJson.Options) ?? new BookMetadata();
                var kind = book.Record.Kind is { } k ? (BookKind) k : ImportService.DefaultKind(book.LibraryType, m);
                details.Add((book, m, kind));
                var wanted = bookNamer.Build(InputFor(m, kind, book.Record.StartYear, book.Record.Edition, book.Record.FileCrc32, Path.GetExtension(name)), patterns).FileName;
                if (wanted != name) files.Add(new FileRenameDto(book.FileId, name, wanted));
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException)
            {
                problems.Add($"{name}: {ex.Message}");
            }
        }

        // Two books given one name: neither is touched
        foreach (var clash in files.GroupBy(f => f.NewName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
        {
            problems.Add($"{string.Join(" and ", clash.Select(f => f.Name))} would both be called {clash.Key}");
            files.RemoveAll(f => clash.Contains(f));
        }

        var folders = books.Select(b => Relative(Path.GetDirectoryName(b.Record.FilePath)!, b.LibraryFolders)).Distinct().ToList();
        var folder = folders.Count == 1 ? folders[0] : null;
        var newFolder = folder is null or "" ? null : FolderFor(details, patterns);
        if (folder == null) problems.Add("Its books are in more than one folder, so the folder keeps its name");
        if (folder is null or "") files.Clear();

        return new SeriesRenameDto
        {
            SeriesId = books[0].SeriesId, SeriesName = books[0].SeriesName, LibraryName = books[0].LibraryName, Folder = folder ?? string.Empty,
            NewFolder = newFolder == folder ? null : newFolder, Files = files, Problems = problems,
        };
    }

    /// <summary>The folder the books agree on, as when they are filed; null when they do not agree</summary>
    private string? FolderFor(List<(FiledBook Book, BookMetadata Details, BookKind Kind)> books, NamingPatterns patterns)
    {
        if (books.Count == 0) return null;
        // Books without a start year do not count, as everywhere
        var years = books.Select(b => b.Book.Record.StartYear?.Trim()).Where(y => !string.IsNullOrEmpty(y)).Distinct().ToList();
        if (years.Count > 1) return null;
        if (books.Select(b => b.Kind == BookKind.Single).Distinct().Count() > 1) return null;
        if (books.DistinctBy(b => b.Kind == BookKind.Single ? b.Details.Title?.ToNormalized() : b.Details.Series?.ToNormalized()).Count() > 1) return null;

        var (newest, m, kind) = books.OrderByDescending(b => b.Book.Record.UpdatedUtc).First();
        if (books.Any(b => (b.Book.Record.Edition ?? string.Empty) != (newest.Record.Edition ?? string.Empty))) return null;
        try
        {
            return bookNamer.Build(InputFor(m, kind, years.FirstOrDefault(), newest.Record.Edition, null, "x"), patterns).Folder;
        }
        catch (ArgumentException)
        {
            return null; // already listed with its file
        }
    }

    /// <summary>A folder inside the library's; "" for the library folder itself</summary>
    private static string? Relative(string folder, IList<string> libraryFolders)
    {
        var path = Parser.NormalizePath(folder).TrimEnd('/');
        var root = libraryFolders.Select(f => Parser.NormalizePath(Path.GetFullPath(f)).TrimEnd('/')).FirstOrDefault(r => path == r || path.StartsWith(r + "/", StringComparison.Ordinal));
        return root == null ? null : path[root.Length..].TrimStart('/');
    }
}
