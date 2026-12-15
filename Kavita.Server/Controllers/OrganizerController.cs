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
public class OrganizerController(IImportService importService, IImportApplyService importApplyService,
    IMetadataMatchService metadataMatchService, ILibraryBookService libraryBookService, IBookRefreshService bookRefreshService,
    IManagedLibraries managedLibraries, ISeriesLibraryMover seriesLibraryMover,
    INamingService namingService)
    : BaseApiController
{
    /// <summary>
    /// A book already in a library, with its details for the editor
    /// </summary>
    [HttpGet("library-book")]
    public async Task<ActionResult<LibraryBookDto>> GetLibraryBook([FromQuery] int fileId)
    {
        try
        {
            return Ok(await libraryBookService.GetAsync(fileId, HttpContext.RequestAborted));
        }
        catch (System.IO.FileNotFoundException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// The name a book already in a library would get with these details
    /// </summary>
    [HttpPost("library-book/preview-name")]
    public async Task<ActionResult<ImportNamePreviewDto>> PreviewLibraryBookName(ImportDraftDto draft)
    {
        try
        {
            return Ok(await libraryBookService.PreviewNameAsync(draft, HttpContext.RequestAborted));
        }
        catch (System.IO.FileNotFoundException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// What asking a book's provider again (by the id its record keeps) would change; nothing is written
    /// </summary>
    [HttpGet("library-book/refresh")]
    public async Task<ActionResult<BookRefreshDto>> PreviewRefresh([FromQuery] int fileId, [FromQuery] bool replace = false)
    {
        return Ok(await bookRefreshService.PreviewAsync(fileId, replace, HttpContext.RequestAborted));
    }

    /// <summary>
    /// A series already in a library, with its books, for matching it again as a whole
    /// </summary>
    [HttpGet("library-series")]
    public async Task<ActionResult<LibrarySeriesDto>> GetLibrarySeries([FromQuery] int seriesId)
    {
        try
        {
            return Ok(await libraryBookService.GetSeriesAsync(seriesId, HttpContext.RequestAborted));
        }
        catch (System.IO.FileNotFoundException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Saves several library books' details, each on its own, then rescans once
    /// </summary>
    [HttpPost("library-series/save")]
    public async Task<ActionResult<System.Collections.Generic.IList<ImportApplyBatchItemDto>>> SaveLibraryBooks(
        System.Collections.Generic.List<ImportDraftDto> drafts)
    {
        return Ok(await libraryBookService.SaveManyAsync(drafts, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Saves a library book's details: into the file where the format allows, and into its record; renames it if needed
    /// </summary>
    [HttpPost("library-book")]
    public async Task<ActionResult<ImportApplyResultDto>> SaveLibraryBook(ImportDraftDto draft)
    {
        var result = await libraryBookService.SaveAsync(draft, HttpContext.RequestAborted);

        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// The metadata providers that can be searched
    /// </summary>
    [HttpGet("providers")]
    public ActionResult<System.Collections.Generic.IList<MetadataProviderDto>> GetProviders()
    {
        return Ok(metadataMatchService.GetProviders());
    }

    /// <summary>
    /// Searches one provider by title or ISBN. Only runs when asked; nothing is looked up in the background.
    /// </summary>
    [HttpPost("search")]
    public async Task<ActionResult<System.Collections.Generic.IList<MetadataCandidateDto>>> Search(MetadataSearchDto search)
    {
        try
        {
            return Ok(await metadataMatchService.SearchAsync(search, HttpContext.RequestAborted));
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Flurl.Http.FlurlHttpException ex)
        {
            return StatusCode(502, $"{search.Provider} did not answer: {ex.Message}");
        }
    }

    /// <summary>
    /// Everything a provider says about one search result, to compare and choose from
    /// </summary>
    /// <summary>
    /// Kavita-mod: searches a provider for a series and lists its books in order, for matching many files at once
    /// </summary>
    [HttpPost("search-series")]
    public async Task<ActionResult<System.Collections.Generic.IList<MetadataSeriesDto>>> SearchSeries(MetadataSearchDto search)
    {
        try
        {
            return Ok(await metadataMatchService.SearchSeriesAsync(search, HttpContext.RequestAborted));
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Flurl.Http.FlurlHttpException ex)
        {
            return StatusCode(502, $"{search.Provider} did not answer: {ex.Message}");
        }
    }

    /// <summary>
    /// Kavita-mod: one series from a provider with its books in order
    /// </summary>
    [HttpPost("series")]
    public async Task<ActionResult<MetadataSeriesDto>> GetSeries(MetadataDetailsRequestDto request)
    {
        try
        {
            var series = await metadataMatchService.GetSeriesAsync(request, HttpContext.RequestAborted);
            return series == null ? NotFound() : Ok(series);
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Flurl.Http.FlurlHttpException ex)
        {
            return StatusCode(502, $"{request.Provider} did not answer: {ex.Message}");
        }
    }

    [HttpPost("match-details")]
    public async Task<ActionResult<MetadataMatchDto>> MatchDetails(MetadataDetailsRequestDto request)
    {
        try
        {
            var match = await metadataMatchService.GetDetailsAsync(request, HttpContext.RequestAborted);
            return match == null ? NotFound() : Ok(match);
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Flurl.Http.FlurlHttpException ex)
        {
            return StatusCode(502, $"{request.Provider} did not answer: {ex.Message}");
        }
    }

    /// <summary>
    /// Files one Import book into its library: writes its details into the file, names it, moves it and scans it in.
    /// When warnings need confirming, nothing is done and they are returned; send again with Confirmed set.
    /// </summary>
    /// <summary>
    /// Kavita-mod: files several Import books one after another with one library scan at the end. Books that fail or
    /// need confirming stay in Import and are reported; the others go ahead.
    /// </summary>
    [HttpPost("import/apply-batch")]
    public async Task<ActionResult<System.Collections.Generic.IList<ImportApplyBatchItemDto>>> ApplyBatch(ImportApplyBatchRequestDto request)
    {
        return Ok(await importApplyService.ApplyManyAsync(request, HttpContext.RequestAborted));
    }

    [HttpPost("import/apply")]
    public async Task<ActionResult<ImportApplyResultDto>> Apply(ImportApplyRequestDto request)
    {
        var result = await importApplyService.ApplyAsync(request, HttpContext.RequestAborted);

        return result.Success || result.NeedsConfirmation ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// The organizer's settings
    /// </summary>
    [HttpGet("settings")]
    public async Task<ActionResult<OrganizerSettingsDto>> GetSettings()
    {
        return Ok(await importService.GetSettingsAsync(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Sets the Books folder, the main folder holding Import and the library folders
    /// </summary>
    [HttpPost("settings")]
    public async Task<ActionResult<OrganizerSettingsDto>> SetSettings(OrganizerSettingsDto dto)
    {
        try
        {
            return Ok(await importService.SetBooksFolderAsync(dto.BooksFolder ?? string.Empty, HttpContext.RequestAborted));
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// The naming patterns, with examples
    /// </summary>
    [HttpGet("naming")]
    public async Task<ActionResult<NamingSettingsDto>> GetNaming()
    {
        return Ok(await namingService.GetAsync(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Problems and examples of patterns being typed; saves nothing
    /// </summary>
    [HttpPost("naming/check")]
    public ActionResult<NamingCheckDto> CheckNaming(NamingPatterns patterns)
    {
        return Ok(namingService.Check(patterns));
    }

    /// <summary>
    /// Saves the naming patterns; books already filed keep their names
    /// </summary>
    [HttpPost("naming")]
    public async Task<ActionResult<NamingSettingsDto>> SaveNaming(NamingPatterns patterns)
    {
        try
        {
            return Ok(await namingService.SaveAsync(patterns, HttpContext.RequestAborted));
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Every series whose files or folder would be named differently now; changes nothing
    /// </summary>
    [HttpGet("naming/renames")]
    public async Task<ActionResult<System.Collections.Generic.IList<SeriesRenameDto>>> PreviewRenames()
    {
        return Ok(await namingService.PreviewRenamesAsync(HttpContext.RequestAborted));
    }

    /// <summary>
    /// Renames one series' files and folder to follow the patterns
    /// </summary>
    [HttpPost("naming/rename-series")]
    public async Task<ActionResult<SeriesRenameResultDto>> RenameSeries([FromQuery] int seriesId)
    {
        return Ok(await namingService.RenameSeriesAsync(seriesId, HttpContext.RequestAborted));
    }

    /// <summary>
    /// What moving a series to another library would do; changes nothing
    /// </summary>
    [HttpGet("move-series")]
    public async Task<ActionResult<LibraryMoveDto>> PreviewMoveSeries([FromQuery] int seriesId, [FromQuery] int libraryId)
    {
        return Ok(await seriesLibraryMover.PreviewAsync(seriesId, libraryId, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Moves a series to another library, keeping reading progress and everything else it has
    /// </summary>
    [HttpPost("move-series")]
    public async Task<ActionResult<LibraryMoveDto>> MoveSeries([FromQuery] int seriesId, [FromQuery] int libraryId)
    {
        return Ok(await seriesLibraryMover.MoveAsync(seriesId, libraryId, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Which libraries are managed, what is deleted on sight, and what was done lately
    /// </summary>
    [HttpGet("managed-folders")]
    public async Task<ActionResult<ManagedFoldersDto>> GetManagedFolders()
    {
        return Ok(await managedLibraries.GetAsync(HttpContext.RequestAborted));
    }

    /// <summary>
    /// The folder a new library of this name gets inside the Books folder; nothing when no Books folder is set
    /// </summary>
    [HttpGet("library-folder")]
    public async Task<ActionResult<NewLibraryFolderDto?>> GetLibraryFolder([FromQuery] string? name)
    {
        return Ok(await managedLibraries.FolderForNewAsync(name, HttpContext.RequestAborted));
    }

    /// <summary>
    /// Sets the extra file names and extensions that are deleted when found in a managed library
    /// </summary>
    [HttpPost("managed-folders/delete-list")]
    public async Task<ActionResult<ManagedFoldersDto>> SetDeleteList(System.Collections.Generic.List<string> entries)
    {
        try
        {
            return Ok(await managedLibraries.SetDeleteListAsync(entries, HttpContext.RequestAborted));
        }
        catch (System.ArgumentException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Every file waiting in the Import folder, what Kavita reads from it, and what it matches in the libraries
    /// </summary>
    [HttpGet("import")]
    public async Task<ActionResult<ImportListingDto>> ListImport()
    {
        return Ok(await importService.ListImportAsync(HttpContext.RequestAborted));
    }

    /// <summary>
    /// The saved details for an Import file, or what the file itself says
    /// </summary>
    [HttpGet("import/draft")]
    public async Task<ActionResult<ImportDraftDto>> GetDraft([FromQuery] string path)
    {
        try
        {
            return Ok(await importService.GetDraftAsync(path, HttpContext.RequestAborted));
        }
        catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.FileNotFoundException)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Saves the details entered for an Import file. Nothing is written to the file.
    /// </summary>
    [HttpPost("import/draft")]
    public async Task<ActionResult<ImportDraftDto>> SaveDraft(ImportDraftDto draft)
    {
        try
        {
            return Ok(await importService.SaveDraftAsync(draft, HttpContext.RequestAborted));
        }
        catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.FileNotFoundException)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>
    /// Where the book would go with these details
    /// </summary>
    [HttpPost("import/preview-name")]
    public async Task<ActionResult<ImportNamePreviewDto>> PreviewName(ImportDraftDto draft)
    {
        try
        {
            return Ok(await importService.PreviewNameAsync(draft, HttpContext.RequestAborted));
        }
        catch (System.Exception ex) when (ex is System.ArgumentException or System.IO.FileNotFoundException)
        {
            return BadRequest(ex.Message);
        }
    }
}
