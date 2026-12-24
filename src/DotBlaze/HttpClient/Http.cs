using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace DotBlaze;

/// <summary>Laravel-style HTTP client on top of IHttpClientFactory.</summary>
public static class Http
{
    public static PendingRequest New() => new(Facade.Resolve<IHttpClientFactory>().CreateClient("dotblaze"));

    public static PendingRequest WithToken(string token, string type = "Bearer") => New().WithToken(token, type);
    public static PendingRequest WithBasicAuth(string username, string password) => New().WithBasicAuth(username, password);
    public static PendingRequest WithQueryParameters(object query) => New().WithQueryParameters(query);
    public static PendingRequest Attach(string name, byte[] contents, string? filename = null, string? contentType = null) => New().Attach(name, contents, filename, contentType);
    public static PendingRequest Attach(string name, string contents, string? filename = null, string? contentType = null) => New().Attach(name, contents, filename, contentType);
    public static PendingRequest WithHeaders(object headers) => New().WithHeaders(headers);
    public static PendingRequest BaseUrl(string url) => New().BaseUrl(url);
    public static PendingRequest Timeout(int seconds) => New().Timeout(seconds);
    public static PendingRequest Retry(int times, int sleepMilliseconds = 0) => New().Retry(times, sleepMilliseconds);
    public static PendingRequest AsForm() => New().AsForm();
    public static PendingRequest AcceptJson() => New().AcceptJson();

    public static Task<HttpResponse> Get(string url, object? query = null) => New().Get(url, query);
    public static Task<HttpResponse> Post(string url, object? data = null) => New().Post(url, data);
    public static Task<HttpResponse> Put(string url, object? data = null) => New().Put(url, data);
    public static Task<HttpResponse> Patch(string url, object? data = null) => New().Patch(url, data);
    public static Task<HttpResponse> Delete(string url, object? data = null) => New().Delete(url, data);

    /// <summary>
    /// Send several requests at the same time and wait for all of them:
    /// <c>await Http.Pool(pool => [pool.Get("https://a.test"), pool.As("b").Get("https://b.test")])</c>.
    /// A connection error or timeout does not affect the other requests, see <see cref="HttpPoolResponses"/>.
    /// </summary>
    /// <param name="concurrency">At most this many requests at a time; null = no limit.</param>
    public static Task<HttpPoolResponses> Pool(Func<HttpPool, IEnumerable<Task<HttpResponse>>> requests, int? concurrency = null) =>
        new HttpPool(concurrency).Send(requests);

    /// <summary>Fake responses per URL pattern ("api.example.com/*", "*"). Unmatched URLs get an empty 200.</summary>
    public static HttpFake Fake(Dictionary<string, FakeResponse>? stubs = null)
    {
        var fake = new HttpFake(stubs ?? []);
        Facade.Swap<IHttpClientFactory>(fake);
        return fake;
    }

    /// <summary>Fail a request whose URL matches no pattern, instead of answering it with an empty 200. Starts a fake if there is none.</summary>
    public static HttpFake PreventStrayRequests() => (Facade.Resolve<IHttpClientFactory>() as HttpFake ?? Fake()).PreventStrayRequests();

    /// <summary>A different response for every request to a pattern: <c>Http.Sequence().PushStatus(500).Push(new { ok = true })</c>.</summary>
    public static FakeSequence Sequence() => new();

    public static FakeResponse Response(object? body = null, int status = 200, object? headers = null) => new(body, status, headers);

    public static void AssertSent(Func<RecordedRequest, bool> predicate) => CurrentFake.AssertSent(predicate);
    public static void AssertNotSent(Func<RecordedRequest, bool> predicate) => CurrentFake.AssertNotSent(predicate);
    public static void AssertSentCount(int count) => CurrentFake.AssertSentCount(count);
    public static void AssertNothingSent() => CurrentFake.AssertSentCount(0);

    static HttpFake CurrentFake => Facade.Resolve<IHttpClientFactory>() as HttpFake
        ?? throw new InvalidOperationException("Call Http.Fake() first.");
}

