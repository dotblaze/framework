using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;

namespace DotBlaze.Backup;

/// <summary>Offline local snapshots. Quiesce file writers before creating a snapshot.</summary>
public static class Snapshot
{
    static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static readonly EnumerationOptions Tree = new()
        { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };

    static string[] Files(string root) => Directory.GetFiles(root, "*", Tree);

    static IEnumerable<string> Directories(string root) => Directory.EnumerateDirectories(root, "*", Tree)
        .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'));

    static void EnsureSeparate(string source, string target)
    {
        var relative = Path.GetRelativePath(source, target);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Choose a target outside the source directory.");
    }

    static void Copy(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var directory in Directories(source))
            Directory.CreateDirectory(Path.Combine(target, directory));
        foreach (var file in Files(source))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
    }

    public static string Create(SqliteConnection source, string disk, string archive) =>
        CreateSnapshot(disk, archive, path =>
        {
            using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            copy.Open();
            source.BackupDatabase(copy);
        });

    public static string FromDump(Stream dump, string disk, string archive) =>
        CreateSnapshot(disk, archive, path =>
        {
            using var output = File.Create(path);
            dump.CopyTo(output);
            if (output.Length == 0) throw new InvalidDataException("Empty database dump.");
        }, "database.dump");

    static string CreateSnapshot(string disk, string archive, Action<string> export, string filename = "data.db")
    {
        var dest = Path.Combine(archive, Guid.NewGuid().ToString("N"));
        EnsureSeparate(disk, dest);
        Directory.CreateDirectory(dest);
        export(Path.Combine(dest, filename));
        Copy(disk, Path.Combine(dest, "files"));
        File.WriteAllText(Path.Combine(dest, "directories.json"), JsonSerializer.Serialize(Directories(dest).Order(StringComparer.Ordinal)));
        var hashes = Files(dest).ToDictionary(file => Path.GetRelativePath(dest, file), Digest);
        File.WriteAllText(Path.Combine(dest, "manifest.json"), JsonSerializer.Serialize(hashes));
        return dest;
    }

    public static void Verify(string snapshot)
    {
        if (new DirectoryInfo(snapshot).Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            Directory.EnumerateFileSystemEntries(snapshot, "*", new EnumerationOptions
                { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
                .Any(p => File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)))
            throw new InvalidDataException("Links are not supported in snapshots.");
        var manifest = Path.Combine(snapshot, "manifest.json");
        var expected = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifest)) ?? throw new InvalidDataException("Missing manifest.");
        var files = Files(snapshot).Where(f => f != manifest).ToArray();
        if (expected.ContainsKey("data.db") == expected.ContainsKey("database.dump") || files.Length != expected.Count ||
            files.Any(f => expected.GetValueOrDefault(Path.GetRelativePath(snapshot, f)) != Digest(f)))
            throw new InvalidDataException("Snapshot integrity check failed.");
        // Older snapshots have only the file manifest. Never create paths from metadata.
        if (expected.ContainsKey("directories.json"))
        {
            var paths = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(snapshot, "directories.json")));
            if (paths == null || !Directories(snapshot).Order(StringComparer.Ordinal).SequenceEqual(paths))
                throw new InvalidDataException("Snapshot directory check failed.");
        }
    }

    public static void Restore(string snapshot, string emptyTarget)
    {
        if (Directory.Exists(emptyTarget) || File.Exists(emptyTarget)) throw new IOException("Choose a fresh restore target.");
        EnsureSeparate(snapshot, emptyTarget);
        Verify(snapshot);
        var staging = emptyTarget + "." + Guid.NewGuid().ToString("N");
        Copy(snapshot, staging);
        Directory.CreateDirectory(Path.Combine(staging, "files"));
        Directory.Move(staging, emptyTarget);
    }
}
