using System.Collections.Concurrent;
using System.Net.Http.Json;

namespace DotBlaze.Scout;

public sealed record Entry(long Id, long Tenant, string Text)
{
    public string Key => $"{Tenant}_{Id}";
}

public interface IIndex
{
    Task Save(Entry entry);
    Task Remove(long tenant, long id);
    Task<long[]> Match(long tenant, string text);
}

public sealed class MemoryIndex : IIndex
{
    readonly ConcurrentDictionary<(long, long), Entry> entries = new();
    public Task Save(Entry entry) { entries[(entry.Tenant, entry.Id)] = entry; return Task.CompletedTask; }
    public Task Remove(long tenant, long id) { entries.TryRemove((tenant, id), out _); return Task.CompletedTask; }
    public Task<long[]> Match(long tenant, string text) => Task.FromResult(entries.Values
        .Where(e => e.Tenant == tenant && e.Text.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(e => e.Id).ToArray());
}

/// <summary>Point BaseAddress at an index with filterable tenant and primary key key.</summary>
public sealed class MeiliIndex(HttpClient http) : IIndex
{
    sealed record Results(Entry[] Hits);
    public async Task Save(Entry entry)
    {
        using var response = await http.PostAsJsonAsync("documents?primaryKey=key", new[] { entry });
        response.EnsureSuccessStatusCode();
    }
    public async Task Remove(long tenant, long id)
    {
        using var response = await http.DeleteAsync($"documents/{tenant}_{id}");
        response.EnsureSuccessStatusCode();
    }
    public async Task<long[]> Match(long tenant, string text)
    {
        using var response = await http.PostAsJsonAsync("search", new { q = text, filter = $"tenant = {tenant}" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Results>())!.Hits.Where(h => h.Tenant == tenant).Select(h => h.Id).ToArray();
    }
}

public sealed class Search<T>(IIndex index, long tenant, Func<long, long[], Task<IReadOnlyList<T>>> reload)
{
    public Task Sync(long id, string? text) => DB.AfterCommit(() =>
        text == null ? index.Remove(tenant, id) : index.Save(new(id, tenant, text)));
    public async Task Import(IAsyncEnumerable<Entry> entries)
    {
        await foreach (var entry in entries)
            if (entry.Tenant == tenant) await Sync(entry.Id, entry.Text);
    }
    public async Task<IReadOnlyList<T>> Find(string query) => await reload(tenant, await index.Match(tenant, query));
}
