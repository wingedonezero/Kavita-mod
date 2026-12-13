using System;

namespace Kavita.Models.Entities;

/// <summary>
/// Kavita-mod: details entered for a file waiting in the Import folder, kept until it is applied
/// </summary>
public class ImportDraft
{
    public int Id { get; set; }
    /// <summary>Path relative to the Import folder</summary>
    public required string RelativePath { get; set; }
    /// <summary>The file's content fingerprint when the draft was saved, to recognise it if it moves within Import</summary>
    public string? ContentFingerprint { get; set; }
    /// <summary>The draft itself, as JSON (ImportDraftDto)</summary>
    public required string DraftJson { get; set; }
    public DateTime UpdatedUtc { get; set; }
}
