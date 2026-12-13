using System;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.Common.EnvironmentInfo;
using Kavita.Models.DTOs.Stats;

namespace Kavita.Services;

/// <summary>
/// Kavita-mod: usage stats are never sent to Kavita's stats server. Only the local server summary is kept.
/// </summary>
public class StatsService(IUnitOfWork unitOfWork) : IStatsService
{
    /// <summary>
    /// Kavita-mod: does nothing; no usage stats are collected or sent.
    /// </summary>
    public Task Send(CancellationToken ct = default) => Task.CompletedTask;

    public async Task<ServerInfoSlimDto> GetServerInfoSlim(CancellationToken ct = default)
    {
        var serverSettings = await unitOfWork.SettingsRepository.GetSettingsDtoAsync(ct);
        return new ServerInfoSlimDto()
        {
            InstallId = serverSettings.InstallId,
            KavitaVersion = serverSettings.InstallVersion,
            IsDocker = OsInfo.IsDocker,
            IsWindows = OperatingSystem.IsWindows(),
            FirstInstallDate = serverSettings.FirstInstallDate,
            FirstInstallVersion = serverSettings.FirstInstallVersion
        };
    }

    /// <summary>
    /// Kavita-mod: does nothing; there is nothing to opt out of.
    /// </summary>
    public Task SendCancellation(CancellationToken ct = default) => Task.CompletedTask;
}
