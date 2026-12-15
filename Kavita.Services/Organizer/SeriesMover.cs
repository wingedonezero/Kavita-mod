using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.Common.Extensions;
using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Services.Builders;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Organizer;

/// <summary>Kavita-mod: a book whose series name changed when its details were saved</summary>
public sealed record SeriesMove(int FileId, int FromSeriesId, string NewName, string? NewLocalizedName);

/// <summary>
/// Kavita-mod: when the organizer changes books' series name, Kavita's records are moved to match before the scan, so
/// the scan keeps the same series, chapters and reading progress instead of starting a new series and deleting the old.
/// </summary>
/// <remarks>
/// Kavita's scanner finds an existing series by its name, localized name or original name. A renamed series is found
/// only when one of those still matches (e.g. an unchanged Japanese title), so:
/// <list type="bullet">
/// <item>Every book of a series given the same new name (and no other series has it): the series itself is renamed.</item>
/// <item>Otherwise each book's chapter moves to the series with the new name (created when there is none), with its
/// reading progress, bookmarks, reading-list entries, annotations, ratings and reading history. A volume or series
/// left empty is removed.</item>
/// </list>
/// </remarks>
public class SeriesMover(ILogger<SeriesMover> logger, IUnitOfWork unitOfWork)
{
    public async Task ApplyAsync(IList<SeriesMove> moves, CancellationToken ct = default)
    {
        foreach (var group in moves.GroupBy(m => m.FromSeriesId))
        {
            var from = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(group.Key, ct);
            if (from == null) continue;

            var files = from.Volumes.SelectMany(v => v.Chapters).SelectMany(c => c.Files).Select(f => f.Id).ToHashSet();
            // The whole series was renamed when every book has the same new name; their localized names need not agree
            var names = group.Select(m => m.NewName.Trim()).DistinctBy(n => n.ToNormalized()).ToList();
            if (names.Count == 1 && files.SetEquals(group.Select(m => m.FileId)))
            {
                var name = names[0];
                var localized = LocalizedNameFor(from, group.Select(m => m.NewLocalizedName));
                var other = await unitOfWork.OrganizerRepository.FindSeriesByAnyNameAsync(from.LibraryId, from.Format, name, localized, from.Id, ct);
                if (other == null)
                {
                    Rename(from, name, localized);
                    await unitOfWork.CommitAsync(ct);
                    logger.LogInformation("[SeriesMover] Renamed series {Id} to {Name}", from.Id, name);
                    continue;
                }
            }

            var targets = new List<int>();
            foreach (var move in group)
            {
                if (await MoveBookAsync(from, move, ct) is { } target) targets.Add(target);
            }

            // A series with no books left goes (the scan would remove it anyway); what belongs to it as a series goes
            // first to the series it was merged into
            if (!from.Volumes.SelectMany(v => v.Chapters).Any())
            {
                // Its readers' ratings, want-to-read marks, collections and links go to the series most of its books went to
                var heir = targets.GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => (int?) g.Key).FirstOrDefault();
                if (heir != null) await unitOfWork.OrganizerRepository.HandOverSeriesAsync(from.Id, heir.Value, ct);
                await unitOfWork.OrganizerRepository.DeleteEmptiedAsync(null, from, ct);
            }
        }
    }

    /// <summary>
    /// The localized name a renamed series gets when its books may disagree: the one it has if any book still gives
    /// it, else the one most books give; null when none gives one
    /// </summary>
    private static string? LocalizedNameFor(Series series, IEnumerable<string?> given)
    {
        var names = given.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).ToList();
        if (names.Any(n => n.ToNormalized() == series.NormalizedLocalizedName)) return series.LocalizedName;

        return names.GroupBy(n => n.ToNormalized()).OrderByDescending(g => g.Count()).Select(g => g.First()).FirstOrDefault();
    }

    private static void Rename(Series series, string name, string? localized)
    {
        var oldName = series.Name;
        series.Name = name;
        series.NormalizedName = name.ToNormalized();
        if (string.IsNullOrEmpty(series.SortName) || series.SortName == oldName) series.SortName = name;
        if (!string.IsNullOrWhiteSpace(localized) && localized != series.LocalizedName)
        {
            series.LocalizedName = localized;
            series.NormalizedLocalizedName = localized.ToNormalized();
        }
    }

    /// <returns>The id of the series the book went to</returns>
    private async Task<int?> MoveBookAsync(Series from, SeriesMove move, CancellationToken ct)
    {
        var volume = from.Volumes.FirstOrDefault(v => v.Chapters.Any(c => c.Files.Any(f => f.Id == move.FileId)));
        var chapter = volume?.Chapters.First(c => c.Files.Any(f => f.Id == move.FileId));
        if (volume == null || chapter == null) return null;

        // The series it now belongs to: the one Kavita would match by name, or a new one
        var target = await unitOfWork.OrganizerRepository.FindSeriesByAnyNameAsync(from.LibraryId, from.Format, move.NewName,
            move.NewLocalizedName, from.Id, ct);
        if (target == null)
        {
            target = new SeriesBuilder(move.NewName.Trim())
                .WithLocalizedName(string.IsNullOrWhiteSpace(move.NewLocalizedName) ? move.NewName.Trim() : move.NewLocalizedName)
                .Build();
            target.LibraryId = from.LibraryId;
            target.Format = from.Format;
            unitOfWork.SeriesRepository.Add(target);
            await unitOfWork.CommitAsync(ct);
        }

        // Its volume there: the one with the same name, or a new one
        var targetVolume = target.Volumes.FirstOrDefault(v => v.Name == volume.Name);
        if (targetVolume == null)
        {
            targetVolume = new VolumeBuilder(volume.Name).Build();
            targetVolume.LookupName = volume.LookupName;
            target.Volumes.Add(targetVolume);
            await unitOfWork.CommitAsync(ct);
        }

        volume.Chapters.Remove(chapter);
        chapter.Volume = targetVolume;
        chapter.VolumeId = targetVolume.Id;
        targetVolume.Chapters.Add(chapter);
        await unitOfWork.CommitAsync(ct);

        // Everything the chapter has goes with it, before its old volume can be removed: the database removes a
        // volume's bookmarks, reading-list entries and reading history with it
        await unitOfWork.OrganizerRepository.MoveChapterReferencesAsync(chapter.Id, target.Id, targetVolume.Id, ct);
        if (volume.Chapters.Count == 0)
        {
            from.Volumes.Remove(volume);
            await unitOfWork.OrganizerRepository.DeleteEmptiedAsync(volume, null, ct);
        }

        logger.LogInformation("[SeriesMover] Moved chapter {Chapter} (file {File}) from series {From} to {To}",
            chapter.Id, move.FileId, from.Id, target.Id);
        return target.Id;
    }
}
