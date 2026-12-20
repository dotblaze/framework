[assembly: DotBlaze.DotBlazePackage]
namespace DotBlaze.MediaLibrary;

[Migration("2026_12_22_000002_media")]
public sealed class MediaMigration : Migration
{
    public override void Up() => Schema.Create("private_media", t =>
    {
        t.Id(); t.String("tenant", 96); t.String("subject"); t.String("collection"); t.String("filename");
        t.String("location"); t.Integer("position"); t.String("thumbnail"); t.BigInteger("removed").Nullable();
    });
    public override void Down() => Schema.DropIfExists("private_media");
}

public sealed class Asset
{
    public long Id { get; set; }
    public string Subject { get; set; } = "";
    public string Filename { get; set; } = "";
    public string Location { get; set; } = "";
    public string Thumbnail { get; set; } = "";
}

public sealed class ThumbnailJob : Job, IShouldQueue
{
    public string Tenant { get; set; } = "";
    public string Disk { get; set; } = "";
    public long MediaId { get; set; }

    public override async Task Handle()
    {
        // A detached asset or a duplicate delivery is a successful no-op.
        if (!await DB.Table("private_media").Where("tenant", Tenant).Where("id", MediaId)
            .WhereNull("removed").Where("thumbnail", "pending").Exists()) return;
        await new Library(Tenant, Storage.Disk(Disk), _ => Task.FromResult(true)).Thumbnail(MediaId);
    }
}

public sealed class Library(string tenant, IFilesystem disk, Func<string, Task<bool>> canRead)
{
    TableQuery Rows() => DB.Table("private_media").Where("tenant", tenant);
    public async Task<long> Attach(string subject, string collection, string filename, Stream data, int position = 0,
        Func<long, Task>? enqueue = null)
    {
        var location = "media/" + Guid.NewGuid().ToString("N");
        long id = 0;
        await DB.Transaction(async () =>
        {
            DB.Connection().OnRollback(() => disk.Delete(location));
            await disk.Put(location, data);
            id = await DB.Table("private_media").InsertGetId(new { tenant, subject, collection, filename, location,
                position, thumbnail = enqueue == null ? "none" : "pending" });
            if (enqueue != null) await DB.AfterCommit(() => enqueue(id));
        });
        return id;
    }

    async Task<Asset> Resolve(long id)
    {
        var asset = await Rows().Where("id", id).WhereNull("removed").First<Asset>();
        return asset != null && await canRead(asset.Subject) ? asset : throw new AuthorizationException();
    }

    public async Task<Stream> Open(long id) => await disk.ReadStream((await Resolve(id)).Location);
    public Task<long> AttachImage(string subject, string collection, string filename, Stream input, int position = 0)
    {
        using var image = Image.Read(input);
        return Attach(subject, collection, filename, new MemoryStream(image.Optimize().Encode()), position, Thumbnail);
    }

    public static Task<long> QueueImage(string tenant, string diskName, string subject, string collection,
        string filename, Stream input, int position = 0)
    {
        using var image = Image.Read(input);
        return new Library(tenant, Storage.Disk(diskName), _ => Task.FromResult(false))
            .Attach(subject, collection, filename, new MemoryStream(image.Optimize().Encode()), position,
                async id => await new ThumbnailJob { Tenant = tenant, Disk = diskName, MediaId = id }.Dispatch());
    }

    public async Task<List<Asset>> List(string subject, string collection, int page = 1)
    {
        if (!await canRead(subject)) throw new AuthorizationException();
        if (page is < 1 or > 1000000) throw new ArgumentOutOfRangeException(nameof(page));
        return await Rows().Where("subject", subject).Where("collection", collection).WhereNull("removed")
            .OrderBy("position").OrderBy("id").ForPage(page, 50).Get<Asset>();
    }

    public Task Thumbnail(long id) => Convert(id, stream =>
    {
        using var image = Image.Read(stream);
        return Task.FromResult<Stream>(new MemoryStream(image.Resize(320, 320).Convert("webp").Optimize().Encode()));
    });

    public async Task<Stream> OpenThumbnail(long id)
    {
        var asset = await Resolve(id);
        if (asset.Thumbnail != "ready") throw new InvalidOperationException("Thumbnail unavailable.");
        return await disk.ReadStream(asset.Location + ".thumb");
    }

    public Task Convert(long id, Func<Stream, Task<Stream>> resize) => DB.Transaction(async () =>
    {
        var asset = await Resolve(id);
        if (asset.Thumbnail != "pending" || await Rows().Where("id", id).WhereNull("removed")
            .Where("thumbnail", "pending").Update(new { thumbnail = "processing" }) != 1) return;
        await using var input = await disk.ReadStream(asset.Location);
        await using var output = await resize(input);
        DB.Connection().OnRollback(() => disk.Delete(asset.Location + ".thumb"));
        await disk.Put(asset.Location + ".thumb", output);
        await Rows().Where("id", id).WhereNull("removed").Update(new { thumbnail = "ready" });
    });

    public Task Detach(string subject) => Rows().Where("subject", subject).WhereNull("removed")
        .Update(new { removed = DateTimeOffset.UtcNow.ToUnixTimeSeconds() });
    public async Task Purge(DateTimeOffset before)
    {
        foreach (var asset in await Rows().Where("removed", "<", before.ToUnixTimeSeconds()).Get<Asset>())
        {
            if (await DB.Table("private_media").Where("location", asset.Location).WhereNull("removed").Exists()) continue;
            await disk.Delete(asset.Location);
            await disk.Delete(asset.Location + ".thumb");
            await Rows().Where("id", asset.Id).Delete();
        }
    }
}
