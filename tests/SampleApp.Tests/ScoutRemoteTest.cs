using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DotBlaze.Scout;

namespace SampleApp.Tests;

public sealed class ScoutRemoteTest
{
    sealed class Transport(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request);
    }

    static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    static IIndex Driver(string service, HttpClient client) => service switch
    {
        "typesense" => new TypesenseIndex(client),
        "algolia" => new AlgoliaIndex(client),
        "elasticsearch" => new ElasticsearchIndex(client),
        "opensearch" => new OpenSearchIndex(client),
        _ => throw new ArgumentOutOfRangeException(nameof(service))
    };

    [Theory]
    [InlineData("typesense", "documents/")]
    [InlineData("algolia", "")]
    [InlineData("elasticsearch", "_doc/")]
    [InlineData("opensearch", "_doc/")]
    public async Task Scoped_requests_verify_both_identifiers_and_preserve_rank(string service, string deletePrefix)
    {
        const string term = "milk & café\n\"&filter_by=tenant:=t9";
        var step = 0;
        using var http = new HttpClient(new Transport(async request =>
        {
            var url = request.RequestUri!;
            var content = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
            switch (++step)
            {
                case 1:
                    Assert.Equal(HttpMethod.Post, request.Method);
                    if (service == "typesense")
                    {
                        Assert.Equal("/notes/documents/import?action=upsert", url.PathAndQuery);
                        var lines = content.Split('\n');
                        Assert.Equal(2, lines.Length);
                        using var first = JsonDocument.Parse(lines[0]);
                        Assert.Equal("1_7", first.RootElement.GetProperty("id").GetString());
                        Assert.Equal(term, first.RootElement.GetProperty("text").GetString());
                        return Reply("{\"success\":true}\n{\"success\":true}");
                    }
                    if (service == "algolia")
                    {
                        Assert.Equal("/notes/batch", url.AbsolutePath);
                        using var data = JsonDocument.Parse(content);
                        var requests = data.RootElement.GetProperty("requests");
                        Assert.Equal(2, requests.GetArrayLength());
                        Assert.Equal("addObject", requests[0].GetProperty("action").GetString());
                        Assert.Equal("1_7", requests[0].GetProperty("body").GetProperty("objectID").GetString());
                        Assert.Equal("t1", requests[0].GetProperty("body").GetProperty("tenant").GetString());
                        Assert.Equal(term, requests[0].GetProperty("body").GetProperty("text").GetString());
                        return Reply("""{"taskID":1,"objectIDs":["1_7","1_3"]}""");
                    }
                    Assert.Equal("/notes/_bulk", url.AbsolutePath);
                    Assert.Equal("application/x-ndjson", request.Content!.Headers.ContentType!.MediaType);
                    var rows = content.Split('\n');
                    Assert.Equal(5, rows.Length);
                    Assert.Empty(rows[^1]);
                    Assert.Contains("1_7", rows[0]);
                    using (var doc = JsonDocument.Parse(rows[1]))
                        Assert.Equal(term, doc.RootElement.GetProperty("text").GetString());
                    return Reply("""{"errors":false,"items":[{},{}]}""");
                case 2:
                {
                    var hits = new[] { ("1_7", "t1"), ("9_2", "t1"), ("1_8", "t9"), ("1_3", "t1") };
                    if (service == "typesense")
                    {
                        Assert.Equal("/notes/documents/search", url.AbsolutePath);
                        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);
                        Assert.Equal(term, query["q"].ToString());
                        Assert.Equal("tenant:=t1", query["filter_by"].ToString());
                        return Reply(JsonSerializer.Serialize(new { hits = hits.Select(h => new { document = new { id = h.Item1, tenant = h.Item2 } }) }));
                    }
                    using var json = JsonDocument.Parse(content);
                    if (service == "algolia")
                    {
                        Assert.Equal("/notes/query", url.AbsolutePath);
                        Assert.Equal("tenant:t1", json.RootElement.GetProperty("filters").GetString());
                        Assert.Equal(term, json.RootElement.GetProperty("query").GetString());
                        return Reply(JsonSerializer.Serialize(new { hits = hits.Select(h => new { objectID = h.Item1, tenant = h.Item2 }) }));
                    }
                    Assert.Equal("/notes/_search", url.AbsolutePath);
                    var clauses = json.RootElement.GetProperty("query").GetProperty("bool");
                    Assert.Equal("t1", clauses.GetProperty("filter").GetProperty("term").GetProperty("tenant").GetString());
                    Assert.Equal(term, clauses.GetProperty("must").GetProperty("match").GetProperty("text").GetString());
                    return Reply(JsonSerializer.Serialize(new { hits = new { hits = hits.Select(h => new { _id = h.Item1, _source = new { tenant = h.Item2 } }) } }));
                }
                default:
                    Assert.Equal(HttpMethod.Delete, request.Method);
                    Assert.Equal("/notes/" + deletePrefix + "1_7", url.AbsolutePath);
                    return new(HttpStatusCode.NotFound);
            }
        })) { BaseAddress = new("https://example.test/notes/") };
        var index = Driver(service, http);
        await index.SaveBatch([new(7, 1, term), new(3, 1, "milk")], default);
        Assert.Equal(new long[] { 7, 3 }, await index.Match(1, term));
        await index.Remove(1, 7);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => index.SaveBatch([new(1, 1, term)], new(true)));
        Assert.Equal(3, step);
    }

    [Theory]
    [InlineData("typesense", "{\"success\":true}\n{\"success\":false,\"document\":\"private\"}")]
    [InlineData("typesense", "{\"success\":true}")]
    [InlineData("algolia", "{\"objectIDs\":[\"1_1\",\"1_2\"]}")]
    [InlineData("algolia", "{\"taskID\":42,\"objectIDs\":[\"1_1\"]}")]
    [InlineData("algolia", "{\"taskID\":42,\"objectIDs\":[\"1_1\",\"2_2\"]}")]
    [InlineData("elasticsearch", "{\"errors\":true}")]
    [InlineData("opensearch", "{\"errors\":false,\"items\":[]}")]
    public async Task Incomplete_writes_fail_even_on_http_success(string service, string response)
    {
        using var http = new HttpClient(new Transport(_ => Task.FromResult(Reply(response)))) { BaseAddress = new("https://example.test/notes/") };
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Driver(service, http).SaveBatch([new(1, 1, "private"), new(2, 1, "private")], default));
        Assert.DoesNotContain("private", error.Message);
    }

    [Theory]
    [InlineData("typesense")]
    [InlineData("algolia")]
    [InlineData("elasticsearch")]
    [InlineData("opensearch")]
    public async Task Provider_failures_are_not_empty_results(string service)
    {
        using var http = new HttpClient(new Transport(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))))
            { BaseAddress = new("https://example.test/notes/") };
        var index = Driver(service, http);
        await Assert.ThrowsAsync<HttpRequestException>(() => index.Save(new(1, 1, "text")));
        await Assert.ThrowsAsync<HttpRequestException>(() => index.Match(1, "text"));
        await Assert.ThrowsAsync<HttpRequestException>(() => index.Remove(1, 1));
    }

    [Theory]
    [InlineData("https://example.test/")]
    [InlineData("https://example.test/notes")]
    public void Refuses_urls_that_would_send_writes_to_the_service_root(string address)
    {
        using var http = new HttpClient { BaseAddress = new(address) };
        Assert.Throws<ArgumentException>(() => new ElasticsearchIndex(http));
    }

    sealed class LocalFactAttribute(string variable) : FactAttribute
    {
        public override string? Skip { get; set; } = Environment.GetEnvironmentVariable(variable) == null
            ? $"Set {variable} to a disposable loopback service." : null;
    }

    [LocalFact("DBZ_TYPESENSE_URL")]
    public Task Typesense_local() => Local("typesense");

    [LocalFact("DBZ_ELASTICSEARCH_URL")]
    public Task Elasticsearch_local() => Local("elasticsearch");

    [LocalFact("DBZ_OPENSEARCH_URL")]
    public Task OpenSearch_local() => Local("opensearch");

    static async Task Local(string service)
    {
        var root = new Uri(Environment.GetEnvironmentVariable($"DBZ_{service.ToUpperInvariant()}_URL")!);
        Assert.True(root.IsLoopback);
        var name = "scout" + Guid.NewGuid().ToString("N");
        var typesense = service == "typesense";
        var path = typesense ? "collections/" + name : name;
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { BaseAddress = new(root, path + "/") };
        if (typesense) http.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", Environment.GetEnvironmentVariable("DBZ_TYPESENSE_KEY")!);
        using var create = typesense
            ? await http.PostAsJsonAsync("/collections", new
            {
                name, fields = new object[] { new { name = "tenant", type = "string", facet = true }, new { name = "text", type = "string" } }
            })
            : await http.PutAsJsonAsync("/" + name, new
            {
                mappings = new { properties = new { tenant = new { type = "keyword" }, text = new { type = "text" } } }
            });
        create.EnsureSuccessStatusCode();
        async Task Refresh()
        {
            if (typesense) return;
            using var response = await http.PostAsync("_refresh", null);
            response.EnsureSuccessStatusCode();
        }
        try
        {
            var index = Driver(service, http);
            await index.SaveBatch([new(1, 1, "Invoice"), new(1, 2, "Invoice"), new(2, 1, "Catalog")], default);
            await Refresh();
            Assert.Equal(1L, Assert.Single(await index.Match(1, "Invoice")));
            await index.Save(new(1, 1, "Updated"));
            await Refresh();
            Assert.Empty(await index.Match(1, "Invoice"));
            Assert.Equal(1L, Assert.Single(await index.Match(1, "Updated")));
            await index.Remove(1, 1);
            await Refresh();
            Assert.Empty(await index.Match(1, "Updated"));
            Assert.Equal(1L, Assert.Single(await index.Match(2, "Invoice")));
        }
        finally
        {
            using var delete = await http.DeleteAsync("/" + path);
            delete.EnsureSuccessStatusCode();
        }
    }
}
