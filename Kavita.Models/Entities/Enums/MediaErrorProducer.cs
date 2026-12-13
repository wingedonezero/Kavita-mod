namespace Kavita.Models.Entities.Enums;

public enum MediaErrorProducer
{
    BookService = 0,
    ArchiveService = 1,
    Scanner = 2,
    Kepubify = 3,
    /// <summary>
    /// Kavita-mod: file checksums and the organizer. Was 3 on the v0.9.1.4 base; Kavita 0.9.2 gave 3 to Kepubify,
    /// so the fork's own value sits well away from upstream's range
    /// </summary>
    Organizer = 100,
}
