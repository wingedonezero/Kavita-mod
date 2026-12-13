using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Kavita.API.Services.Organizer;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Metadata;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: writes metadata into EPUB and CBZ files in a safe order: fingerprint the content, write to a
/// temporary copy beside the original, check the copy (content fingerprint unchanged, every entry matches its
/// CRC32, packaging correct, metadata entry holds what was written), then swap it in. The original is untouched
/// if any step fails. EPUB packaging is put right while writing.
/// </summary>
public class BookMetadataWriter(ILogger<BookMetadataWriter> logger) : IBookMetadataWriter
{
    /// <summary>
    /// Temporary files start with this, so a leftover from a crash can be recognised and cleaned up
    /// </summary>
    public const string TempPrefix = ".kavitamod-";
    public const string FormatEpub = "epub";
    public const string FormatCbz = "cbz";

    public BookMetadataWriteResult Write(string filePath, BookMetadata metadata, string? backupPath = null)
    {
        if (!File.Exists(filePath)) return Fail($"File not found: {filePath}");
        if (!FileFingerprint.IsZip(filePath)) return Fail("Only EPUB and CBZ files can hold metadata");

        var before = FileFingerprint.Compute(filePath);
        if (before.ContentFingerprint == null) return Fail(before.Error ?? "Could not fingerprint the file");

        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        var temp = Path.Combine(directory, $"{TempPrefix}{Guid.NewGuid():N}.tmp");

        try
        {
            var format = DetectFormat(filePath);
            if (format == null) return Fail("The file is a zip but neither an EPUB nor a CBZ");

            var (entryName, newBytes, packagingFixed) = format == FormatEpub
                ? WriteEpub(filePath, temp, metadata)
                : WriteCbz(filePath, temp, metadata);

            var problem = Verify(temp, format, before.ContentFingerprint, entryName, newBytes);
            if (problem != null)
            {
                DeleteQuietly(temp);
                logger.LogError("[BookMetadataWriter] Check failed for {FilePath}, original left untouched: {Problem}", filePath, problem);
                return Fail(problem, format);
            }

            var after = FileFingerprint.Compute(temp);
            Swap(temp, filePath, backupPath);

            logger.LogInformation("[BookMetadataWriter] Wrote metadata to {FilePath}: CRC32 {Before} -> {After}{Packaging}",
                filePath, before.FileCrc32, after.FileCrc32, packagingFixed ? ", packaging fixed" : string.Empty);

            return new BookMetadataWriteResult
            {
                Success = true,
                Format = format,
                PackagingFixed = packagingFixed,
                ContentFingerprint = after.ContentFingerprint,
                FileCrc32Before = before.FileCrc32,
                FileCrc32After = after.FileCrc32,
                FileSha256After = after.FileSha256,
                BackupPath = backupPath,
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
                                       or NotSupportedException or ArgumentException or UnauthorizedAccessException
                                       or System.Xml.XmlException)
        {
            DeleteQuietly(temp);
            logger.LogError(ex, "[BookMetadataWriter] Could not write metadata to {FilePath}, original left untouched", filePath);
            return Fail(ex.Message);
        }
    }

    private static BookMetadataWriteResult Fail(string error, string? format = null) =>
        new() { Success = false, Error = error, Format = format };

    private static string? DetectFormat(string filePath)
    {
        using var archive = ZipFile.OpenRead(filePath);
        if (archive.GetEntry("META-INF/container.xml") != null) return FormatEpub;

        var extension = Path.GetExtension(filePath).ToLowerInvariant();

        return extension is ".cbz" or ".zip" ? FormatCbz : null;
    }

    private static string GetOpfPath(string filePath)
    {
        var container = ZipPackaging.ReadEntry(filePath, "META-INF/container.xml")
                        ?? throw new InvalidDataException("The EPUB has no META-INF/container.xml");
        var doc = XDocument.Load(new MemoryStream(container));
        var path = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;

        return string.IsNullOrWhiteSpace(path)
            ? throw new InvalidDataException("container.xml does not name a package document")
            : path.TrimStart('/');
    }

    private static (string EntryName, byte[] Bytes, bool PackagingFixed) WriteEpub(string filePath, string temp, BookMetadata metadata)
    {
        var opfPath = GetOpfPath(filePath);
        var opf = ZipPackaging.ReadEntry(filePath, opfPath) ?? throw new InvalidDataException($"The EPUB is missing {opfPath}");
        var newOpf = OpfMetadataEditor.Apply(opf, metadata, DateTime.UtcNow);

        if (!ZipPackaging.HasCorrectEpubPackaging(filePath))
        {
            ZipPackaging.RepackEpub(filePath, temp, opfPath, newOpf);
            return (opfPath, newOpf, true);
        }

        File.Copy(filePath, temp);
        ZipPackaging.ReplaceEntry(temp, opfPath, newOpf);

        return (opfPath, newOpf, false);
    }

    private static (string EntryName, byte[] Bytes, bool PackagingFixed) WriteCbz(string filePath, string temp, BookMetadata metadata)
    {
        string? entryName;
        using (var archive = ZipFile.OpenRead(filePath))
        {
            // Prefer a ComicInfo.xml at the top of the archive, as Kavita does
            entryName = archive.Entries
                .Where(e => e.Name.Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName.Count(ch => ch == '/'))
                .FirstOrDefault()?.FullName;
        }

        var existing = entryName != null ? ZipPackaging.ReadEntry(filePath, entryName) : null;
        var newBytes = ComicInfoEditor.Apply(existing, metadata);
        entryName ??= "ComicInfo.xml";

        File.Copy(filePath, temp);
        ZipPackaging.ReplaceEntry(temp, entryName, newBytes);

        return (entryName, newBytes, false);
    }

    /// <returns>Null when the written copy passes every check, otherwise what is wrong</returns>
    private static string? Verify(string temp, string format, string fingerprintBefore, string entryName, byte[] expected)
    {
        var problem = ZipPackaging.VerifyAllEntries(temp);
        if (problem != null) return problem;

        var after = FileFingerprint.Compute(temp);
        if (after.ContentFingerprint != fingerprintBefore)
        {
            return "The book's content fingerprint changed while writing metadata";
        }

        var written = ZipPackaging.ReadEntry(temp, entryName);
        if (written == null || !written.AsSpan().SequenceEqual(expected))
        {
            return $"The metadata entry {entryName} does not hold what was written";
        }

        if (format == FormatEpub && !ZipPackaging.HasCorrectEpubPackaging(temp))
        {
            return "The EPUB packaging is still not correct after writing";
        }

        return null;
    }

    private static void Swap(string temp, string filePath, string? backupPath)
    {
        if (string.IsNullOrEmpty(backupPath))
        {
            File.Move(temp, filePath, overwrite: true);
            return;
        }

        var backupDirectory = Path.GetDirectoryName(Path.GetFullPath(backupPath));
        if (!string.IsNullOrEmpty(backupDirectory)) Directory.CreateDirectory(backupDirectory);
        File.Replace(temp, filePath, backupPath);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover temp file is recognised by its prefix and cleaned up later
        }
    }
}
