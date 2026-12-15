using System.ComponentModel;

namespace Kavita.Models.Entities.Enums;

public enum LibraryType
{
    /// <summary>
    /// Uses Manga regex for filename parsing
    /// </summary>
    [Description("Manga")]
    Manga = 0,
    /// <summary>
    /// Uses Comic regex for filename parsing
    /// </summary>
    /// <remarks>This was the original implementation and is much more flexible</remarks>
    [Description("Comic (Flexible)")]
    Comic = 1,
    /// <summary>
    /// Uses Manga regex for filename parsing also uses epub metadata
    /// </summary>
    [Description("Book")]
    Book = 2,
    /// <summary>
    /// Uses a different type of grouping and parsing mechanism
    /// </summary>
    [Description("Image")]
    Image = 3,
    /// <summary>
    /// Allows Books to Scrobble with AniList for Kavita+
    /// </summary>
    [Description("Light Novel")]
    LightNovel = 4,
    /// <summary>
    /// Uses Comic regex for filename parsing, uses Comic Vine type of Parsing
    /// </summary>
    [Description("Comic")]
    ComicVine = 5,
    /// <summary>
    /// Kavita-mod: Korean comics. Handled like Manga. Numbered well away from Kavita's own types, which may grow
    /// </summary>
    [Description("Manhwa")]
    Manhwa = 100,
    /// <summary>
    /// Kavita-mod: Chinese comics. Handled like Manga
    /// </summary>
    [Description("Manhua")]
    Manhua = 101,
}
