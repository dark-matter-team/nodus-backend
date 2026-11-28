namespace Nodus.Api.Data;

public class DatabaseSettings
{
    public const string SectionName = "Database";

    /// <summary>
    /// Apply pending EF Core migrations when the app starts (locally and on Azure).
    /// Fine for a single instance; switch it off if migrations are applied another way.
    /// </summary>
    public bool ApplyMigrationsOnStartup { get; set; }
}
