using System.Collections.Concurrent;
using System.Net.Http.Json;

namespace DotBlaze.Scout;

public sealed record Entry(long Id, long Tenant, string Text)
{
    public string Key => RemoteIndex.Key(Tenant, Id);
}

public sealed record SearchPage<T>(IReadOnlyList<T> Items, int Page, int PerPage, long Total)
{
    public bool HasMore => (long)Page * PerPage < Total;
}

public sealed class PageRequest
{
    public int Number { get; }
    public int Size { get; }
    public int Offset => (Number - 1) * Size;

    public PageRequest(int number, int size)
    {
        if (size is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(size));
        if (number < 1 || (long)number * size > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(number));
        Number = number;
        Size = size;
    }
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
    async Task<SearchPage<long>> MatchPage(long tenant, string text, PageRequest page, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var ids = await Match(tenant, text);
        token.ThrowIfCancellationRequested();
        return new(ids.Skip(page.Offset).Take(page.Size).ToArray(), page.Number, page.Size, ids.Length);
    }
}

public sealed class MemoryIndex : IIndex
{
    readonly ConcurrentDictionary<(long, long), Entry> entries = new();
    public Task Save(Entry entry) { entries[(entry.Tenant, entry.Id)] = entry; return Task.CompletedTask; }
    public Task Remove(long tenant, long id) { entries.TryRemove((tenant, id), out _); return Task.CompletedTask; }
    public Task<long[]> Match(long tenant, string text) => Task.FromResult(entries.Values
        .Where(e => e.Tenant == tenant && e.Text.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(e => e.Id).Order().ToArray());
}

/// <summary>Point BaseAddress at an index with filterable tenant and primary key key.</summary>
public sealed class MeiliIndex(HttpClient http) : IIndex
{
    sealed record Results(Entry[] Hits, long? TotalHits);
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
    public async Task<long[]> Match(long tenant, string text) => (await Query(tenant, text, null, default)).Ids;
    public async Task<SearchPage<long>> MatchPage(long tenant, string text, PageRequest page, CancellationToken token = default)
    {
        var (ids, total) = await Query(tenant, text, page, token);
        return new(ids, page.Number, page.Size, total);
    }
    async Task<(long[] Ids, long Total)> Query(long tenant, string text, PageRequest? page, CancellationToken token)
    {
        var request = new Dictionary<string, object> { ["q"] = text, ["filter"] = $"tenant = {tenant}" };
        if (page != null) { request["page"] = page.Number; request["hitsPerPage"] = page.Size; }
        using var response = await http.PostAsJsonAsync("search", request, token);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<Results>(token) ?? throw new InvalidDataException("Missing search response.");
        var ids = result.Hits.Where(h => h.Tenant == tenant).Select(h => h.Id).Distinct().ToArray();
        return (ids, page == null ? ids.Length : result.TotalHits ?? throw new InvalidDataException("Missing totalHits."));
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

    public async Task<SearchPage<T>> Paginate(string query, int page = 1, int perPage = 20, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var result = await index.MatchPage(tenant, query, new PageRequest(page, perPage), token);
        token.ThrowIfCancellationRequested();
        var items = await reload(tenant, result.Items.ToArray());
        token.ThrowIfCancellationRequested();
        return new(items, page, perPage, result.Total);
    }
}