public sealed class PendingRequest(HttpClient client)
{
    internal PendingRequest(HttpClient client, HttpPool pool, string? name) : this(client) { this.pool = pool; poolName = name; }
    readonly HttpPool? pool;
    readonly string? poolName;

    readonly Dictionary<string, string> headers = [];
    readonly Dictionary<string, string?> queryParameters = [];
    readonly List<(string Name, byte[] Contents, string? Filename, string? ContentType)> attachments = [];
    string? baseUrl;
    TimeSpan timeout = TimeSpan.FromSeconds(30);
    int tries = 1, sleepMs;
    bool asForm;

    public PendingRequest WithToken(string token, string type = "Bearer") { headers["Authorization"] = $"{type} {token}"; return this; }
    public PendingRequest WithHeaders(object values)
    {
        foreach (var (k, v) in Naming.ToDictionary(values)) headers[k] = v?.ToString() ?? "";
        return this;
    }
    public PendingRequest WithBasicAuth(string username, string password) =>
        WithToken(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{username}:{password}")), "Basic");

    /// <summary>Add these to the query string of the request, whatever its method.</summary>
    public PendingRequest WithQueryParameters(object values)
    {
        foreach (var (k, v) in Naming.ToDictionary(values)) queryParameters[k] = v?.ToString();
        return this;
    }

    /// <summary>Send a file as <c>multipart/form-data</c>; the data given to <c>Post</c> becomes the other form fields.</summary>
    public PendingRequest Attach(string name, byte[] contents, string? filename = null, string? contentType = null)
    {
        attachments.Add((name, contents, filename, contentType));
        return this;
    }
    public PendingRequest Attach(string name, string contents, string? filename = null, string? contentType = null) =>
        Attach(name, System.Text.Encoding.UTF8.GetBytes(contents), filename, contentType);

    public PendingRequest Accept(string contentType) { headers["Accept"] = contentType; return this; }
    public PendingRequest AcceptJson() => Accept("application/json");
    public PendingRequest BaseUrl(string url) { baseUrl = url.TrimEnd('/'); return this; }
    public PendingRequest Timeout(int seconds) { timeout = TimeSpan.FromSeconds(seconds); return this; }
    /// <summary><paramref name="times"/> attempts in total; retried on connection errors, timeouts, 5xx, or 429.</summary>
    public PendingRequest Retry(int times, int sleepMilliseconds = 0) { tries = Math.Max(1, times); sleepMs = sleepMilliseconds; return this; }
    public PendingRequest AsForm() { asForm = true; return this; }
    public PendingRequest AsJson() { asForm = false; return this; }

    public Task<HttpResponse> Get(string url, object? query = null) => Send(HttpMethod.Get, WithQuery(url, query), null);
    public Task<HttpResponse> Head(string url, object? query = null) => Send(HttpMethod.Head, WithQuery(url, query), null);
    public Task<HttpResponse> Post(string url, object? data = null) => Send(HttpMethod.Post, url, data);
    public Task<HttpResponse> Put(string url, object? data = null) => Send(HttpMethod.Put, url, data);
    public Task<HttpResponse> Patch(string url, object? data = null) => Send(HttpMethod.Patch, url, data);
    public Task<HttpResponse> Delete(string url, object? data = null) => Send(HttpMethod.Delete, url, data);

    static string WithQuery(string url, object? query) => query is null ? url
        : QueryHelpers.AddQueryString(url, Naming.ToDictionary(query).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.ToString())));

    Task<HttpResponse> Send(HttpMethod method, string url, object? data) =>
        pool is null ? SendNow(method, url, data) : pool.Add(poolName, () => SendNow(method, url, data));

    async Task<HttpResponse> SendNow(HttpMethod method, string url, object? data)
    {
        var target = baseUrl is not null && !Uri.IsWellFormedUriString(url, UriKind.Absolute) ? $"{baseUrl}/{url.TrimStart('/')}" : url;
        if (queryParameters.Count > 0) target = QueryHelpers.AddQueryString(target, queryParameters);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(method, target) { Content = Body(data) };
                foreach (var (k, v) in headers)
                    if (!request.Headers.TryAddWithoutValidation(k, v)) request.Content?.Headers.TryAddWithoutValidation(k, v);

                // Inside a queued job, the job's timeout also cancels the request.
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(Job.CurrentCancellation);
                cts.CancelAfter(timeout);
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                HttpResponse result;
                try
                {
                    using var response = await client.SendAsync(request, cts.Token);
                    result = new HttpResponse((int)response.StatusCode, await response.Content.ReadAsStringAsync(cts.Token), response.Headers, response.Content.Headers);
                    await Sent(request, response, result.Body, started, null);
                }
                catch (Exception e)
                {
                    await Sent(request, null, null, started, e);
                    throw;
                }
                if (attempt < tries && (result.ServerError() || result.Status == 429)) { await Sleep(); continue; }
                return result;
            }
            catch (Exception e) when (attempt < tries && !Job.CurrentCancellation.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
            {
                await Sleep();
            }
        }
    }

    static async Task Sent(HttpRequestMessage request, HttpResponseMessage? response, string? body, long started, Exception? exception)
    {
        if (Instrumentation.For<HttpClientRequestSent>() is not { } hub) return;
        var duration = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        string? payload = null;
        try { if (request.Content is not null and not StreamContent) payload = await request.Content.ReadAsStringAsync(); }
        catch (Exception) { /* not readable twice */ }
        hub.Dispatch(new HttpClientRequestSent(request, payload, response, body, duration, exception));
    }

    Task Sleep() => sleepMs > 0 ? Task.Delay(sleepMs, Job.CurrentCancellation) : Task.CompletedTask;

    HttpContent Multipart(object? data)
    {
        if (data is HttpContent or string) throw new InvalidOperationException("Attach needs an object with form fields (or no data) as the body.");
        var form = new MultipartFormDataContent();
        foreach (var (k, v) in Naming.ToDictionary(data)) form.Add(new StringContent(v?.ToString() ?? ""), k);
        foreach (var (name, contents, filename, contentType) in attachments)
        {
            var part = new ByteArrayContent(contents);
            if (contentType is not null) part.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            if (filename is null) form.Add(part, name); else form.Add(part, name, filename);
        }
        return form;
    }

    HttpContent? Body(object? data) => data switch
    {
        _ when attachments.Count > 0 => Multipart(data),
        null => null,
        HttpContent content => content,
        string s => new StringContent(s),
        _ when asForm => new FormUrlEncodedContent(Naming.ToDictionary(data).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.ToString() ?? ""))),
        _ => JsonContent.Create(data, data.GetType()),
    };
}

