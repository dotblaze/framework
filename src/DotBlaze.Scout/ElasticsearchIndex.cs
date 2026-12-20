using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace DotBlaze.Scout;

/// <summary>Use an Elasticsearch client rooted at /{index}/. Map tenant as keyword and text as text.</summary>
public class ElasticsearchIndex(HttpClient client) : IIndex
{
    readonly HttpClient http = RemoteIndex.ForIndex(client);

    public Task Save(Entry entry) => SaveBatch([entry], default);
    public Task Remove(long tenant, long id) => RemoteIndex.Remove(http, "_doc/" + RemoteIndex.Key(tenant, id));

    public async Task SaveBatch(IReadOnlyList<Entry> batch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (batch.Count == 0) return;
        var body = new StringBuilder();
        foreach (var entry in batch)
        {
            token.ThrowIfCancellationRequested();
            body.Append(JsonSerializer.Serialize(new { index = new { _id = entry.Key } })).Append('\n');
            body.Append(JsonSerializer.Serialize(new { tenant = RemoteIndex.Scope(entry.Tenant), text = entry.Text })).Append('\n');
        }
        using var content = new StringContent(body.ToString(), Encoding.UTF8, "application/x-ndjson");
        using var response = await http.PostAsync("_bulk", content, token);
        using var results = await RemoteIndex.Read(response, token);
        if (results.RootElement.GetProperty("errors").GetBoolean() ||
            results.RootElement.GetProperty("items").GetArrayLength() != batch.Count)
            throw new InvalidDataException("One or more search index writes failed or were unacknowledged.");
    }

    public async Task<long[]> Match(long tenant, string text)
    {
        var request = new
        {
            _source = new[] { "tenant" },
            query = new
            {
                @bool = new
                {
                    filter = new { term = new { tenant = RemoteIndex.Scope(tenant) } },
                    must = new { match = new { text } }
                }
            }
        };
        using var response = await http.PostAsJsonAsync("_search", request);
        using var data = await RemoteIndex.Read(response);
        var result = data.RootElement;
        if ((result.TryGetProperty("timed_out", out var timeout) && timeout.GetBoolean()) ||
            (result.TryGetProperty("_shards", out var shards) && shards.GetProperty("failed").GetInt32() > 0))
            throw new InvalidDataException("Search returned incomplete results.");
        return RemoteIndex.Ids(tenant, result.GetProperty("hits").GetProperty("hits").EnumerateArray()
            .Select(hit => (hit.GetProperty("_id").GetString(), hit.GetProperty("_source").GetProperty("tenant").GetString())));
    }
}

/// <summary>OpenSearch implements the same index-scoped bulk, search and document endpoints.</summary>
public sealed class OpenSearchIndex(HttpClient http) : ElasticsearchIndex(http);
