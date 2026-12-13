using System.Threading;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: one organizer file operation (move, rename, apply) at a time, across the whole server
/// </summary>
internal static class OrganizerLock
{
    public static readonly SemaphoreSlim Gate = new(1, 1);
}
