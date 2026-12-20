namespace DotBlaze.Backup;

public sealed record BackupHealth(string Path, DateTime Created, bool Valid);

public static class Retention
{
    public static IEnumerable<BackupHealth> Inspect(string archive)
    {
        foreach (var path in Directory.EnumerateDirectories(archive))
        {
            if (!Guid.TryParseExact(Path.GetFileName(path), "N", out _) || new DirectoryInfo(path).LinkTarget != null) continue;
            var manifest = Path.Combine(path, "manifest.json");
            bool valid;
            try { Snapshot.Verify(path); valid = true; }
            catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException) { valid = false; }
            yield return new(path, File.GetLastWriteTimeUtc(manifest), valid);
        }
    }

    // Only expire verified snapshots, preserving at least one known good copy and leaving damaged ones for inspection.
    public static IReadOnlyList<string> Prune(string archive, int keep, bool apply = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
        var expired = Inspect(archive).Where(x => x.Valid).OrderByDescending(x => x.Created).ThenBy(x => x.Path)
            .Skip(keep).Select(x => x.Path).ToArray();
        if (apply)
            foreach (var path in expired)
            {
                Snapshot.Verify(path);
                Directory.Delete(path, recursive: true);
            }
        return expired;
    }
}

public sealed class BackupStatusCommand : Command
{
    public override string Signature => "backup:status {archive} {--hours=24}";
    public override Task<int> Handle()
    {
        if (!int.TryParse(Option("hours"), out var hours) || hours is < 1 or > 87600) return Task.FromResult(1);
        var copies = Retention.Inspect(Argument("archive")!).OrderByDescending(c => c.Created).ToList();
        foreach (var copy in copies) Line($"{copy.Created:O} {(copy.Valid ? "ok" : "invalid")} {copy.Path}");
        return Task.FromResult(copies.Count > 0 && copies.All(c => c.Valid) &&
            copies[0].Created >= DateTime.UtcNow.AddHours(-hours) ? 0 : 1);
    }
}

public sealed class RetentionCommand : Command
{
    public override string Signature => "backup:prune {archive} {--keep=7} {--apply}";
    public override Task<int> Handle()
    {
        if (!int.TryParse(Option("keep"), out var keep) || keep < 1) return Task.FromResult(1);
        foreach (var path in Retention.Prune(Argument("archive")!, keep, Flag("apply"))) Line(path);
        return Task.FromResult(0);
    }
}
