using Kavita.Models.Metadata;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: the organizer's book records, kept in memory for the scanner. When Kavita scans a file the organizer
/// has a record of, the record's details are used instead of what the file says.
/// </summary>
public interface IBookRecordIndex
{
    /// <summary>The details for the book at this path, in Kavita's terms, or null when there is no record</summary>
    ComicInfo? Find(string filePath);

    /// <summary>Re-reads the records the next time one is looked up (after records are added or changed)</summary>
    void Invalidate();
}
