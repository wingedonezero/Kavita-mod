using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kavita.Models.Organizer;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: lays a provider's details over a book's current ones, field by field, the way the editor's match does
/// </summary>
/// <remarks>
/// Fill gaps keeps every field the book has and fills only empty ones; Replace takes every field the provider has.
/// Either way, lists (genres, tags, people, links) keep what they have and gain what is new, and ids at other sources
/// are kept and added to. "Time-Travel" and "time travel" count as the same value.
/// </remarks>
public static class RecordMerge
{
    public sealed record Change(string Field, string Now, string Incoming);

    public static (BookMetadata Merged, IList<Change> Changes) Merge(BookMetadata current, BookMetadata incoming, bool replace)
    {
        var now = JsonSerializer.SerializeToNode(current, BookRecordJson.Options)!.AsObject();
        var add = JsonSerializer.SerializeToNode(incoming, BookRecordJson.Options)!.AsObject();
        var changes = new List<Change>();

        foreach (var (field, value) in add.ToList())
        {
            if (IsEmpty(value)) continue;
            var have = now[field];
            JsonNode? merged;

            if (value is JsonArray list)
            {
                merged = IsEmpty(have) ? list.DeepClone() : MergeLists(have!.AsArray(), list);
            }
            else if (value is JsonObject ids)
            {
                var result = IsEmpty(have) ? new JsonObject() : have!.AsObject().DeepClone().AsObject();
                foreach (var (key, id) in ids)
                {
                    if (replace || !result.ContainsKey(key)) result[key] = id?.DeepClone();
                }
                merged = result;
            }
            else
            {
                if (!replace && !IsEmpty(have)) continue;
                merged = value.DeepClone();
            }

            if (JsonNode.DeepEquals(merged, have)) continue;
            changes.Add(new Change(field, Show(have), Show(merged)));
            now[field] = merged;
        }

        return (now.Deserialize<BookMetadata>(BookRecordJson.Options)!, changes);
    }

    private static JsonArray MergeLists(JsonArray have, JsonArray add)
    {
        var result = have.DeepClone().AsArray();
        var seen = new HashSet<string>(have.Select(v => WordKey(v?.ToString())));
        foreach (var item in add)
        {
            if (seen.Add(WordKey(item?.ToString()))) result.Add(item?.DeepClone());
        }

        return result;
    }

    /// <summary>Letters and digits only, lower case, accents removed: "Time-Travel" and "time travel" are one</summary>
    public static string WordKey(string? value)
    {
        if (value == null) return string.Empty;
        var builder = new StringBuilder();
        foreach (var ch in value.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) builder.Append(char.ToLowerInvariant(ch));
        }

        return builder.ToString();
    }

    private static bool IsEmpty(JsonNode? node) => node switch
    {
        null => true,
        JsonArray a => a.Count == 0,
        JsonObject o => o.Count == 0,
        JsonValue v when v.TryGetValue<string>(out var s) => string.IsNullOrWhiteSpace(s),
        _ => false,
    };

    private static string Show(JsonNode? node) => node switch
    {
        null => string.Empty,
        JsonArray a => string.Join(", ", a.Select(v => v?.ToString())),
        JsonObject o => string.Join(", ", o.Select(p => $"{p.Key}: {p.Value}")),
        _ => node.ToString(),
    };
}
