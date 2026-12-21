using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DotBlaze.Scout;

internal static class RemoteIndex
{
    public static HttpClient ForIndex(HttpClient client)
    {
        if (client.BaseAddress is not { } url || url.AbsolutePath == "/" || !url.AbsolutePath.EndsWith('/') ||
            url.Query.Length > 0 || url.Fragment.Length > 0)
            throw new ArgumentException("Set BaseAddress to the index URL ending in a slash.", nameof(client));
        return client;
    }

    public static string Key(long tenant, long id) => FormattableString.Invariant($"{tenant}_{id}");

    // A string facet avoids rounding large tenant identifiers in JSON number implementations.
    public static string Scope(long tenant) => "t" + tenant.ToString(CultureInfo.InvariantCulture);

    public static long[] Ids(long tenant, IEnumerable<(string? Key, string? Scope)> hits)
    {
        var expected = Scope(tenant);
        var ids = new List<long>();
        foreach (var (key, scope) in hits)
        {
            if (scope != expected || key is null) continue;
            if (long.TryParse(key.AsSpan(key.IndexOf('_') + 1), NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var id) && key == Key(tenant, id)) ids.Add(id);
        }
        return ids.Distinct().ToArray();
    }

    public static async Task<JsonDocument> Read(HttpResponseMessage response, CancellationToken token = default)
    {
        response.EnsureSuccessStatusCode();
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
    }

    public static async Task Remove(HttpClient http, string path)
    {
        using var response = await http.DeleteAsync(path);
        if (response.StatusCode != HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
    }
}

/// <summary>Use a client rooted at /collections/{collection}/ with X-TYPESENSE-API-KEY.</summary>
public sealed class TypesenseIndex(HttpClient client) : IIndex
{
    readonly HttpClient http = RemoteIndex.ForIndex(client);

    public Task Save(Entry entry) => SaveBatch([entry], default);
    public Task Remove(long tenant, long id) => RemoteIndex.Remove(http, "documents/" + RemoteIndex.Key(tenant, id));

    public async Task SaveBatch(IReadOnlyList<Entry> batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (batch.Count == 0) return;
        var lines = batch.Select(e => JsonSerializer.Serialize(new
        {
            id = e.Key, tenant = RemoteIndex.Scope(e.Tenant), text = e.Text
        }));
        using var content = new StringContent(string.Join('\n', lines), System.Text.Encoding.UTF8, "text/plain");
        using var response = await http.PostAsync("documents/import?action=upsert", content, token);
        response.EnsureSuccessStatusCode();
        using var reader = new StringReader(await response.Content.ReadAsStringAsync(token));
        for (var i = 0; i < batch.Count; i++)
        {
            var line = reader.ReadLine() ?? throw new InvalidDataException("Missing Typesense import result.");
            using var result = JsonDocument.Parse(line);
            if (!result.RootElement.GetProperty("success").GetBoolean())
                throw new InvalidDataException($"Typesense rejected entry {i} in the batch.");
        }
        if (reader.ReadLine() != null) throw new InvalidDataException("Unexpected Typesense import result.");
    }

    public async Task<long[]> Match(long tenant, string text) => (await Query(tenant, text, null, default)).Ids;
    public async Task<SearchPage<long>> MatchPage(long tenant, string text, PageRequest page, CancellationToken token = default)
    {
        var (ids, total) = await Query(tenant, text, page, token);
        return new(ids, page.Number, page.Size, total);
    }
    async Task<(long[] Ids, long Total)> Query(long tenant, string text, PageRequest? page, CancellationToken token)
    {
        var filter = Uri.EscapeDataString("tenant:=" + RemoteIndex.Scope(tenant));
        var paging = page == null ? "" : $"&page={page.Number}&per_page={page.Size}";
        using var response = await http.GetAsync($"documents/search?q={Uri.EscapeDataString(text)}&query_by=text&filter_by={filter}&include_fields=id,tenant{paging}", token);
        using var data = await RemoteIndex.Read(response, token);
        var ids = RemoteIndex.Ids(tenant, data.RootElement.GetProperty("hits").EnumerateArray()
            .Select(hit => hit.GetProperty("document"))
            .Select(doc => (doc.GetProperty("id").GetString(), doc.GetProperty("tenant").GetString())));
        return (ids, page == null ? ids.Length : data.RootElement.GetProperty("found").GetInt64());
    }
}

/// <summary>Use a client rooted at /1/indexes/{index}/ with Algolia application and API key headers.</summary>
public sealed class AlgoliaIndex(HttpClient client) : IIndex
{
    readonly HttpClient http = RemoteIndex.ForIndex(client);

    public Task Save(Entry entry) => SaveBatch([entry], default);
    public Task Remove(long tenant, long id) => RemoteIndex.Remove(http, RemoteIndex.Key(tenant, id));

    public async Task SaveBatch(IReadOnlyList<Entry> batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (batch.Count == 0) return;
        var requests = batch.Select(e => new
        {
            action = "addObject",
            body = new { objectID = e.Key, tenant = RemoteIndex.Scope(e.Tenant), text = e.Text }
        });
        using var response = await http.PostAsJsonAsync("batch", new { requests }, token);
        using var data = await RemoteIndex.Read(response, token);
        var result = data.RootElement;
        if (!result.TryGetProperty("taskID", out var task) || task.ValueKind != JsonValueKind.Number ||
            !result.TryGetProperty("objectIDs", out var ids) || ids.ValueKind != JsonValueKind.Array ||
            ids.GetArrayLength() != batch.Count ||
            !ids.EnumerateArray().Select(id => id.GetString()).Order(StringComparer.Ordinal)
                .SequenceEqual(batch.Select(e => e.Key).Order(StringComparer.Ordinal)))
            throw new InvalidDataException("Algolia did not acknowledge all submitted records.");
    }

    public async Task<long[]> Match(long tenant, string text) => (await Query(tenant, text, null, default)).Ids;
    public async Task<SearchPage<long>> MatchPage(long tenant, string text, PageRequest page, CancellationToken token = default)
    {
        var (ids, total) = await Query(tenant, text, page, token);
        return new(ids, page.Number, page.Size, total);
    }
    async Task<(long[] Ids, long Total)> Query(long tenant, string text, PageRequest? page, CancellationToken token)
    {
        var request = new Dictionary<string, object>
        {
            ["query"] = text, ["filters"] = "tenant:" + RemoteIndex.Scope(tenant),
            ["attributesToRetrieve"] = new[] { "objectID", "tenant" }
        };
        if (page != null) { request["page"] = page.Number - 1; request["hitsPerPage"] = page.Size; }
        using var response = await http.PostAsJsonAsync("query", request, token);
        using var data = await RemoteIndex.Read(response, token);
        var ids = RemoteIndex.Ids(tenant, data.RootElement.GetProperty("hits").EnumerateArray()
            .Select(doc => (doc.GetProperty("objectID").GetString(), doc.GetProperty("tenant").GetString())));
        return (ids, page == null ? ids.Length : data.RootElement.GetProperty("nbHits").GetInt64());
    }
}
