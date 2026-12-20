using System.IO.Compression;
using System.Security.Cryptography;

namespace DotBlaze.Backup;

public sealed record Receipt(string Id, string Sha256);

/// <summary>Keep the receipt separately from the private replica disk. Restore to a fresh directory only.</summary>
public static class Replica
{
    public static async Task<Receipt> Upload(string snapshot, IFilesystem destination)
    {
        Snapshot.Verify(snapshot);
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "archive.zip");
            ZipFile.CreateFromDirectory(snapshot, path);
            var id = Guid.NewGuid().ToString("N");
            await using var input = File.OpenRead(path);
            var digest = Convert.ToHexString(await SHA256.HashDataAsync(input));
            input.Position = 0;
            await destination.Put($"backups/{id}.zip", input);
            return new(id, digest);
        }
        finally { temp.Delete(true); }
    }

    public static async Task Restore(Receipt receipt, IFilesystem source, string emptyTarget)
    {
        if (!Guid.TryParseExact(receipt.Id, "N", out _)) throw new ArgumentException("Invalid backup id.");
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "archive.zip");
            await using var input = await source.ReadStream($"backups/{receipt.Id}.zip");
            await using (var file = File.Create(path))
            {
                await input.CopyToAsync(file);
                file.Position = 0;
                if (Convert.ToHexString(await SHA256.HashDataAsync(file)) != receipt.Sha256)
                    throw new InvalidDataException("Replica digest mismatch.");
            }
            var unpacked = Path.Combine(temp.FullName, "snapshot");
            ZipFile.ExtractToDirectory(path, unpacked);
            Snapshot.Restore(unpacked, emptyTarget);
        }
        finally { temp.Delete(true); }
    }
}
