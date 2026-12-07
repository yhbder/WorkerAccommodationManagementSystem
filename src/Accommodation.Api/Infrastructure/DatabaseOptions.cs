namespace Accommodation.Api.Infrastructure;

public sealed class DatabaseOptions
{
    public const string Section = "Database";

    /// <summary>
    /// Apply pending EF Core migrations when the API starts (default). Turn off where several API instances start
    /// together or where schema changes are rolled out separately (<c>dotnet ef database update</c> or a SQL
    /// script); the API then refuses to start while migrations are pending instead of running on a stale schema.
    /// </summary>
    public bool MigrateOnStartup { get; set; } = true;
}
