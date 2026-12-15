using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Kavita.API.Database;
using Kavita.API.Services.Organizer;
using Kavita.Models.Metadata;
using Kavita.Models.Organizer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: the organizer's book records, held in memory by path for the scanner. Loaded on first use and again
/// after <see cref="Invalidate"/>.
/// </summary>
public class BookRecordIndex(IServiceScopeFactory scopeFactory, ILogger<BookRecordIndex> logger) : IBookRecordIndex
{
    private readonly System.Threading.Lock _lock = new();
    private Dictionary<string, BookMetadata>? _byPath;

    public ComicInfo? Find(string filePath)
    {
        var index = Load();
        return index.TryGetValue(Parser.NormalizePath(filePath), out var details) ? ToComicInfo(details) : null;
    }

    public void Invalidate()
    {
        lock (_lock) _byPath = null;
    }

    private Dictionary<string, BookMetadata> Load()
    {
        lock (_lock)
        {
            if (_byPath != null) return _byPath;

            using var scope = scopeFactory.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var rows = unitOfWork.OrganizerRepository.GetAllBookRecordDetailsAsync().GetAwaiter().GetResult();
            var index = new Dictionary<string, BookMetadata>(StringComparer.Ordinal);
            foreach (var (path, json) in rows)
            {
                try
                {
                    var details = JsonSerializer.Deserialize<BookMetadata>(json, BookRecordJson.Options);
                    if (details != null) index[path] = details;
                }
                catch (JsonException ex)
                {
                    logger.LogError(ex, "[BookRecords] The record for {Path} could not be read", path);
                }
            }

            logger.LogDebug("[BookRecords] Loaded {Count} book records", index.Count);
            _byPath = index;
            return index;
        }
    }

    /// <summary>
    /// A record's details in Kavita's terms. Every field comes from the record; nothing is read from the file.
    /// </summary>
    public static ComicInfo ToComicInfo(BookMetadata m)
    {
        var (year, month, day) = DateParts(m.ReleaseDate);
        return new ComicInfo
        {
            Title = m.Title ?? string.Empty,
            TitleSort = m.TitleSort ?? string.Empty,
            Series = m.Series ?? string.Empty,
            SeriesSort = m.SeriesSort ?? string.Empty,
            LocalizedSeries = m.LocalizedSeries ?? string.Empty,
            Volume = m.Volume ?? string.Empty,
            Number = m.Number ?? string.Empty,
            Count = m.Count ?? 0,
            Summary = m.Summary ?? string.Empty,
            Genre = Join(m.Genres),
            Tags = Join(m.Tags),
            Writer = Join(m.Writers),
            Penciller = Join(m.Pencillers),
            Inker = Join(m.Inkers),
            Colorist = Join(m.Colorists),
            Letterer = Join(m.Letterers),
            // Kavita shows cover artists as a book's "Artists"; a light novel's illustrator belongs there
            CoverArtist = Join((m.CoverArtists ?? []).Concat(m.Illustrators ?? []).Distinct().ToList()),
            Editor = Join(m.Editors),
            Translator = Join(m.Translators),
            Publisher = m.Publisher ?? string.Empty,
            Imprint = m.Imprint ?? string.Empty,
            Characters = Join(m.Characters),
            Teams = Join(m.Teams),
            Locations = Join(m.Locations),
            StoryArc = m.StoryArc ?? string.Empty,
            StoryArcNumber = m.StoryArcNumber ?? string.Empty,
            AgeRating = m.AgeRating ?? string.Empty,
            LanguageISO = m.Language ?? string.Empty,
            Isbn = m.Isbn ?? string.Empty,
            // The book's own links and links for its ids at outside sources (RanobeDB, AniList, …)
            Web = Join(Metadata.ProviderLinks.AllLinks(m.WebLinks, m.Identifiers)),
            Year = year,
            Month = month,
            Day = day,
        };
    }

    private static string Join(IList<string>? values) =>
        values == null ? string.Empty : string.Join(",", values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Replace(",", " ").Trim()));

    private static (int Year, int Month, int Day) DateParts(string? date)
    {
        if (string.IsNullOrWhiteSpace(date)) return (0, 0, 0);
        var parts = date.Split('-');
        int Part(int i) => parts.Length > i && int.TryParse(parts[i], out var v) ? v : 0;
        return (Part(0), Part(1), Part(2));
    }
}

/// <summary>
/// Kavita-mod: how records are stored as JSON
/// </summary>
public static class BookRecordJson
{
    /// <summary>The series a record's details name, or null</summary>
    public static string? SeriesOf(string detailsJson)
    {
        try
        {
            return JsonSerializer.Deserialize<BookMetadata>(detailsJson, Options)?.Series;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
