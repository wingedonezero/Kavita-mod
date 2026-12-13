using System;
using Kavita.Models.Entities;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod, for Kavita 0.9.2's scanner. An ordinary (not forced) scan no longer reads a file again while its size and
/// write time match what the database holds for it; such files are kept as they are. The organizer changes what Kavita
/// should read for a file without touching either: it moves or renames a file together with its record, and it saves
/// a book's details to the organizer's record alone when the format cannot hold them (PDF, CBR). The earlier scanner
/// parsed every file of a changed folder again, so those changes arrived by themselves.
/// </summary>
public static class ScanMarks
{
    /// <summary>
    /// Makes the next scan read this file again, as it does a file changed on disk: the stored write time is set to a
    /// value no file has. The scan puts the real one back. Nothing else reads this column.
    /// </summary>
    public static void ReadAgain(MangaFile file)
    {
        file.FileLastWriteTimeUtc = DateTime.UnixEpoch;
    }
}
