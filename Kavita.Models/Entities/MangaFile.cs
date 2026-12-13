
using System;
using System.Collections.Generic;
using System.IO;
using Kavita.Common.Extensions;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.Interfaces;

namespace Kavita.Models.Entities;

/// <summary>
/// Represents a wrapper to the underlying file. This provides information around file, like number of pages, format, etc.
/// </summary>
public class MangaFile : IEntityDate
{
    public int Id { get; set; }
    /// <summary>
    /// The filename without extension
    /// </summary>
    public string FileName { get; set; }
    /// <summary>
    /// Absolute path to the archive file
    /// </summary>
    public required string FilePath { get; set => field = value.NormalizePath(); }
    /// <summary>
    /// A hash of the document using Koreader's unique hashing algorithm
    /// </summary>
    public string? KoreaderHash { get; set; }
    /// <summary>
    /// Number of pages for the given file
    /// </summary>
    public int Pages { get; set; }
    public MangaFormat Format { get; set; }
    /// <summary>
    /// How many bytes make up this file
    /// </summary>
    public long Bytes { get; set; }
    /// <summary>
    /// File extension
    /// </summary>
    public string? Extension { get; set; }
    /// <inheritdoc cref="IEntityDate.Created"/>
    public DateTime Created { get; set; }
    /// <inheritdoc cref="IEntityDate.LastModified"/>
    /// <remarks>DataContext sets this to the save time. For the file's own write time see <see cref="FileLastWriteTimeUtc"/></remarks>
    public DateTime LastModified { get; set; }

    public DateTime CreatedUtc { get; set; }
    public DateTime LastModifiedUtc { get; set; }
    /// <summary>
    /// The file's own write time when it was last read. Null until the first scan after this column was added
    /// </summary>
    /// <remarks>
    /// Not <see cref="LastModifiedUtc"/>: DataContext overwrites that with the save time.
    /// Added in v0.9.2. Once every install has scanned since then, the null fallback in the scanner can be removed
    /// </remarks>
    public DateTime? FileLastWriteTimeUtc { get; set; }

    /// <summary>
    /// Last time file analysis ran on this file
    /// </summary>
    public DateTime LastFileAnalysis { get; set; }
    public DateTime LastFileAnalysisUtc { get; set; }
    /// <summary>
    /// The file's write time when its words were last counted. Null until the first analysis after v0.9.2
    /// </summary>
    public DateTime? AnalyzedFileWriteTimeUtc { get; set; }

    #region Kavita-mod: file checksums

    /// <summary>
    /// Fingerprint of the book's content that ignores its metadata. For zip-based books (EPUB, CBZ) it is built
    /// from each entry's CRC32 and size, leaving out the metadata entries, so writing metadata does not change it.
    /// Other formats use a hash of the whole file. Prefixed with the method, e.g. "z1:" or "f1:".
    /// </summary>
    public string? ContentFingerprint { get; set; }
    /// <summary>
    /// CRC32 of the whole file as 8 uppercase hex characters. This is the checksum used in file names.
    /// </summary>
    public string? FileCrc32 { get; set; }
    /// <summary>
    /// SHA-256 of the whole file as lowercase hex, for integrity checks
    /// </summary>
    public string? FileSha256 { get; set; }
    /// <summary>
    /// When the checksums above were last worked out (UTC)
    /// </summary>
    public DateTime? ChecksumsUpdatedUtc { get; set; }
    /// <summary>
    /// Every distinct set of checksums this file has had
    /// </summary>
    public ICollection<MangaFileChecksum> ChecksumHistory { get; set; } = [];

    #endregion


    // Relationship Mapping
    public Chapter Chapter { get; set; } = null!;
    public int ChapterId { get; set; }


    public void UpdateLastFileAnalysis()
    {
        LastFileAnalysis = DateTime.Now;
        LastFileAnalysisUtc = DateTime.UtcNow;
    }
}
