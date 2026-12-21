# Snapshots and restore checks

Create a SQLite snapshot and a copy of application files, restore into an empty destination and verify the data before considering a cutover.

[DotBlaze.Backup](../src/DotBlaze.Backup) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Backup
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Backup/DotBlaze.Backup.csproj
```

Use a separate archive location with restricted access. Restore outside the snapshot directory.

Snapshots preserve empty directories and include a file called `directories.json` in the integrity manifest. Verification compares that list to the stored directory tree. Older snapshots remain readable. Restoring an old snapshot without a file tree creates an empty `files/` directory. Subdirectories omitted by older writers cannot be recovered.

The fixture creates a temporary directory and an in-memory source. It deletes only its own temporary files at the end of the test.

<a name="usage"></a>

## Integration steps

1. Choose a consistent database and file snapshot boundary. Quiesce related writes if necessary. Keep archives outside the source tree.
2. Restore into a new staging location. Open the copied database independently and run domain checks. Compare a known attachment before switching traffic.
3. Run periodic recovery drills. For native dumps and replicas review [backend checks](../tests/SampleApp.Tests/BackendTest.cs) and [retention](../src/DotBlaze.Backup/Retention.cs). Preserve the last verified copy.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/BackupGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Backup;
using Microsoft.Data.Sqlite;

namespace SampleApp.Tests;

public sealed class BackupGuideTest
{
    sealed class Scratch : IDisposable
    {
        readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("dbz-ops-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(true);
    }

    [Fact]
    public void Exercise()
    {
        using var directory = new Scratch();
        var disk = Directory.CreateDirectory(Path.Combine(directory.Path, "disk")).FullName;
        File.WriteAllText(Path.Combine(disk, "hello"), "world");
        using var source = new SqliteConnection("Data Source=:memory:");
        source.Open();
        using var sql = source.CreateCommand();
        sql.CommandText = "create table sample (n int); insert into sample values (5)";
        sql.ExecuteNonQuery();
        var snapshot = Snapshot.Create(source, disk, Path.Combine(directory.Path, "archive"));
        var target = Path.Combine(directory.Path, "restored");
        Snapshot.Restore(snapshot, target);
        using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = Path.Combine(target, "data.db"), Pooling = false }.ToString());
        copy.Open();
        using var query = copy.CreateCommand();
        query.CommandText = "select n from sample";
        Assert.Equal(5L, query.ExecuteScalar());
        Assert.Equal("world", File.ReadAllText(Path.Combine(target, "files", "hello")));
        Assert.Throws<IOException>(() => Snapshot.Restore(snapshot, target));
        File.AppendAllText(Path.Combine(snapshot, "files", "hello"), "bad");
        Assert.Throws<InvalidDataException>(() => Snapshot.Restore(snapshot, target + "-other"));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~BackupGuideTest
```

The restored query returns 5 and the file contains world. A second restore to an existing directory fails. Tampering with the archived file causes integrity verification to fail.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Backup`. The linked declarations include implementation details and any additional members.

<a name="api-snapshot"></a>

### [`Snapshot`](../src/DotBlaze.Backup/Backup.cs)

```text
string Create(SqliteConnection source, string disk, string archive)
string FromDump(Stream dump, string disk, string archive)
void Verify(string snapshot)
void Restore(string snapshot, string emptyTarget)
```

<a name="api-backupcommand"></a>

### [`BackupCommand`](../src/DotBlaze.Backup/Commands.cs)

```text
Task<int> Handle()
```

<a name="api-restorecommand"></a>

### [`RestoreCommand`](../src/DotBlaze.Backup/Commands.cs)

```text
Task<int> Handle()
```

<a name="api-receipt"></a>

### [`Receipt`](../src/DotBlaze.Backup/Replica.cs)

```text
Receipt(string Id, string Sha256)
```

<a name="api-replica"></a>

### [`Replica`](../src/DotBlaze.Backup/Replica.cs)

```text
Task<Receipt> Upload(string snapshot, IFilesystem destination)
Task Restore(Receipt receipt, IFilesystem source, string emptyTarget)
```

<a name="api-backuphealth"></a>

### [`BackupHealth`](../src/DotBlaze.Backup/Retention.cs)

```text
BackupHealth(string Path, DateTime Created, bool Valid)
```

<a name="api-retention"></a>

### [`Retention`](../src/DotBlaze.Backup/Retention.cs)

```text
IEnumerable<BackupHealth> Inspect(string archive)
IReadOnlyList<string> Prune(string archive, int keep, bool apply = false)
```

<a name="api-backupstatuscommand"></a>

### [`BackupStatusCommand`](../src/DotBlaze.Backup/Retention.cs)

```text
Task<int> Handle()
```

<a name="api-retentioncommand"></a>

### [`RetentionCommand`](../src/DotBlaze.Backup/Retention.cs)

```text
Task<int> Handle()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Destination exists.** Choose another empty path and preserve the previous restore for investigation.
- **Integrity failure.** Stop the cutover. Keep the suspect archive unchanged and verify another independent copy. The local fixture does not validate cloud credentials.

<a name="verification"></a>

## Verification and related guides

The [replica checks](integration-checks.md#local) restore a SQLite row and a file from a local S3 emulator. The [AWS check](integration-checks.md#providers) requires a dedicated private bucket.

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Packages.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Restore_checks
```

[Filesystem](filesystem.md) · [S3 object storage](storage-s3.md) · [Database](database.md)
