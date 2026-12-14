using System.Text.Json;
using System.Threading.Tasks;
using Kavita.Database;
using Kavita.Models.Organizer;
using Kavita.Services.Organizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Server.ManualMigrations.KavitaMod;

/// <summary>
/// Kavita-mod: older organizer records get the fixes made since they were saved (genre and tag casing, MangaBaka ids;
/// see <see cref="BookRecordCleanup"/>). Only the records change; a file takes them the next time it is written.
/// </summary>
public class ManualMigrateBookRecordCleanup : ManualMigration
{
    protected override string MigrationName => nameof(ManualMigrateBookRecordCleanup);

    protected override async Task ExecuteAsync(DataContext context, ILogger<Program> logger)
    {
        var changed = 0;
        foreach (var record in await context.BookRecord.ToListAsync())
        {
            var details = JsonSerializer.Deserialize<BookMetadata>(record.DetailsJson, BookRecordJson.Options);
            if (details == null) continue;

            var (cleaned, didChange) = BookRecordCleanup.Clean(details);
            if (!didChange) continue;

            record.DetailsJson = JsonSerializer.Serialize(cleaned, BookRecordJson.Options);
            changed++;
        }

        await context.SaveChangesAsync();
        logger.LogInformation("[ManualMigrateBookRecordCleanup] Cleaned {Count} book records", changed);
    }
}
