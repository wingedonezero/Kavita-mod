using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: the checksums worked out for one file
/// </summary>
/// <param name="FileCrc32">CRC32 of the whole file, 8 uppercase hex characters</param>
/// <param name="FileSha256">SHA-256 of the whole file, lowercase hex</param>
/// <param name="ContentFingerprint">Fingerprint of the content without its metadata, or null if it could not be worked out</param>
/// <param name="Bytes">Size of the file</param>
/// <param name="Error">Why the content fingerprint is missing, if it is</param>
public sealed record FileChecksums(string FileCrc32, string FileSha256, string? ContentFingerprint, long Bytes, string? Error);

/// <summary>
/// Kavita-mod: works out file checksums and content fingerprints. Reads only; never changes a file.
/// </summary>
/// <remarks>
/// Content fingerprint methods, recorded as a prefix so they can change later without confusion:
/// <list type="bullet">
/// <item>z1: a zip-based book (EPUB, CBZ, or any file that is really a zip). SHA-256 over the sorted list of
/// (CRC32, size) of every entry, leaving out folders and the entries that hold metadata. CRC32 is of the
/// uncompressed data, so repacking or recompressing does not change it, and neither does editing metadata.</item>
/// <item>f1: anything else. The SHA-256 of the whole file, until a format-aware method exists.</item>
/// </list>
/// </remarks>
public static class FileFingerprint
{
    public const string ZipMethod = "z1";
    public const string WholeFileMethod = "f1";
    private const int BufferSize = 1024 * 1024;

    /// <summary>
    /// Entries that only hold metadata (or reader state) and are left out of a zip fingerprint, besides the OPF
    /// package documents listed in META-INF/container.xml and any ComicInfo.xml
    /// </summary>
    private static readonly HashSet<string> MetadataEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        "mimetype",
        "META-INF/calibre_bookmarks.txt",
    };

    public static FileChecksums Compute(string filePath)
    {
        var (crc, sha, bytes) = HashWholeFile(filePath);

        if (!IsZip(filePath))
        {
            return new FileChecksums(crc, sha, $"{WholeFileMethod}:{sha}", bytes, null);
        }

        try
        {
            return new FileChecksums(crc, sha, ComputeZipFingerprint(filePath), bytes, null);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or System.Xml.XmlException)
        {
            return new FileChecksums(crc, sha, null, bytes, $"Could not read the file as a zip: {ex.Message}");
        }
    }

    /// <summary>
    /// CRC32 and SHA-256 of the whole file, read once
    /// </summary>
    public static (string Crc32, string Sha256, long Bytes) HashWholeFile(string filePath)
    {
        var crc = new Crc32();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BufferSize];
        long total = 0;

        using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
        {
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                var span = buffer.AsSpan(0, read);
                crc.Append(span);
                sha.AppendData(span);
                total += read;
            }
        }

        var crcText = crc.GetCurrentHashAsUInt32().ToString("X8");
        var shaText = Convert.ToHexStringLower(sha.GetHashAndReset());

        return (crcText, shaText, total);
    }

    /// <summary>
    /// True when the file starts with a zip signature, whatever its extension says
    /// </summary>
    public static bool IsZip(string filePath)
    {
        Span<byte> header = stackalloc byte[4];
        using var stream = File.OpenRead(filePath);
        if (stream.Read(header) < 4) return false;

        return header[0] == 'P' && header[1] == 'K' &&
               ((header[2] == 3 && header[3] == 4) || (header[2] == 5 && header[3] == 6));
    }

    public static string ComputeZipFingerprint(string filePath)
    {
        using var archive = ZipFile.OpenRead(filePath);
        var excluded = GetPackageDocuments(archive);

        var lines = archive.Entries
            .Where(e => !IsFolder(e) && !IsMetadataEntry(e, excluded))
            .Select(e => $"{e.Crc32:x8}:{e.Length}")
            .OrderBy(l => l, StringComparer.Ordinal)
            .ToList();

        var text = new StringBuilder();
        text.Append("n=").Append(lines.Count).Append('\n');
        foreach (var line in lines)
        {
            text.Append(line).Append('\n');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));

        return $"{ZipMethod}:{Convert.ToHexStringLower(hash)}";
    }

    private static bool IsFolder(ZipArchiveEntry entry)
    {
        return entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
    }

    private static bool IsMetadataEntry(ZipArchiveEntry entry, HashSet<string> packageDocuments)
    {
        if (MetadataEntries.Contains(entry.FullName)) return true;
        if (packageDocuments.Contains(entry.FullName)) return true;

        return entry.Name.Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The OPF package documents an EPUB points to from META-INF/container.xml. Empty for other zips.
    /// </summary>
    private static HashSet<string> GetPackageDocuments(ZipArchive archive)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var container = archive.Entries.FirstOrDefault(e =>
            e.FullName.Equals("META-INF/container.xml", StringComparison.OrdinalIgnoreCase));
        if (container == null) return result;

        using var stream = container.Open();
        var doc = XDocument.Load(stream);
        foreach (var rootFile in doc.Descendants().Where(e => e.Name.LocalName == "rootfile"))
        {
            var path = rootFile.Attribute("full-path")?.Value;
            if (!string.IsNullOrWhiteSpace(path))
            {
                result.Add(path.TrimStart('/'));
            }
        }

        return result;
    }
}
