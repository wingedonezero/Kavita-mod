using System;

namespace Kavita.Models.Entities;

/// <summary>
/// Kavita-mod: one thing the organizer did to a library folder by itself (a file moved to Import, junk removed)
/// </summary>
public class OrganizerLogEntry
{
    public int Id { get; set; }
    public DateTime AtUtc { get; set; }
    public required string LibraryName { get; set; }
    /// <summary>"moved" or "deleted"</summary>
    public required string Action { get; set; }
    /// <summary>Why: "unknown-book", "unknown-file", "junk", "empty-file", "your-list" or "empty-folder"</summary>
    public required string Reason { get; set; }
    public required string Path { get; set; }
    /// <summary>Where a moved file went</summary>
    public string? NewPath { get; set; }
}
