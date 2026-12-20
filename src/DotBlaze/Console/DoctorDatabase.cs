namespace DotBlaze;

public sealed class DoctorDatabase(Migrator migrator, DatabaseConfig database, IConfiguration config, IHostEnvironment env) : Command
{
    public override string Signature => "doctor:database";
    public override string Description => "Read pending migrations without creating the migration repository.";
    public override async Task<int> Handle()
    {
        try
        {
            var connection = config.GetSection($"database:connections:{database.Default}");
            if ((connection["driver"] ?? database.Default) == "sqlite")
            {
                // The ordinary SQLite connection creates missing directories and files.
                var file = connection["connection_string"] is { } cs
                    ? new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cs).DataSource
                    : Path.Combine(env.ContentRootPath, connection["database"] ?? "database/app.db");
                if (!File.Exists(file))
                {
                    Error("SQLite database is missing. Check configuration and migrate before retrying.");
                    return 1;
                }
            }
            var count = await migrator.PendingCount();
            Line($"Pending migrations: {count}");
            return count == 0 ? 0 : 2;
        }
        catch (System.Data.Common.DbException)
        {
            Error("Cannot read migration history. Check database connectivity and migrations.");
            return 1;
        }
    }
}
