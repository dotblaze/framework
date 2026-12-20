# Oracle Database driver

Connect a DotBlaze application to Oracle Database, verify the active service with a native query and prove that a failed update rolls back.

[DotBlaze.Database.Oracle](../src/DotBlaze.Database.Oracle) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Database.Oracle
```

The driver targets Oracle Database 19c or later with version 19 SQL compatibility. The connection uses host, listener port and service name.

In the application directory set the following process variables in PowerShell. Provide the password as `DB_PASSWORD` through your local secret configuration. Replace the example account and database with your own. Use a trusted local environment.

```powershell
$env:DB_CONNECTION = 'oracle'
$env:DB_HOST = '127.0.0.1'
$env:DB_PORT = '1521'
$env:DB_DATABASE = 'FREEPDB1'
$env:DB_USERNAME = 'dotblaze'
if (!$env:DB_PASSWORD) { throw 'Configure DB_PASSWORD first' }
dotnet build
dotblaze migrate
dotblaze db:check
```

**Use a separate disposable database for tests.** `BlogApp` refreshes its schema and can drop existing tables. In a fresh PowerShell session at the repository root configure a dedicated test schema and password. Never point these tests at a shared or production database. Run the test commands below in this same session.

```powershell
$env:DOTBLAZE_TEST_DB = 'oracle'
$env:database__connections__oracle__driver = 'oracle'
$env:database__connections__oracle__host = '127.0.0.1'
$env:database__connections__oracle__port = '1521'
$env:database__connections__oracle__database = 'FREEPDB1'
$env:database__connections__oracle__username = 'dotblaze_test'
if (!$env:DB_TEST_PASSWORD) { throw 'Configure DB_TEST_PASSWORD first' }
$env:database__connections__oracle__password = $env:DB_TEST_PASSWORD
```

<a name="usage"></a>

## Integration steps

1. Start with [the application database configuration](../templates/dotblaze-app/config/Database.cs). The connection key and the driver are both `oracle`. Supplying `connection_string` overrides the individual connection fields.
2. Use a development database you can recreate. Review the migration plan, apply migrations and check model compatibility. The test below uses [Settings](settings.md) as a representative application table.
3. Oracle represents an empty string as null. Verify empty-value handling with real rows, especially when distinguishing missing text from a supplied value. The driver maps DateOnly to DATE and unbounded strings to NCLOB.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/DatabaseOracleGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class DatabaseOracleGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        Assert.Equal("oracle", DB.Connection().Dialect);
        var row = Assert.Single(await DB.Select("SELECT SYS_CONTEXT('USERENV','SERVICE_NAME') AS db_name FROM dual"));
        Assert.False(string.IsNullOrWhiteSpace(Convert.ToString(row["db_name"])));
        var limit = new Setting<int>("limit", 10, scope: "demo");
        await limit.Set(20, 0);
        await Assert.ThrowsAsync<IOException>(() => DB.Transaction(async () =>
        {
            await limit.Set(30, 1);
            throw new IOException("Rollback probe");
        }));
        Assert.Equal(20, (await limit.ReadFresh()).Value);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~DatabaseOracleGuideTest
```

The native query returns the connected service name. The first update commits 20. The second throws inside the transaction and a fresh read still returns 20. An SQLite fallback fails the explicit dialect assertion.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Drivers`. The linked declarations include implementation details and any additional members.

<a name="api-oracledriver"></a>

### [`OracleDriver`](../src/DotBlaze.Database.Oracle/OracleDriver.cs)

```text
void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
void Identity(AddColumnOperation column)
void ConfigureColumn(AddColumnOperation column)
void ConfigureModel(ModelBuilder builder)
void ConfigureCommand(DbCommand command)
Task<long> InsertGetId(DbCommand command, string column)
string DropTableIfExists(string quotedTable)
Task DropAllTables(DbConnection connection)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Service not registered.** Use the listener service name rather than an account name. Connect to a dedicated pluggable database as an isolated application schema with sufficient quota.
- **Wrong dialect or missing driver.** Check that the package is referenced by the host, the configured driver matches the connection key and the test runner inherits the selected environment. Rebuild after changing references.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/ScoutDatabaseTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ScoutDatabaseTest.Database_index
```

[Database](database.md) · [Migrations](migrations.md) · [Scout](scout.md)
