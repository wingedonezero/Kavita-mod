using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EasyCaching.Core;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Plus;
using Kavita.API.Services.SignalR;
using Kavita.Common;
using Kavita.Common.EnvironmentInfo;
using Kavita.Common.Extensions;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.KavitaPlus.License;
using Kavita.Models.DTOs.SignalR;
using Kavita.Models.Entities.Enums;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Plus;

/// <summary>
/// Kavita-mod: Kavita+ is not used in this fork. There is never an active licence, no licence is stored, and nothing is
/// sent to Kavita's servers. Every Kavita+ feature checks this service and stays off.
/// </summary>
public class LicenseService(
    IEasyCachingProviderFactory cachingProviderFactory,
    IUnitOfWork unitOfWork,
    ILogger<LicenseService> logger,
    IVersionUpdaterService versionUpdaterService, IKavitaPlusApiService kavitaPlusApiService,
    IFileCacheService fileCacheService,
    IEventHub eventHub)
    : ILicenseService
{
    public const string CacheKey = "license";

    public Task RemoveLicense(CancellationToken ct = default) => Task.CompletedTask;

    public Task<KavitaPlusRegisterResultDto> AddLicense(string license, string email, string? discordId, CancellationToken ct = default) =>
        Task.FromResult(new KavitaPlusRegisterResultDto { Success = false, IsSubscriptionActive = false });

    public Task<bool> HasActiveLicense(bool forceCheck = false, CancellationToken ct = default) => Task.FromResult(false);

    public Task<bool> HasActiveSubscription(string? license, CancellationToken ct = default) => Task.FromResult(false);

    public Task<bool> ResetLicense(string license, string email, CancellationToken ct = default) => Task.FromResult(false);

    public Task<LicenseInfoDto?> GetLicenseInfo(bool forceCheck = false, CancellationToken ct = default) => Task.FromResult<LicenseInfoDto?>(null);

    public Task<bool> ResendWelcomeEmail(CancellationToken ct = default) => Task.FromResult(false);

    public Task<KavitaPlusLicenseUsageDto> GetLicenseUsage(CancellationToken ct = default) => Task.FromResult(new KavitaPlusLicenseUsageDto());

    public Task<bool> CancelLicense(CancelKavitaPlusLicenseDto dto, CancellationToken ct) => Task.FromResult(false);

    public Task<IList<KavitaPlusProductInfoDto>> GetProducts(CancellationToken ct = default) => Task.FromResult<IList<KavitaPlusProductInfoDto>>([]);

    public Task<string?> RenewLicense(RenewKavitaPlusLicenseDto dto, CancellationToken ct) => Task.FromResult<string?>(null);

    public Task<bool> ChangeEmail(ChangeEmailOnLicenseDto dto, CancellationToken ct) => Task.FromResult(false);

    public Task LinkDiscord(string discordId, string discordUsername, CancellationToken ct = default) => Task.CompletedTask;
}
