using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.Organizer;

namespace Kavita.API.Services.Organizer;

/// <summary>
/// Kavita-mod: files a book from Import into its library: writes its details into the file where the format allows,
/// names it with the real CRC32, moves it into the library folder and has Kavita scan it in
/// </summary>
public interface IImportApplyService
{
    Task<ImportApplyResultDto> ApplyAsync(ImportApplyRequestDto request, CancellationToken ct = default);

    /// <summary>
    /// Files several books one after another, each checked and written on its own, then scans each library once.
    /// A book that fails or needs confirming stays in Import; the others go ahead.
    /// </summary>
    Task<System.Collections.Generic.IList<ImportApplyBatchItemDto>> ApplyManyAsync(ImportApplyBatchRequestDto request,
        CancellationToken ct = default);
}
