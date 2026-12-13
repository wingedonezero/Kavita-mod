using System;

namespace Kavita.Models.Entities;

/// <summary>
/// Kavita-mod: one entry in a file's checksum history. A new entry is recorded the first time a file is checksummed
/// and every time its checksums change afterwards, so every version the file has had can still be recognised.
/// </summary>
public class MangaFileChecksum
{
    public int Id { get; set; }
    /// <inheritdoc cref="MangaFile.ContentFingerprint"/>
    public string? ContentFingerprint { get; set; }
    /// <inheritdoc cref="MangaFile.FileCrc32"/>
    public required string FileCrc32 { get; set; }
    /// <inheritdoc cref="MangaFile.FileSha256"/>
    public required string FileSha256 { get; set; }
    /// <summary>
    /// Size of the file in bytes at the time
    /// </summary>
    public long Bytes { get; set; }
    /// <summary>
    /// When this set of checksums was recorded (UTC)
    /// </summary>
    public DateTime RecordedUtc { get; set; }
    /// <summary>
    /// Why it was recorded, e.g. "first-seen" or "changed"
    /// </summary>
    public required string Reason { get; set; }

    public MangaFile MangaFile { get; set; } = null!;
    public int MangaFileId { get; set; }
}
