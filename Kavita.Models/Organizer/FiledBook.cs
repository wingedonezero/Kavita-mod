using System.Collections.Generic;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;

namespace Kavita.Models.Organizer;

/// <summary>
/// Kavita-mod: a book in a library with its record, and where Kavita has it
/// </summary>
public sealed record FiledBook(BookRecord Record, int FileId, int SeriesId, string SeriesName, string LibraryName, LibraryType LibraryType,
    IList<string> LibraryFolders);
