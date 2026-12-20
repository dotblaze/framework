using System.Collections.Concurrent;
using System.Net.Http.Json;

namespace DotBlaze.Scout;

public sealed record Entry(long Id, long Tenant, string Text)
{
    public string Key => RemoteIndex.Key(Tenant, Id);
}

public interface IIndex
{
    Task Save(Entry entry);
    async Task SaveBatch(IReadOnlyList<Entry> batch, CancellationToken token)
    {
        foreach (var entry in batch)
        {
            token.ThrowIfCancellationRequested();
            await Save(entry);
        }
    }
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
    public Task Save(Entry entry) => SaveBatch([entry], default);
    public async Task SaveBatch(IReadOnlyList<Entry> batch, CancellationToken token)
    {
        using var response = await http.PostAsJsonAsync("documents?primaryKey=key", batch, token);
        response.EnsureSuccessStatusCode();
    }
    public async Task Remove(long tenant, long id)
    {
        using var response = await http.DeleteAsync("documents/" + RemoteIndex.Key(tenant, id));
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
    public Task Import(IAsyncEnumerable<Entry> entries) => Import(entries, 500);
    public async Task Import(IAsyncEnumerable<Entry> entries, int batchSize, CancellationToken token = default)
    {
        if (batchSize is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(batchSize));
        var batch = new List<Entry>(batchSize);
        async Task Flush()
        {
            var snapshot = batch.ToArray();
            batch.Clear();
            await DB.AfterCommit(() => index.SaveBatch(snapshot, token));
        }
        await foreach (var entry in entries.WithCancellation(token))
        {
            token.ThrowIfCancellationRequested();
            if (entry.Tenant != tenant) continue;
            batch.Add(entry);
            if (batch.Count == batchSize) await Flush();
        }
        if (batch.Count > 0) await Flush();
    }
    public async Task<IReadOnlyList<T>> Find(string query) => await reload(tenant, await index.Match(tenant, query));
}
