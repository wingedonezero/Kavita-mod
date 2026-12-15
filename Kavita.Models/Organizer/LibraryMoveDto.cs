using System.Collections.Generic;

namespace Kavita.Models.Organizer;
#nullable enable

/// <summary>
/// Kavita-mod: what moving a series to another library would do
/// </summary>
public sealed record LibraryMoveDto
{
    /// <summary>Why it cannot be moved there, or null</summary>
    public string? Problem { get; init; }
    /// <summary>The series' folder after the move</summary>
    public string? NewFolder { get; init; }
    public int Books { get; init; }
    /// <summary>People who see the series now but have no access to the other library</summary>
    public IList<string> LoseAccess { get; init; } = [];
}
