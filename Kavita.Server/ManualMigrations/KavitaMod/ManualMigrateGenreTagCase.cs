using System.Linq;
using System.Threading.Tasks;
using Kavita.Database;
using Kavita.Services.Organizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Server.ManualMigrations.KavitaMod;

/// <summary>
/// Kavita-mod: genre and tag names already in the library that are all lower case (as RanobeDB and MangaBaka give
/// them) get the shared casing rule once, so "fantasy" next to "Drama" becomes "Fantasy". Names with capitals are kept.
/// Kavita matches genres and tags without regard to case, so nothing is split or merged by this.
/// </summary>
public class ManualMigrateGenreTagCase : ManualMigration
{
    protected override string MigrationName => nameof(ManualMigrateGenreTagCase);

    protected override async Task ExecuteAsync(DataContext context, ILogger<Program> logger)
    {
        var changed = 0;
        foreach (var genre in await context.Genre.ToListAsync())
        {
            var fixedTitle = MetadataText.FixCase(genre.Title);
            if (fixedTitle == null || fixedTitle == genre.Title) continue;
            genre.Title = fixedTitle;
            changed++;
        }
        foreach (var tag in await context.Tag.ToListAsync())
        {
            var fixedTitle = MetadataText.FixCase(tag.Title);
            if (fixedTitle == null || fixedTitle == tag.Title) continue;
            tag.Title = fixedTitle;
            changed++;
        }

        await context.SaveChangesAsync();
        logger.LogInformation("[ManualMigrateGenreTagCase] Fixed the case of {Count} genre and tag names", changed);
    }
}
