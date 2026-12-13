namespace Kavita.Models.Entities;

/// <summary>
/// Kavita-mod: one organizer setting, stored as text under a key
/// </summary>
public class OrganizerSetting
{
    public required string Key { get; set; }
    public string? Value { get; set; }
}
