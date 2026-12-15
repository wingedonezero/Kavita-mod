using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Organizer;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Naming;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <inheritdoc cref="IManagedLibraries"/>
public class ManagedLibraries(ILogger<ManagedLibraries> logger, IUnitOfWork unitOfWork, IMediaErrorService mediaErrors) : IManagedLibraries
{
    public const string DeleteListKey = "DeleteList";
    /// <summary>Folder in Import that files found in libraries are moved to</summary>
    public const string FromLibraries = "From libraries";

    /// <summary>A file changed this recently may still be copying, so it is left for the next scan</summary>
    private static readonly TimeSpan Settling = TimeSpan.FromMinutes(2);

    /// <summary>What operating systems leave behind; never of use in a library</summary>
    private static readonly HashSet<string> Junk = new([".DS_Store", "Thumbs.db", "ehthumbs.db", "desktop.ini"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Folders that belong to the drive or the NAS, which are not looked into</summary>
    private static readonly HashSet<string> SystemFolders = new(["lost+found", "System Volume Information"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Anything that may be a book: always moved to Import, and not allowed in the delete list</summary>
    private static readonly HashSet<string> BookExtensions = new(
    [
        ".cbz", ".cbr", ".cb7", ".cbt", ".cba", ".zip", ".rar", ".7z", ".7zip", ".tar", ".gz", ".epub", ".kepub", ".pdf",
        ".mobi", ".azw", ".azw3", ".azw4", ".kfx", ".prc", ".pdb", ".fb2", ".djvu", ".djv", ".lit", ".lrf", ".doc", ".docx",
        ".odt", ".rtf", ".htmlz", ".m4b", ".m4a", ".mp3", ".flac", ".ogg", ".opus",
    ], StringComparer.OrdinalIgnoreCase);

    public async Task<ManagedScan?> TidyAsync(Library library, CancellationToken ct = default)
    {
        var books = await BooksFolderAsync(ct);
        if (books == null || !IsManaged(library, books)) return null;

        // One file operation at a time: a book being filed is in its library a moment before its record is saved
        await OrganizerLock.Gate.WaitAsync(ct);
        try
        {
            var known = (await unitOfWork.OrganizerRepository.GetBookRecordPathsAsync(ct)).ToHashSet(StringComparer.Ordinal);
            var run = new Run(library.Name, known, (await DeleteListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase),
                Path.Join(books, ImportService.ImportFolderName, FromLibraries, NameCleaner.CleanComponent(library.Name)));

            var roots = library.Folders.Select(f => Path.GetFullPath(f.Path)).ToList();
            foreach (var root in roots.Where(Directory.Exists))
            {
                run.Root = root;
                Look(root, run);
            }

            // The folder watcher sees these changes and may queue one more scan, which finds nothing to do. (It cannot be
            // paused from here: it needs the scanner, which needs this.)
            foreach (var work in run.Work) await DoAsync(work, run, ct);

            if (run.Waiting > 0) logger.LogInformation("[ManagedLibraries] {Count} files in {Library} changed just now and wait for the next scan", run.Waiting, library.Name);

            return new ManagedScan(known, run.Waiting, run.MovedOut && roots.TrueForAll(Directory.Exists));
        }
        finally
        {
            OrganizerLock.Gate.Release();
        }
    }

    private sealed record Work(string Root, string Path, string Action, string Reason);

    private sealed class Run(string libraryName, HashSet<string> known, HashSet<string> deleteList, string destination)
    {
        public string LibraryName => libraryName;
        public HashSet<string> Known => known;
        public HashSet<string> DeleteList => deleteList;
        public string Destination => destination;
        public string Root { get; set; } = string.Empty;
        public List<Work> Work { get; } = [];
        public int Waiting { get; set; }
        public bool MovedOut { get; set; }
    }

    /// <summary>
    /// Lists what is out of place in a folder and everything under it, deepest first. Hidden files and folders, links
    /// and system folders are passed over.
    /// </summary>
    /// <returns>Whether the folder will be empty once the work is done</returns>
    private bool Look(string folder, Run run)
    {
        FileSystemInfo[] entries;
        try
        {
            entries = new DirectoryInfo(folder).GetFileSystemInfos();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "[ManagedLibraries] {Folder} could not be read", folder);
            return false;
        }

        var empty = true;
        foreach (var entry in entries)
        {
            if (entry.LinkTarget != null)
            {
                empty = false;
            }
            else if (entry is DirectoryInfo)
            {
                if (entry.Name[0] is '.' or '@' or '#' || SystemFolders.Contains(entry.Name) || !Look(entry.FullName, run)) empty = false;
                else run.Work.Add(new Work(run.Root, entry.FullName, "deleted", "empty-folder"));
            }
            else if (Judge((FileInfo) entry, run) is { } work)
            {
                run.Work.Add(work);
            }
            else
            {
                empty = false;
            }
        }

        // A folder just made may be about to be filled
        if (entries.Length > 0 || folder == run.Root || !JustChanged(new DirectoryInfo(folder))) return empty && folder != run.Root;
        run.Waiting++;
        return false;
    }

    /// <summary>What to do with a file, or null to leave it</summary>
    private static Work? Judge(FileInfo file, Run run)
    {
        if (run.Known.Contains(Parser.NormalizePath(file.FullName))) return null;

        var reason = Junk.Contains(file.Name) || file.Name.StartsWith("._", StringComparison.Ordinal) ? "junk"
            : file.Length == 0 && file.Name != ".kavitaignore" ? "empty-file"
            : file.Name.StartsWith('.') ? null
            : BookExtensions.Contains(file.Extension) ? "unknown-book"
            : run.DeleteList.Contains(file.Name) || run.DeleteList.Contains(file.Extension) ? "your-list"
            : "unknown-file";
        if (reason == null) return null;

        if (JustChanged(file))
        {
            run.Waiting++;
            return null;
        }

        return new Work(run.Root, file.FullName, reason.StartsWith("unknown", StringComparison.Ordinal) ? "moved" : "deleted", reason);
    }

    /// <summary>A time in the future (a wrong clock elsewhere) does not hold a file back for ever</summary>
    private static bool JustChanged(FileSystemInfo entry) => (DateTime.UtcNow - entry.LastWriteTimeUtc).Duration() < Settling;

    private async Task DoAsync(Work work, Run run, CancellationToken ct)
    {
        try
        {
            string? newPath = null;
            if (work.Reason == "empty-folder")
            {
                // Something may have kept it from emptying, e.g. a file that could not be moved
                if (Directory.EnumerateFileSystemEntries(work.Path).Any()) return;
                Directory.Delete(work.Path);
            }
            else if (work.Action == "deleted")
            {
                File.Delete(work.Path);
            }
            else
            {
                newPath = FreePath(Path.Join(run.Destination, Path.GetRelativePath(work.Root, work.Path)));
                Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
                WholeFileMove.Move(work.Path, newPath);
                run.MovedOut = true;
            }

            logger.LogInformation("[ManagedLibraries] {Action} {Path} ({Reason}) {NewPath}", work.Action, work.Path, work.Reason, newPath);
            unitOfWork.OrganizerRepository.AddLogEntry(new OrganizerLogEntry
            {
                AtUtc = DateTime.UtcNow, LibraryName = run.LibraryName, Action = work.Action, Reason = work.Reason,
                Path = Parser.NormalizePath(work.Path), NewPath = newPath == null ? null : Parser.NormalizePath(newPath),
            });
            await unitOfWork.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "[ManagedLibraries] Could not deal with {Path}", work.Path);
            await mediaErrors.ReportMediaIssueAsync(work.Path, MediaErrorProducer.Organizer,
                "This does not belong in the library folder, but could not be moved or removed", ex, ct);
        }
    }

    /// <summary>The path itself, or with " (2)", " (3)"… when something is already there</summary>
    private static string FreePath(string path)
    {
        var free = path;
        for (var n = 2; Path.Exists(free); n++)
        {
            free = Path.Join(Path.GetDirectoryName(path), $"{Path.GetFileNameWithoutExtension(path)} ({n}){Path.GetExtension(path)}");
        }

        return free;
    }

    private async Task<string?> BooksFolderAsync(CancellationToken ct)
    {
        var books = await unitOfWork.OrganizerRepository.GetSettingAsync(ImportService.BooksFolderKey, ct);
        return string.IsNullOrWhiteSpace(books) || !Directory.Exists(books) ? null : Path.GetFullPath(books).TrimEnd('/');
    }

    /// <summary>
    /// Every folder of the library is inside the Books folder and clear of Import. Image libraries hold loose pictures,
    /// which Import cannot file, so they are not managed.
    /// </summary>
    private static bool IsManaged(Library library, string books)
    {
        var import = Path.Join(books, ImportService.ImportFolderName);
        return library.Type != LibraryType.Image && library.Folders.Count > 0 && library.Folders.All(f =>
        {
            var folder = Path.GetFullPath(f.Path).TrimEnd('/');
            return folder.StartsWith(books + "/", StringComparison.Ordinal) &&
                   folder != import && !folder.StartsWith(import + "/", StringComparison.Ordinal);
        });
    }

    public async Task<NewLibraryFolderDto?> FolderForNewAsync(string? name, CancellationToken ct = default)
    {
        var books = await BooksFolderAsync(ct);
        if (books == null) return null;

        var folder = NameCleaner.CleanComponent(name ?? string.Empty);
        var path = Parser.NormalizePath(Path.Join(books, folder)).TrimEnd('/');
        if (folder.Length == 0) return new NewLibraryFolderDto(path, false, "Give the library a name");
        if (folder.Equals(ImportService.ImportFolderName, StringComparison.OrdinalIgnoreCase))
        {
            return new NewLibraryFolderDto(path, false, $"{folder} is the folder new books wait in; choose another name");
        }

        // Nor one that holds, or is inside, the folder of another library
        var other = (await unitOfWork.OrganizerRepository.GetLibrariesWithFoldersAsync(ct)).FirstOrDefault(l => l.Folders.Any(f =>
        {
            var used = Parser.NormalizePath(Path.GetFullPath(f.Path)).TrimEnd('/');
            return used == path || used.StartsWith(path + "/", StringComparison.Ordinal) ||
                   (used != Parser.NormalizePath(books) && path.StartsWith(used + "/", StringComparison.Ordinal));
        }));

        return new NewLibraryFolderDto(path, Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any(),
            other == null ? null : $"The library {other.Name} already uses {path}");
    }

    private async Task<IList<string>> DeleteListAsync(CancellationToken ct) =>
        (await unitOfWork.OrganizerRepository.GetSettingAsync(DeleteListKey, ct) ?? string.Empty)
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    public async Task<ManagedFoldersDto> GetAsync(CancellationToken ct = default)
    {
        var books = await BooksFolderAsync(ct);
        var libraries = await unitOfWork.OrganizerRepository.GetLibrariesWithFoldersAsync(ct);
        var managed = libraries.ToLookup(l => books != null && IsManaged(l, books), l => l.Name);

        return new ManagedFoldersDto
        {
            Managed = managed[true].ToList(),
            NotManaged = managed[false].ToList(),
            DeleteList = await DeleteListAsync(ct),
            Log = await unitOfWork.OrganizerRepository.GetLogAsync(200, ct),
        };
    }

    public async Task<ManagedFoldersDto> SetDeleteListAsync(IList<string> entries, CancellationToken ct = default)
    {
        var list = entries.Select(CleanEntry).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await unitOfWork.OrganizerRepository.SetSettingAsync(DeleteListKey, string.Join('\n', list), ct);
        await unitOfWork.CommitAsync(ct);

        return await GetAsync(ct);
    }

    /// <summary>"nfo", "*.nfo" and ".nfo" all mean the extension; anything with a name before the dot is one file name</summary>
    private static string? CleanEntry(string entry)
    {
        var text = entry.Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith("*.", StringComparison.Ordinal)) text = text[1..];
        if (!text.Contains('.')) text = "." + text;
        if (text == "." || text.IndexOfAny(['/', '\\', '*', '?', '\n']) >= 0)
        {
            throw new ArgumentException($"'{entry.Trim()}' is not a file name or an extension");
        }
        if (BookExtensions.Contains(Path.GetExtension(text)))
        {
            throw new ArgumentException($"'{entry.Trim()}' could be a book, so it cannot be deleted automatically");
        }

        return text;
    }
}
