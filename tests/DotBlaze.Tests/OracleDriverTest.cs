using System.Data.Common;
using DotBlaze.Drivers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Oracle.ManagedDataAccess.Client;

namespace DotBlaze.Tests;

[Collection("database")]
public class OracleDriverTest
{
    static DatabaseManager Manager(Dictionary<string, string?>? settings = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["database:default"] = "oracle",
            ["database:connections:oracle:driver"] = "oracle",
            ["database:connections:oracle:database"] = "FREEPDB1",
            ["database:connections:oracle:username"] = "app",
            ["database:connections:oracle:password"] = "test;password",
        };
        foreach (var (key, value) in settings ?? []) values[key] = value;
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new DatabaseManager(new DatabaseConfig(config, new HostingEnvironment { ContentRootPath = AppContext.BaseDirectory },
            new AppAssembly(typeof(OracleDriver).Assembly)));
    }

    [Fact]
    public async Task Driver_resolves_and_builds_connection_string_without_connecting()
    {
        await using var manager = Manager();
        var db = manager.Context();
        Assert.IsType<OracleDriver>(db.Driver);
        Assert.Equal("Oracle.EntityFrameworkCore", db.Database.ProviderName);
        var cs = new OracleConnectionStringBuilder(db.Database.GetConnectionString());
        Assert.Equal("127.0.0.1:1521/FREEPDB1", cs.DataSource);
        Assert.Equal("app", cs.UserID);
        Assert.Equal("test;password", cs.Password);
        Assert.Equal("oracle", new DatabaseConnection(db).Dialect);
        Assert.NotEmpty(db.Model.GetEntityTypes());
    }

    [Fact]
    public async Task Explicit_connection_string_overrides_individual_settings()
    {
        const string cs = "User Id=other;Password=test;Data Source=host:1522/service";
        await using var manager = Manager(new() { ["database:connections:oracle:connection_string"] = cs });
        Assert.Equal(cs, manager.Context().Database.GetConnectionString());
    }

    [Fact]
    public async Task Select_quotes_aliases_and_uses_offset_fetch_and_oracle_random()
    {
        await using var manager = Manager();
        var connection = new DatabaseConnection(manager.Context());
        var (sql, bindings) = connection.Table("posts as p").Select("p.id as key", "p.title")
            .Join("users as u", "u.id", "=", "p.user_id").Where("p.title", "O'Reilly")
            .OrderBy("p.id").ForPage(2, 10).ToSql();
        Assert.Equal("SELECT \"p\".\"id\" AS \"key\", \"p\".\"title\" FROM \"posts\" \"p\" INNER JOIN \"users\" \"u\" ON \"u\".\"id\" = \"p\".\"user_id\" WHERE \"p\".\"title\" = {0} ORDER BY \"p\".\"id\" ASC OFFSET 10 ROWS FETCH NEXT 10 ROWS ONLY", sql);
        Assert.Equal(new object?[] { "O'Reilly" }, bindings);
        Assert.EndsWith("OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY", connection.Table("posts").Limit(1).ToSql().Sql);
        Assert.EndsWith("OFFSET 4 ROWS", connection.Table("posts").Offset(4).ToSql().Sql);
        Assert.EndsWith("ORDER BY DBMS_RANDOM.VALUE", connection.Table("posts").InRandomOrder().ToSql().Sql);
    }

    [Fact]
    public async Task Commands_bind_by_name_with_provider_placeholders_and_numeric_booleans()
    {
        await using var manager = Manager();
        var connection = new DatabaseConnection(manager.Context());
        // Inspect the actual command without needing an Oracle listener.
        var create = typeof(DatabaseConnection).GetMethod("Command", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        using var command = (OracleCommand)create.Invoke(connection, ["SELECT {1}, {0}, {1} FROM DUAL", new object?[] { true, "value" }])!;
        Assert.True(command.BindByName);
        Assert.Equal("SELECT :p1, :p0, :p1 FROM DUAL", command.CommandText);
        Assert.Equal(1, command.Parameters[0].Value);
        Assert.Equal("value", command.Parameters[1].Value);
    }

    [Fact]
    public async Task Inserts_and_merges_keep_values_bound()
    {
        await using var manager = Manager();
        var table = new DatabaseConnection(manager.Context()).Table("posts");
        var rows = new List<Dictionary<string, object?>> { new() { ["title"] = "one" }, new() { ["title"] = "two" } };
        var (sql, bindings) = table.InsertSql(rows);
        Assert.Equal("BEGIN INSERT INTO \"posts\" (\"title\") VALUES ({0}); INSERT INTO \"posts\" (\"title\") VALUES ({1}); END;", sql);
        Assert.Equal(new object?[] { "one", "two" }, bindings);
        Assert.Equal("INSERT INTO \"posts\" (\"title\") VALUES ({0})", table.InsertSql([rows[0]]).Sql);

        (sql, bindings) = table.UpsertSql(new[] { new { id = 1, title = "one" }, new { id = 2, title = "two" } }, ["id"]);
        Assert.Equal("MERGE INTO \"posts\" target USING (SELECT {0} \"id\", {1} \"title\" FROM DUAL UNION ALL SELECT {2} \"id\", {3} \"title\" FROM DUAL) source ON (target.\"id\" = source.\"id\") WHEN MATCHED THEN UPDATE SET target.\"title\" = source.\"title\" WHEN NOT MATCHED THEN INSERT (\"id\", \"title\") VALUES (source.\"id\", source.\"title\")", sql);
        Assert.Equal(new object?[] { 1, "one", 2, "two" }, bindings);
        Assert.DoesNotContain("WHEN MATCHED", table.UpsertSql(new { id = 1 }, ["id"]).Sql);
        Assert.Throws<ArgumentException>(() => table.UpsertSql(new { id = 1 }, []));
        Assert.Throws<ArgumentException>(() => table.UpsertSql(new { id = 1 }, ["id"], ["id"]));
    }

    [OracleIntegrationFact]
    public async Task Live_crud_identity_upsert_transactions_and_schema()
    {
        await using var manager = Manager(new()
        {
            ["database:connections:oracle:connection_string"] = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_ORACLE_CONNECTION_STRING"),
        });
        var db = manager.Context();
        var connection = new DatabaseConnection(db);
        var table = "dbz_test_" + Guid.NewGuid().ToString("N")[..16];
        var created = false;
        try
        {
            var operations = Schema.Record(db.Driver, connection.Quote, () => Schema.Create(table, t =>
            {
                t.Id();
                t.String("title").Unique();
                t.Boolean("active").Default(true);
                t.Text("body").Nullable();
            }));
            var commands = db.GetService<IMigrationsSqlGenerator>().Generate(operations);
            await db.GetService<IMigrationCommandExecutor>().ExecuteNonQueryAsync(commands, db.GetService<IRelationalConnection>());
            created = true;
            var id = await connection.Table(table).InsertGetId(new { title = "first", active = true });
            Assert.True(id > 0);
            Assert.Equal("first", (await connection.Table(table).Find(id))!["title"]);
            Assert.Equal(2, await connection.Table(table).Insert(new[] { new { title = "second" }, new { title = "third" } }));
            Assert.Equal(3, (await connection.Table(table).Pluck("id")).Distinct().Count());
            Assert.Single(await connection.Table(table + " as p").Select("p.id").OrderBy("p.id").ForPage(2, 2).Get());
            await connection.Table(table).Upsert(new[] { new { title = "first", active = false }, new { title = "fourth", active = true } }, ["title"]);
            Assert.Equal(0, Convert.ToInt32(await connection.Table(table).Where("id", id).Value("active")));
            Assert.Equal(4, await connection.Table(table).Count());
            await Assert.ThrowsAsync<InvalidOperationException>(() => connection.Transaction(async () =>
            {
                await connection.Table(table).Insert(new { title = "rolled back" });
                throw new InvalidOperationException("rollback");
            }));
            Assert.False(await connection.Table(table).Where("title", "rolled back").Exists());
            Assert.Equal(1, await connection.Table(table).Where("id", id).Update(new { title = "updated" }));
            Assert.Equal(1, await connection.Table(table).Where("id", id).Delete());
        }
        finally
        {
            if (created)
            {
                var drop = db.Driver.DropTableIfExists(connection.Quote(table));
                await connection.Statement(drop);
                await connection.Statement(drop); // Missing tables are ignored, other Oracle errors are not.
            }
        }
    }

    sealed class OracleIntegrationFactAttribute : FactAttribute
    {
        public OracleIntegrationFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOTBLAZE_TEST_ORACLE_CONNECTION_STRING")))
                Skip = "Set DOTBLAZE_TEST_ORACLE_CONNECTION_STRING to run against an Oracle test schema.";
        }
    }

    [Fact]
    public async Task Schema_generates_identity_and_19c_types_and_safe_conditional_drop()
    {
        await using var manager = Manager();
        var db = manager.Context();
        var operations = Schema.Record(db.Driver, new DatabaseConnection(db).Quote, () =>
        {
            Schema.Create("posts", t =>
            {
                t.Id();
                t.String("title").Index();
                t.Boolean("active").Default(true);
                t.Decimal("price", 10, 2);
                t.Text("body").Nullable();
                t.Timestamps();
            });
            Schema.DropIfExists("old'posts");
        });
        var sql = string.Join("\n", db.GetService<IMigrationsSqlGenerator>().Generate(operations).Select(c => c.CommandText));
        Assert.Contains("GENERATED BY DEFAULT ON NULL AS IDENTITY", sql);
        Assert.Contains("NUMBER(1)", sql);
        Assert.Contains("NVARCHAR2(255)", sql);
        Assert.Contains("NCLOB", sql);
        Assert.Contains("old''posts", sql);
        Assert.Contains("IF SQLCODE != -942 THEN RAISE", sql);
    }
}
