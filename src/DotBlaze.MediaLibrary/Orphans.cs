namespace DotBlaze.MediaLibrary;

/// <summary>Offline maintenance on a dedicated media disk shared by all tenants of one database.
/// Pause uploads during apply and pass only candidates from a prior dry run.</summary>
public static class Orphans
{
    public static async Task<string[]> Scan(IFilesystem disk)
    {
        List<string> paths = [];
        foreach (var path in await disk.Files("media"))
        {
            var original = path.EndsWith(".thumb", StringComparison.Ordinal) ? path[..^6] : path;
            if (!original.StartsWith("media/", StringComparison.Ordinal) || !Guid.TryParseExact(original[6..], "N", out _)) continue;
            if (!await DB.Table("private_media").Where("location", original).Exists()) paths.Add(path);
        }
        return paths.ToArray();
    }
    public static async Task Remove(IFilesystem disk, IEnumerable<string> approved)
    {
        foreach (var path in (await Scan(disk)).Intersect(approved, StringComparer.Ordinal))
            await disk.Delete(path);
    }
}
