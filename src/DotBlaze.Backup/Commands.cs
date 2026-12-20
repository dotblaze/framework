using Microsoft.Data.Sqlite;

[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.Backup;

public sealed class BackupCommand : Command
{
    public override string Signature => "backup:snapshot {database} {disk} {archive}";
    public override async Task<int> Handle()
    {
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(Argument("database")!), Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        await source.OpenAsync(Stopping);
        Line(Snapshot.Create(source, Argument("disk")!, Argument("archive")!));
        return 0;
    }
}

public sealed class RestoreCommand : Command
{
    public override string Signature => "backup:restore {snapshot} {target}";
    public override Task<int> Handle()
    {
        Snapshot.Restore(Argument("snapshot")!, Argument("target")!);
        return Task.FromResult(0);
    }
}
