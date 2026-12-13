namespace Kavita.Models.Entities.Enums;

public enum MediaErrorProducer
{
    BookService = 0,
    ArchiveService = 1,
    Scanner = 2,
    /// <summary>
    /// Kavita-mod: file checksums and the organizer
    /// </summary>
    Organizer = 3,
}
