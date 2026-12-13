#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services.Plus;
using Kavita.Common;
using Kavita.Common.Extensions;
using Kavita.Models.DTOs.Collection;
using Kavita.Models.DTOs.KavitaPlus;
using Kavita.Models.DTOs.KavitaPlus.ExternalMetadata;
using Kavita.Models.DTOs.KavitaPlus.ExternalMetadata.Covers;
using Kavita.Models.DTOs.KavitaPlus.License;
using Kavita.Models.DTOs.KavitaPlus.Metadata;
using Kavita.Models.DTOs.KavitaPlus.OAuth;
using Kavita.Models.DTOs.KavitaPlus.Scrobble;
using Kavita.Models.DTOs.Metadata.Matching;
using Kavita.Models.DTOs.Scrobbling;
using Kavita.Models.Entities.Enums;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Plus;

/// <summary>
/// Kavita-mod: Kavita+ is not used in this fork. Every call answers locally that Kavita+ is not available, and nothing
/// is sent to Kavita's servers. Callers already handle these failure answers.
/// </summary>
public class KavitaPlusApiService(ILogger<KavitaPlusApiService> logger, IUnitOfWork unitOfWork, IDataProtectionProvider dataProtectionProvider): IKavitaPlusApiService
{
    public const string ApiKeyDataProtectorName = "KavitaPlus.ApiKey";
    private const string Disabled = "Kavita+ is not available in this build";

    [Obsolete]
    public Task<int> GetRateLimitAsync(string license, string token, CancellationToken ct = default) => Task.FromResult(0);

    public Task<IList<MalStackDto>> GetMalStacksAsync(string malUsername, string license, CancellationToken ct = default) =>
        Task.FromResult<IList<MalStackDto>>([]);

    public Task<IList<ExternalSeriesMatchDto>> MatchSeriesAsync(MatchSeriesRequestDto request, CancellationToken ct = default) =>
        Task.FromResult<IList<ExternalSeriesMatchDto>>([]);

    public Task<KPlusResult<SeriesDetailPlusApiDto?>> GetSeriesDetailV3Async(SeriesDetailRequestV3Dto request, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<SeriesDetailPlusApiDto?>.Failure(Disabled));

    public Task<KPlusResult<List<ExternalSeriesMatchDto>>> MatchSeriesV3Async(MatchRequestV3Dto request, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<List<ExternalSeriesMatchDto>>.Failure(Disabled));

    public Task<ScrobbleResponseDto> PostScrobbleV3UpdateAsync(ScrobbleV3Dto data, string license, CancellationToken ct = default) =>
        Task.FromResult(new ScrobbleResponseDto { Successful = false, ErrorMessage = Disabled });

    public Task<KPlusResult<bool>> HasTokenExpiredForProviderAsync(ScrobbleProvider provider, string token, string license, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<bool>.Failure(Disabled));

    public Task<KPlusResult<int>> GetRateLimitForProviderAsync(ScrobbleProvider provider, string token, string license, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<int>.Failure(Disabled));

    public Task<KPlusResult<IList<ExternalCoverResponseDto>>> GetCoverImagesAsync(ExternalCoverRequestDto request, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<IList<ExternalCoverResponseDto>>.Failure(Disabled));

    public Task<KPlusResult<List<ExternalSeriesDetailDto>>> GetWantToRead(ScrobbleProvider provider, string token, string license, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<List<ExternalSeriesDetailDto>>.Failure(Disabled));

    public Task<KPlusResult<KavitaPlusUserInfo>> GetUserInfo(ScrobbleProvider provider, string token, string license, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<KavitaPlusUserInfo>.Failure(Disabled));

    public Task<LicenseInfoDto?> GetLicenseInfo(CancellationToken ct = default) => Task.FromResult<LicenseInfoDto?>(null);

    public Task<LicenseInfoDto?> LinkDiscord(LinkDiscordRequestDto request, CancellationToken ct = default) => Task.FromResult<LicenseInfoDto?>(null);

    public Task<IList<KavitaPlusProviderHealthSnapshotDto>> GetProviderHealthSnapshot(CancellationToken ct = default) =>
        Task.FromResult<IList<KavitaPlusProviderHealthSnapshotDto>>([]);

    public Task<KavitaPlusLicenseUsageDto> GetLicenseUsage(CancellationToken ct = default) => Task.FromResult(new KavitaPlusLicenseUsageDto());

    public Task<bool> CancelLicenseAsync(CancelKavitaPlusLicenseDto dto, CancellationToken ct) => Task.FromResult(false);

    public Task<IList<KavitaPlusProductInfoDto>> GetProducts(CancellationToken ct = default) =>
        Task.FromResult<IList<KavitaPlusProductInfoDto>>([]);

    public Task<string?> RenewLicenseAsync(RenewKavitaPlusLicenseDto dto, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<bool> ChangeEmail(ChangeEmailOnLicenseDto dto, CancellationToken ct) => Task.FromResult(false);

    public Task<KPlusResult<string>> StartOAuthFlow(OAuthUpstream upstream, string instanceUrl, string apiKey, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<string>.Failure(Disabled));

    public Task<KPlusResult<DateTime>> GetTokenExpiry(OAuthUpstream upstream, string accessToken, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<DateTime>.Failure(Disabled));

    public Task<KPlusResult<TokenResponseDto>> RefreshToken(RefreshTokenRequestDto requestDto, CancellationToken ct = default) =>
        Task.FromResult(KPlusResult<TokenResponseDto>.Failure(Disabled));
}
