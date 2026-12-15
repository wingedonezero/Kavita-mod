using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services.Organizer;
using Kavita.Common.Extensions;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer.Naming;
using Parser = Kavita.Services.Scanner.Parser;

namespace Kavita.Services.Organizer;

/// <summary>
/// Kavita-mod: gives a series' folder the year its books now say the series began, e.g. after a match or an edit
/// </summary>
public partial class SeriesFolderNamer(IUnitOfWork unitOfWork, IBookNamer bookNamer, IBookFileMover bookFileMover)
{
    /// <summary>
    /// After books were filed or saved: renames the folder of each one's series where its year has changed, and
    /// returns the results with their new paths
    /// </summary>
    public async Task<IList<ImportApplyResultDto>> FollowStartYearsAsync(IList<ImportApplyResultDto> results, CancellationToken ct = default)
    {
        var updated = results.ToList();
        var folders = results.Where(r => r is { Success: true, TargetPath: not null })
            .Select(r => Parser.NormalizePath(Path.GetDirectoryName(r.TargetPath)!)).Distinct().ToList();
        foreach (var folder in folders)
        {
            var moved = await FollowStartYearAsync(folder, ct);
            if (moved == null) continue;

            for (var i = 0; i < updated.Count; i++)
            {
                if (updated[i].TargetPath?.StartsWith(folder + "/", StringComparison.Ordinal) != true) continue;
                updated[i] = moved.Success
                    ? updated[i] with { TargetPath = moved.NewPath + updated[i].TargetPath![folder.Length..] }
                    : updated[i] with { Warnings = [.. updated[i].Warnings, $"The series folder could not be given its start year: {moved.Error}"] };
            }
        }

        return updated;
    }

    private async Task<MoveResult?> FollowStartYearAsync(string folder, CancellationToken ct)
    {
        return await DecideAsync(folder, null, null, ct) is { } rename
            ? await bookFileMover.MoveSeriesFolderAsync(rename.SeriesId, rename.Folder, ct)
            : null;
    }

    /// <summary>
    /// The name a series' folder will have once a book with this start year is saved in it, for a preview
    /// </summary>
    /// <param name="folder">The series' folder now</param>
    /// <param name="bookPath">The book being edited, whose own year on record no longer counts; null for one from Import</param>
    /// <returns>Relative to the library folder; null when it keeps its name</returns>
    public async Task<string?> PreviewAsync(string folder, string? bookPath, string? startYear, CancellationToken ct = default) =>
        (await DecideAsync(Parser.NormalizePath(Path.GetFullPath(folder)).TrimEnd('/'), bookPath == null ? null : Parser.NormalizePath(bookPath), startYear, ct))?.Folder;

    /// <returns>Null when there is nothing to rename</returns>
    private async Task<(int SeriesId, string Folder)?> DecideAsync(string folder, string? editedPath, string? editedYear, CancellationToken ct)
    {
        var records = await unitOfWork.OrganizerRepository.GetBookRecordsUnderAsync(folder, ct);
        if (records.Any(r => !string.IsNullOrWhiteSpace(r.Edition) || r.Kind == (int) BookKind.Single)) return null;

        // The folder has one series and one year. Books without a year do not count, so a year is never taken away
        var years = records.Where(r => r.FilePath != editedPath).Select(r => r.StartYear?.Trim()).Append(editedYear?.Trim()).Where(y => !string.IsNullOrEmpty(y)).Distinct().ToList();
        var names = records.OrderByDescending(r => r.UpdatedUtc).Select(r => BookRecordJson.SeriesOf(r.DetailsJson))
            .Where(n => !string.IsNullOrWhiteSpace(n)).DistinctBy(n => n!.ToNormalized()).ToList();
        if (years.Count != 1 || names.Count != 1) return null;

        var seriesIds = await unitOfWork.OrganizerRepository.GetSeriesIdsUnderAsync(folder, ct);
        if (seriesIds.Count != 1) return null;

        var series = await unitOfWork.OrganizerRepository.GetSeriesWithFilesAsync(seriesIds[0], ct);
        var root = series?.Library.Folders.Select(f => Parser.NormalizePath(Path.GetFullPath(f.Path)).TrimEnd('/') + "/")
            .FirstOrDefault(r => folder.StartsWith(r, StringComparison.Ordinal));
        if (root == null) return null;

        var patterns = await NamingService.LoadAsync(unitOfWork, ct);
        var current = folder[root.Length..];
        var wanted = FolderFor(names[0]!, years[0], patterns);
        if (current == wanted) return null;

        // Only a folder the app named: what the pattern gives without a year, or with the one it has now. Any other name is kept
        var appNames = FourDigits().Matches(current).Select(m => FolderFor(names[0]!, m.Value, patterns)).Append(FolderFor(names[0]!, null, patterns));
        return appNames.Contains(current) ? (seriesIds[0], wanted) : null;
    }

    private string FolderFor(string series, string? startYear, NamingPatterns patterns) =>
        bookNamer.Build(new NamingInput { Kind = BookKind.Volume, Series = series, Volume = "1", StartYear = startYear }, patterns).Folder;

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex FourDigits();
}
