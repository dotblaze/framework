using Microsoft.AspNetCore.Http;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Tenancy;

public interface ITenantOwned { long TenantId { get; set; } }

/// <summary>Positive tenant IDs in one database. Context is captured with queue payloads before model restoration.</summary>
public static class Tenant
{
    const string Slot = "dotblaze.tenant";
    public static long? Current => Context.Get<long?>(Slot);
    public static long Id => Current is > 0 and long id ? id : throw new AuthorizationException();
    public static string Scope => $"tenant:{Id}";

    public static void Enter(long id)
    {
        if (id <= 0 || Current is long prior && prior != id) throw new AuthorizationException();
        Context.Add(Slot, id);
    }

    public static async Task Run(long id, Func<Task> work)
    {
        using var scope = Context.Fork();
        Enter(id);
        await work();
    }

    public static void Protect<T>() where T : Model<T>, ITenantOwned, new()
    {
        Model<T>.AddGlobalScope("Tenant", m => m.TenantId == Id);
        Event.Listen<Creating<T>>(e =>
        {
            if (e.Model.TenantId != 0 && e.Model.TenantId != Id) throw new AuthorizationException();
            e.Model.TenantId = Id;
        });
        async Task Guard(T model)
        {
            if (model.TenantId != Id || await Model<T>.WithTrashed().AsNoTracking().Find(model.GetKey()!) is null)
                throw new AuthorizationException();
        }
        Event.Listen<Updating<T>>(e => Guard(e.Model));
        Event.Listen<Deleting<T>>(e => Guard(e.Model));
        Event.Listen<Restoring<T>>(e => Guard(e.Model));
    }

    public static Task<T?> Get<T>(string key) => Cache.Get<T>($"{Scope}:{key}");
    public static Task Put<T>(string key, T value, TimeSpan? ttl = null) => Cache.Put($"{Scope}:{key}", value, ttl);
    public static Task<bool> Forget(string key) => Cache.Forget($"{Scope}:{key}");
    public static IFilesystem Disk(string? disk = null) => new TenantDisk(Storage.Disk(disk), Id);

    sealed class TenantDisk(IFilesystem disk, long tenant) : IFilesystem
    {
        string Prefix => $"tenants/{tenant}/";
        string PathFor(string path)
        {
            if (Id != tenant || path.Contains('\\') || path.Contains(':') || path.Split('/').Any(p => p is "." or ".." or "" || p.Any(char.IsControl)))
                throw new ArgumentException("Invalid tenant path.");
            return Prefix + path;
        }
        public Task Put(string path, Stream content) => disk.Put(PathFor(path), content);
        public Task<Stream> ReadStream(string path) => disk.ReadStream(PathFor(path));
        public Task<bool> Exists(string path) => disk.Exists(PathFor(path));
        public Task Delete(string path) => disk.Delete(PathFor(path));
        public Task<long> Size(string path) => disk.Size(PathFor(path));
        public string Url(string path) => disk.Url(PathFor(path));
        public string TemporaryUrl(string path, TimeSpan expires) => disk.TemporaryUrl(PathFor(path), expires);
        public Task Copy(string from, string to) => disk.Copy(PathFor(from), PathFor(to));
        public Task Move(string from, string to) => disk.Move(PathFor(from), PathFor(to));
        public Task MakeDirectory(string directory) => disk.MakeDirectory(PathFor(directory));
        public Task DeleteDirectory(string directory) => disk.DeleteDirectory(PathFor(directory));
        public Task<DateTimeOffset> LastModified(string path) => disk.LastModified(PathFor(path));
        public Task<string> MimeType(string path) => disk.MimeType(PathFor(path));
        public Task<Visibility> GetVisibility(string path) => disk.GetVisibility(PathFor(path));
        public Task SetVisibility(string path, Visibility visibility) => disk.SetVisibility(PathFor(path), visibility);
        public Task<IReadOnlyList<string>> Files(string directory = "") => List(directory, disk.Files);
        public Task<IReadOnlyList<string>> AllFiles(string directory = "") => List(directory, disk.AllFiles);
        public Task<IReadOnlyList<string>> Directories(string directory = "") => List(directory, disk.Directories);
        public Task<IReadOnlyList<string>> AllDirectories(string directory = "") => List(directory, disk.AllDirectories);
        async Task<IReadOnlyList<string>> List(string directory, Func<string, Task<IReadOnlyList<string>>> list)
        {
            if (Id != tenant) throw new AuthorizationException();
            var paths = await list(directory == "" ? Prefix.TrimEnd('/') : PathFor(directory));
            return paths.Where(p => p.StartsWith(Prefix, StringComparison.Ordinal)).Select(p => p[Prefix.Length..]).ToArray();
        }
    }
}

/// <summary>Apply after auth and before controller binding. Membership is application-defined.</summary>
public abstract class TenantMiddleware : IRouteMiddleware
{
    protected abstract Task<bool> CanAccess(HttpContext request, long tenant);
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        if (!long.TryParse(context.Request.RouteValues["tenant"]?.ToString(), out var id) || id <= 0 || !await CanAccess(context, id))
            throw new AuthorizationException();
        await Tenant.Run(id, next);
    }
}
