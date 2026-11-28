using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Nodus.Api.Data;

public static class DatabaseMigrationExtensions
{
    /// <summary>
    /// Applies pending migrations before the app starts taking requests, when
    /// <see cref="DatabaseSettings.ApplyMigrationsOnStartup"/> is on.
    /// A failed migration stops the start: the error is in the startup log
    /// instead of showing up later as 500s on an outdated schema.
    /// </summary>
    public static async Task ApplyMigrationsIfEnabledAsync(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseMigrationExtensions));
        var settings = app.Services.GetRequiredService<IOptions<DatabaseSettings>>().Value;

        if (!settings.ApplyMigrationsOnStartup)
        {
            logger.LogInformation("Migrations on startup are off ({Section}:{Setting} = false)",
                DatabaseSettings.SectionName, nameof(DatabaseSettings.ApplyMigrationsOnStartup));
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        try
        {
            // EF logs each applied migration, or that the database is already up to date.
            await db.Database.MigrateAsync();
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Applying migrations failed; the app will not start");
            throw;
        }
    }
}
