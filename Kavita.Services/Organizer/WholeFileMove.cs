using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: moves a file so that it only appears at its new place once it is whole. On one drive that is a rename;
/// to another drive it is copied under a hidden name, checked against the original, and then given its name.
/// </summary>
internal static class WholeFileMove
{
    public static void Move(string source, string target)
    {
        if (Path.Exists(target)) throw new IOException($"Something already exists at {target}");
        if (TryRename(source, target)) return;

        var partial = Path.Join(Path.GetDirectoryName(target), $".kavitamod-move-{Guid.NewGuid():N}");
        try
        {
            File.Copy(source, partial);
            if (FileFingerprint.HashWholeFile(partial).Sha256 != FileFingerprint.HashWholeFile(source).Sha256)
            {
                throw new IOException($"The copy of {source} does not match it; the original was left where it is");
            }
            File.Move(partial, target, overwrite: false);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }

        try
        {
            File.Delete(source);
        }
        catch
        {
            // Moved means it is in one place: an original that cannot be removed stays, and the copy goes
            File.Delete(target);
            throw;
        }
    }

    /// <summary>False when the two places are on different drives</summary>
    private static bool TryRename(string source, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase)) return false;
            File.Move(source, target, overwrite: false);
            return true;
        }

        return rename(source, target) == 0;
    }

    // Not File.Move, which copies to another drive under the final name, where a half-copied book could be seen
    [DllImport("libc")]
    private static extern int rename(string from, string to);
}
