using System.Threading.Tasks;
using Kavita.API.Services.Organizer;
using Kavita.Models.Constants;
using Kavita.Models.Organizer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kavita.Server.Controllers;

/// <summary>
/// Kavita-mod: library organizer. Admin only.
/// </summary>
[Authorize(Policy = PolicyGroups.AdminPolicy)]
public class OrganizerController(IBookFileMover bookFileMover) : BaseApiController
{
    /// <summary>
    /// Renames or moves one file inside its library, keeping its records and reading progress
    /// </summary>
    [HttpPost("move-file")]
    public async Task<ActionResult<MoveResult>> MoveFile(MoveFileDto dto)
    {
        var result = await bookFileMover.MoveFileAsync(dto.FileId, dto.NewPath, HttpContext.RequestAborted);

        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Renames or moves a series' folder inside its library, keeping its records and reading progress
    /// </summary>
    [HttpPost("move-series-folder")]
    public async Task<ActionResult<MoveResult>> MoveSeriesFolder(MoveSeriesFolderDto dto)
    {
        var result = await bookFileMover.MoveSeriesFolderAsync(dto.SeriesId, dto.NewFolder, HttpContext.RequestAborted);

        return result.Success ? Ok(result) : BadRequest(result);
    }
}

/// <summary>
/// Kavita-mod
/// </summary>
/// <param name="FileId">The file's record id</param>
/// <param name="NewPath">New path relative to the library folder the file is in</param>
public sealed record MoveFileDto(int FileId, string NewPath);

/// <summary>
/// Kavita-mod
/// </summary>
/// <param name="SeriesId">The series' id</param>
/// <param name="NewFolder">New folder relative to the library folder</param>
public sealed record MoveSeriesFolderDto(int SeriesId, string NewFolder);
