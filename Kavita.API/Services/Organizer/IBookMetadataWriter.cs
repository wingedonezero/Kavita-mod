using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: writes metadata into book files that can hold it (EPUB, CBZ). The file is written to a temporary
/// copy, checked (content fingerprint unchanged, every entry readable, packaging correct) and only then swapped in.
/// If anything fails the original is left untouched.
/// </summary>
public interface IBookMetadataWriter
{
    /// <param name="filePath">The book to write to</param>
    /// <param name="metadata">Fields to set; null fields are left alone</param>
    /// <param name="backupPath">If given, the original file is moved here instead of being replaced</param>
    BookMetadataWriteResult Write(string filePath, BookMetadata metadata, string? backupPath = null);
}
