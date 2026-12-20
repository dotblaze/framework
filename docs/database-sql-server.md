# SQL Server driver

Connect a DotBlaze application to SQL Server, verify the active database with a native query and prove that a failed update rolls back.

[DotBlaze.Database.SqlServer](../src/DotBlaze.Database.SqlServer) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Database.SqlServer
```

The driver uses Microsoft.Data.SqlClient. It builds the server address from host and port and uses the database as the initial catalog. CI exercises SQL Server 2022.

In the application directory set the following process variables in PowerShell. Provide the password as `DB_PASSWORD` through your local secret configuration. Replace the example account and database with your own. Use a trusted local environment.

```powershell
$env:DB_CONNECTION = 'sqlsrv'
$env:DB_HOST = '127.0.0.1'
$env:DB_PORT = '1433'
$env:DB_DATABASE = 'dotblaze'
$env:DB_USERNAME = 'dotblaze'
if (!$env:DB_PASSWORD) { throw 'Configure DB_PASSWORD first' }
dotnet build
dotblaze migrate
dotblaze db:check
```

**Use a separate disposable database for tests.** `BlogApp` refreshes its schema and can drop existing tables. In a fresh PowerShell session at the repository root configure a dedicated test database and password. Never point these tests at a shared or production database. Run the test commands below in this same session.

```powershell
$env:DOTBLAZE_TEST_DB = 'sqlsrv'
$env:database__connections__sqlsrv__driver = 'sqlsrv'
$env:database__connections__sqlsrv__host = '127.0.0.1'
$env:database__connections__sqlsrv__port = '1433'
$env:database__connections__sqlsrv__database = 'dotblaze_test'
$env:database__connections__sqlsrv__username = 'dotblaze_test'
if (!$env:DB_TEST_PASSWORD) { throw 'Configure DB_TEST_PASSWORD first' }
$env:database__connections__sqlsrv__password = $env:DB_TEST_PASSWORD
```

<a name="usage"></a>

## Integration steps

1. Start with [the application database configuration](../templates/dotblaze-app/config/Database.cs). The connection key and the driver are both `sqlsrv`. Supplying `connection_string` overrides the individual connection fields.
2. Use a development database you can recreate. Review the migration plan, apply migrations and check model compatibility. The test below uses [Settings](settings.md) as a representative application table.
3. For a self-signed disposable development server only, set `database__connections__sqlsrv__trust_server_certificate=true` in the process environment. Keep validation enabled in deployments and configure the trusted certificate chain. The sample identity seed and increment are both one.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/DatabaseSqlServerGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Settings;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class DatabaseSqlServerGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        Assert.Equal("sqlsrv", DB.Connection().Dialect);
        var row = Assert.Single(await DB.Select("SELECT DB_NAME() AS db_name"));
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
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~DatabaseSqlServerGuideTest
```

The native query returns the connected database name. The first update commits 20. The second throws inside the transaction and a fresh read still returns 20. An SQLite fallback fails the explicit dialect assertion.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Drivers`. The linked declarations include implementation details and any additional members.

<a name="api-sqlserverdriver"></a>

### [`SqlServerDriver`](../src/DotBlaze.Database.SqlServer/SqlServerDriver.cs)

```text
void Configure(DbContextOptionsBuilder options, IConfigurationSection connection, string contentRoot)
void Identity(AddColumnOperation column)
Task DropAllTables(DbConnection connection)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **TLS certificate error.** Check the server name and trust chain. Do not copy a local trust override into deployment configuration.
- **Wrong dialect or missing driver.** Check that the package is referenced by the host, the configured driver matches the connection key and the test runner inherits the selected environment. Rebuild after changing references.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/ScoutDatabaseTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~ScoutDatabaseTest.Database_index
```

[Database](database.md) · [Migrations](migrations.md) · [Scout](scout.md)