public sealed class HttpResponse(int status, string body, HttpResponseHeaders headers, HttpContentHeaders contentHeaders)
{
    public int Status => status;
    public string Body => body;

    public bool Successful() => status is >= 200 and < 300;
    public bool Ok() => status == 200;
    public bool Redirect() => status is >= 300 and < 400;
    public bool Failed() => status >= 400;
    public bool ClientError() => status is >= 400 and < 500;
    public bool ServerError() => status >= 500;

    public T? Json<T>() => JsonSerializer.Deserialize<T>(body, JsonSerializerOptions.Web);
    public JsonNode? Json() => body.Length == 0 ? null : JsonNode.Parse(body);

    public string? Header(string name) =>
        headers.TryGetValues(name, out var v) || contentHeaders.TryGetValues(name, out v) ? string.Join(", ", v) : null;

    /// <summary>Throw an exception if the status is 4xx/5xx.</summary>
    public HttpResponse Throw() => Failed() ? throw new HttpRequestException($"HTTP {status}: {body}", null, (HttpStatusCode)status) : this;
}

public record FakeResponse(object? Body, int Status, object? Headers)
{
    internal virtual FakeResponse Next() => this;
}

/// <summary>Fake responses that are returned one after the other. A request after the last one fails, unless <see cref="WhenEmpty"/> is set.</summary>
public sealed record FakeSequence() : FakeResponse(null, 200, null)
{
    readonly System.Collections.Generic.Queue<FakeResponse> responses = [];
    FakeResponse? whenEmpty;

