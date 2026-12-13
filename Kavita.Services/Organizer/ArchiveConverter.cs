using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Linq;
using System.Security.Cryptography;
using Kavita.Models.Entities.Enums;
using SharpCompress.Archives;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: repacks a comic archive that cannot hold metadata (CBR/RAR, CB7/7z, CBT/tar) into a CBZ, losslessly:
/// every file's bytes are copied unchanged (images stored, not recompressed), each one is checked against the CRC32
/// the source archive recorded for it, and the new CBZ is read back and compared file by file (SHA-256) before it is
/// used. Nothing is changed when any check fails.
/// </summary>
/// <remarks>
/// RAR can only be written with RARLAB's own (paid) tools, so a CBR cannot get details written into it; the same
/// pages in a zip can. Readers sort pages by name, so the order of entries does not matter.
/// </remarks>
public static class ArchiveConverter
{
    public sealed record Result(bool Success, string? Error, int Files);

    /// <summary>
    /// True for an archive Kavita reads that is not a zip: a CBR, CB7 or CBT (or .rar, .7z, .tar) to be repacked as CBZ
    /// </summary>
    public static bool NeedsConversion(string path) =>
        Parser.ParseFormat(path) == MangaFormat.Archive && File.Exists(path) && !FileFingerprint.IsZip(path);

    public static Result ToCbz(string source, string target)
    {
        var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        string? error = null;
        try
        {
            using (var archive = ArchiveFactory.OpenArchive(source))
            using (var zip = ZipFile.Open(target, ZipArchiveMode.Create))
            {
                foreach (var file in Files(archive))
                {
                    if (file.Encrypted)
                    {
                        error = "The archive is password-protected";
                        break;
                    }
                    if (originals.ContainsKey(file.Name))
                    {
                        error = $"The archive has two files called {file.Name}";
                        break;
                    }

                    // The source's own record of the file, where it keeps one (RAR and 7z do; tar does not)
                    if (file.Crc != 0 && Crc32.HashToUInt32(file.Bytes) != (uint)file.Crc)
                    {
                        error = $"{file.Name} does not match the checksum stored in the archive; it may be damaged";
                        break;
                    }

                    var level = Parser.IsImage(file.Name) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    var zipEntry = zip.CreateEntry(file.Name, level);
                    if (file.Modified is { } modified && modified.Year is >= 1980 and < 2108)
                    {
                        zipEntry.LastWriteTime = modified;
                    }
                    using (var output = zipEntry.Open())
                    {
                        output.Write(file.Bytes);
                    }

                    originals[file.Name] = SHA256.HashData(file.Bytes);
                }
            }

            if (error != null) return Fail(target, error);
            if (originals.Count == 0) return Fail(target, "The archive has no files in it");

            // Read the new CBZ back: the same files, byte for byte, and nothing else
            using (var check = ZipFile.OpenRead(target))
            {
                var seen = 0;
                foreach (var zipEntry in check.Entries.Where(e => !string.IsNullOrEmpty(e.Name)))
                {
                    if (!originals.TryGetValue(zipEntry.FullName, out var expected))
                    {
                        return Fail(target, $"The new CBZ has a file the original did not: {zipEntry.FullName}");
                    }
                    using var stream = zipEntry.Open();
                    if (!SHA256.HashData(stream).AsSpan().SequenceEqual(expected))
                    {
                        return Fail(target, $"{zipEntry.FullName} came out different in the new CBZ");
                    }
                    seen++;
                }
                if (seen != originals.Count) return Fail(target, "The new CBZ is missing files");
            }

            return new Result(true, null, originals.Count);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Unreadable, unsupported or damaged archives (the archive library has its own exception types)
            return Fail(target, $"Could not read the archive; it may be empty or damaged ({ex.Message})");
        }
    }

    private sealed record ArchiveFile(string Name, byte[] Bytes, long Crc, DateTime? Modified, bool Encrypted);

    /// <summary>
    /// Every file in the archive. Solid archives and 7z must be read front to back in one pass; others entry by entry.
    /// </summary>
    private static IEnumerable<ArchiveFile> Files(IArchive archive)
    {
        if (archive.IsSolid || archive.Type == SharpCompress.Common.ArchiveType.SevenZip)
        {
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
            {
                var entry = reader.Entry;
                if (entry.IsDirectory || string.IsNullOrEmpty(entry.Key)) continue;
                if (entry.IsEncrypted)
                {
                    yield return new ArchiveFile(Name(entry.Key), [], 0, null, true);
                    yield break;
                }
                using var stream = reader.OpenEntryStream();
                yield return new ArchiveFile(Name(entry.Key), Read(stream), entry.Crc, entry.LastModifiedTime, false);
            }
            yield break;
        }

        foreach (var entry in archive.Entries)
        {
            if (entry.IsDirectory || string.IsNullOrEmpty(entry.Key)) continue;
            if (entry.IsEncrypted)
            {
                yield return new ArchiveFile(Name(entry.Key), [], 0, null, true);
                yield break;
            }
            using var stream = entry.OpenEntryStream();
            yield return new ArchiveFile(Name(entry.Key), Read(stream), entry.Crc, entry.LastModifiedTime, false);
        }
    }

    private static string Name(string key) => key.Replace('\\', '/').TrimStart('/');

    private static byte[] Read(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Result Fail(string target, string error)
    {
        try
        {
            if (File.Exists(target)) File.Delete(target);
        }
        catch (IOException)
        {
            // Left behind; organizer temp files are hidden and skipped by Import
        }

        return new Result(false, error, 0);
    }
}
