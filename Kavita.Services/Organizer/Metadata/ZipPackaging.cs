using System;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Linq;
using System.Text;

namespace Kavita.Services.Organizer.Metadata;

/// <summary>
/// Kavita-mod: zip-level checks and fixes for book files. Content is never changed: repacking copies every
/// entry's data unchanged (its CRC32 stays the same), only the order and the mimetype entry's storage change.
/// </summary>
public static class ZipPackaging
{
    public const string EpubMimetype = "application/epub+zip";

    /// <summary>
    /// The EPUB container rule: the first entry is "mimetype", stored uncompressed, with no extra field, holding
    /// exactly application/epub+zip. Read from the first local file header.
    /// </summary>
    public static bool HasCorrectEpubPackaging(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var header = new byte[30];
        if (stream.Read(header, 0, 30) < 30) return false;
        if (BitConverter.ToUInt32(header, 0) != 0x04034b50) return false;

        var method = BitConverter.ToUInt16(header, 8);
        var compressedSize = BitConverter.ToUInt32(header, 18);
        var nameLength = BitConverter.ToUInt16(header, 26);
        var extraLength = BitConverter.ToUInt16(header, 28);
        if (method != 0 || extraLength != 0 || nameLength != 8) return false;

        var name = new byte[8];
        if (stream.Read(name, 0, 8) < 8 || Encoding.ASCII.GetString(name) != "mimetype") return false;
        if (compressedSize != EpubMimetype.Length) return false;

        var content = new byte[EpubMimetype.Length];

        return stream.Read(content, 0, content.Length) == content.Length &&
               Encoding.ASCII.GetString(content) == EpubMimetype;
    }

    /// <summary>
    /// Writes a new EPUB to <paramref name="targetPath"/> with the mimetype entry first and stored, then every other
    /// entry in its original order with its data unchanged. One entry can be swapped for new bytes.
    /// </summary>
    public static void RepackEpub(string sourcePath, string targetPath, string? replaceEntry, byte[]? replacement)
    {
        using var source = ZipFile.OpenRead(sourcePath);
        using var target = ZipFile.Open(targetPath, ZipArchiveMode.Create);

        var mimetype = target.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var stream = mimetype.Open())
        {
            stream.Write(Encoding.ASCII.GetBytes(EpubMimetype));
        }

        foreach (var entry in source.Entries.Where(e => e.FullName != "mimetype"))
        {
            var isStored = entry.CompressedLength == entry.Length;
            var copy = target.CreateEntry(entry.FullName, isStored ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            copy.LastWriteTime = entry.LastWriteTime;
            copy.ExternalAttributes = entry.ExternalAttributes;
            if (entry.FullName.EndsWith('/')) continue;

            using var output = copy.Open();
            if (replaceEntry != null && entry.FullName.Equals(replaceEntry, StringComparison.Ordinal))
            {
                output.Write(replacement);
                continue;
            }

            using var input = entry.Open();
            input.CopyTo(output);
        }
    }

    /// <summary>
    /// Replaces (or adds) one entry in place. On .NET 10 the other entries' stored bytes are left as they are.
    /// </summary>
    public static void ReplaceEntry(string zipPath, string entryName, byte[] content)
    {
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Update);
        var entry = archive.GetEntry(entryName) ?? archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.SetLength(0);
        stream.Write(content);
    }

    /// <summary>
    /// Reads every entry to the end and checks its data against the CRC32 stored for it
    /// </summary>
    /// <returns>Null when every entry is sound, otherwise what is wrong</returns>
    public static string? VerifyAllEntries(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var buffer = new byte[81920];
        foreach (var entry in archive.Entries.Where(e => !e.FullName.EndsWith('/')))
        {
            var crc = new Crc32();
            long length = 0;
            using (var stream = entry.Open())
            {
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    crc.Append(buffer.AsSpan(0, read));
                    length += read;
                }
            }

            if (crc.GetCurrentHashAsUInt32() != entry.Crc32 || length != entry.Length)
            {
                return $"Entry '{entry.FullName}' does not match its stored CRC32 or size";
            }
        }

        return null;
    }

    public static byte[]? ReadEntry(string zipPath, string entryName)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.GetEntry(entryName);
        if (entry == null) return null;

        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);

        return memory.ToArray();
    }
}
