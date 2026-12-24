using System.Data.Common;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace DotBlaze;

/// <summary>Runs the application's migrations. Migration records are kept in the "migrations" table on the default connection.</summary>
public sealed class Migrator(DatabaseManager databases, AppAssembly app)
{
    sealed record Entry(string Name, Type Type);

    List<Entry> All() => app.Types(typeof(Migration))
        .Select(t => new Entry(
            t.GetCustomAttribute<MigrationAttribute>()?.Name
                ?? throw new InvalidOperationException($"Migration {t.Name} requires the attribute [Migration(\"yyyy_MM_dd_HHmmss_name\")]."),
            t))
        .OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

    DatabaseConnection Repository => new DatabaseConnection(databases.Context()).OnWriteConnection();

    /// <summary>Run pending migrations. Returns the names of the migrations that ran.</summary>
    public async Task<List<string>> Migrate()
    {
        await EnsureRepository();
        var ran = await Ran();
        var pending = All().Where(e => !ran.ContainsKey(e.Name)).ToList();
        var batch = ran.Count == 0 ? 1 : ran.Values.Max() + 1;

        foreach (var entry in pending)
        {
            await Run(entry, up: true);
            await Repository.Table("migrations").Insert(new { migration = entry.Name, batch });
        }
        return pending.Select(e => e.Name).ToList();
    }

    /// <summary>Roll back the last batch (or all of them if <paramref name="all"/>).</summary>
    public async Task<List<string>> Rollback(bool all = false)
    {
        await EnsureRepository();
        var ran = await Ran();
        if (ran.Count == 0) return [];

        var last = ran.Values.Max();
        var known = All().ToDictionary(e => e.Name);
        var targets = ran.Where(r => all || r.Value == last).Select(r => r.Key).OrderDescending(StringComparer.Ordinal).ToList();

        foreach (var name in targets)
        {
            if (!known.TryGetValue(name, out var entry)) throw new InvalidOperationException($"Migration '{name}' was not found in code.");
            await Run(entry, up: false);
            await Repository.Table("migrations").Where("migration", name).Delete();
        }
        return targets;
    }

    /// <summary>Drop all tables on the default connection, then re-run all migrations.</summary>
    public async Task<List<string>> Fresh()
    {
        var db = databases.Context();
        await db.Database.OpenConnectionAsync();
        try { await db.Driver.DropAllTables(db.Database.GetDbConnection()); }
        finally { await db.Database.CloseConnectionAsync(); }
        return await Migrate();
    }

    public async Task<List<(string Name, int? Batch)>> Status()
    {
        await EnsureRepository();
        var ran = await Ran();
        return All().Select(e => (e.Name, ran.TryGetValue(e.Name, out var b) ? b : (int?)null)).ToList();
    }

    internal async Task<int> PendingCount()
    {
        var ran = await Ran();
        return All().Count(entry => !ran.ContainsKey(entry.Name));
    }

    async Task Run(Entry entry, bool up)
    {
        var migration = (Migration)Activator.CreateInstance(entry.Type)!;
        var db = databases.Context(migration.Connection);
        var connection = new DatabaseConnection(db);
        var operations = Schema.Record(db.Driver, connection.Quote, up ? migration.Up : migration.Down, db);
        await Execute(db, operations);
    }

    /// <summary>Run schema changes on the default connection without recording a migration (tests).</summary>
    internal Task Execute(Action migration)
    {
        var db = databases.Context();
        return Execute(db, Schema.Record(db.Driver, new DatabaseConnection(db).Quote, migration, db));
    }

    static async Task Execute(DotBlazeDbContext db, IReadOnlyList<MigrationOperation> operations)
    {
        if (operations.Count == 0) return;
        if (operations.OfType<SqliteRebuild>().Any())
        {
            await SqliteRebuild.Execute(db, operations);
            return;
        }
        var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations);
        await db.GetService<IMigrationCommandExecutor>().ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>());
    }

    async Task<Dictionary<string, int>> Ran() =>
        (await Repository.Table("migrations").Select("migration", "batch").Get())
        .ToDictionary(r => (string)r["migration"]!, r => Convert.ToInt32(r["batch"]));

    async Task EnsureRepository()
    {
        var repository = Repository;
        try
        {
            await repository.Table("migrations").Select("migration").WhereRaw("1 = 0").Get();
            return;
        }
        catch (DbException) { }

        var db = repository.Context;
        var operations = Schema.Record(db.Driver, repository.Quote, () => Schema.Create("migrations", t =>
        {
            t.Increments("id");
            t.String("migration");
            t.Integer("batch");
        }));
        await Execute(db, operations);
    }
}

/// <summary>Compare the EF model with the database schema: tables/columns used by the model that do not exist.</summary>
internal sealed class SchemaChecker(DatabaseManager databases, DatabaseConfig config)
{
    public async Task<List<string>> Problems()
    {
        var problems = new List<string>();
        foreach (var group in config.Models)
        {
            var db = databases.Context(group.Key);
            var connection = new DatabaseConnection(db);
            foreach (var entity in db.Model.GetEntityTypes())
            {
                if (entity.ClrType == typeof(JobRecord) || entity.ClrType == typeof(FailedJobRecord)) continue;
                var table = entity.GetTableName();
                if (table is null) continue;

                HashSet<string> columns;
                try
                {
                    columns = new(await connection.ColumnNames($"SELECT * FROM {connection.Quote(table)} WHERE 1 = 0"), StringComparer.OrdinalIgnoreCase);
                }
                catch (DbException)
                {
                    problems.Add($"[{group.Key}] table '{table}' ({entity.DisplayName()}) does not exist");
                    continue;
                }

                var store = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(table, entity.GetSchema());
                foreach (var prop in entity.GetProperties())
                {
                    var column = prop.GetColumnName(store);
                    if (column is not null && !columns.Contains(column))
                        problems.Add($"[{group.Key}] column '{table}.{column}' ({entity.DisplayName()}.{prop.Name}) does not exist");
                }
            }
        }
        return problems;
    }
}