    public FakeSequence Push(object? body = null, int status = 200, object? headers = null) => Push(new FakeResponse(body, status, headers));
    public FakeSequence PushStatus(int status) => Push(null, status);
    FakeSequence Push(FakeResponse response) { lock (responses) responses.Enqueue(response); return this; }

    /// <summary>The response for every request after the last one.</summary>
    public FakeSequence WhenEmpty(FakeResponse response) { whenEmpty = response; return this; }

    internal override FakeResponse Next()
    {
        lock (responses)
            return responses.TryDequeue(out var next) ? next
                : whenEmpty ?? throw new InvalidOperationException("The sequence of fake responses is empty: more requests were sent than expected.");
    }
}
public sealed record RecordedRequest(string Method, string Url, IReadOnlyDictionary<string, string> Headers, string Body);

public sealed class HttpFake(Dictionary<string, FakeResponse> stubs) : IHttpClientFactory
{
    readonly List<RecordedRequest> sent = [];
    readonly List<(Regex Pattern, FakeResponse Response)> patterns = stubs
        .Select(kv => (new Regex("^" + Regex.Escape(kv.Key).Replace(@"\*", ".*") + "$", RegexOptions.IgnoreCase), kv.Value)).ToList();

    public IReadOnlyList<RecordedRequest> Sent { get { lock (sent) return [.. sent]; } }

    bool preventStray;

    public HttpClient CreateClient(string name) => new(new Handler(this));

    /// <summary>Fail a request whose URL matches no pattern, instead of answering it with an empty 200.</summary>
    public HttpFake PreventStrayRequests() { preventStray = true; return this; }

    public void AssertSent(Func<RecordedRequest, bool> predicate)
    {
        if (!Sent.Any(predicate)) throw new InvalidOperationException($"No matching request. Sent: [{string.Join("; ", Sent.Select(r => $"{r.Method} {r.Url}"))}]");
    }

    public void AssertNotSent(Func<RecordedRequest, bool> predicate)
    {
        if (Sent.Any(predicate)) throw new InvalidOperationException("A request that was not expected was sent.");
    }

    public void AssertSentCount(int count)
    {
        if (Sent.Count != count) throw new InvalidOperationException($"Expected {count} requests, but {Sent.Count} were sent.");
    }

    sealed class Handler(HttpFake owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();   // like a real handler: a cancelled request is never sent
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(token);
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase);
            var url = request.RequestUri!.ToString();
            lock (owner.sent) owner.sent.Add(new RecordedRequest(request.Method.Method, url, headers, body));

            var target = request.RequestUri.Host + request.RequestUri.PathAndQuery;
            var stub = owner.patterns.FirstOrDefault(p => p.Pattern.IsMatch(target) || p.Pattern.IsMatch(url)).Response?.Next();
            if (stub is null && owner.preventStray)
                throw new InvalidOperationException($"{request.Method.Method} {url} matches no fake response, and stray requests are prevented.");
            stub ??= new FakeResponse(null, 200, null);

            var response = new HttpResponseMessage((HttpStatusCode)stub.Status)
            {
                Content = stub.Body switch
                {
                    null => new StringContent(""),
                    string s => new StringContent(s),
                    _ => JsonContent.Create(stub.Body, stub.Body.GetType()),
                },
            };
            foreach (var (k, v) in Naming.ToDictionary(stub.Headers))
            {
                // Content-* headers (e.g. Content-Type) belong to the content, not the response.
                if (response.Headers.TryAddWithoutValidation(k, v?.ToString())) continue;
                response.Content.Headers.Remove(k);
                response.Content.Headers.TryAddWithoutValidation(k, v?.ToString());
            }
            return response;
        }
    }
}
