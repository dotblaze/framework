using System.Runtime.ExceptionServices;

namespace DotBlaze;

/// <summary>Builds the requests of <see cref="Http.Pool"/>. They are sent once the callback has returned them.</summary>
public sealed class HttpPool
{
    readonly TaskCompletionSource start = new();
    readonly SemaphoreSlim? slots;
    readonly Dictionary<Task<HttpResponse>, string?> added = [];
    readonly HashSet<string> names = new(StringComparer.Ordinal);

    internal HttpPool(int? concurrency)
    {
        if (concurrency is <= 0) throw new ArgumentOutOfRangeException(nameof(concurrency), "Allow at least one request at a time.");
        if (concurrency is { } limit) slots = new SemaphoreSlim(limit);
    }

    /// <summary>Name the next request, to read its response with <c>responses["name"]</c>.</summary>
    public PendingRequest As(string name) => Request(name);
    /// <summary>A request to configure, like <see cref="Http.New"/>.</summary>
    public PendingRequest New() => Request(null);

    public PendingRequest WithToken(string token, string type = "Bearer") => New().WithToken(token, type);
    public PendingRequest WithHeaders(object headers) => New().WithHeaders(headers);
    public PendingRequest BaseUrl(string url) => New().BaseUrl(url);
    public PendingRequest Timeout(int seconds) => New().Timeout(seconds);
    public PendingRequest Retry(int times, int sleepMilliseconds = 0) => New().Retry(times, sleepMilliseconds);
    public PendingRequest AsForm() => New().AsForm();
    public PendingRequest AcceptJson() => New().AcceptJson();

    public Task<HttpResponse> Get(string url, object? query = null) => New().Get(url, query);
    public Task<HttpResponse> Head(string url, object? query = null) => New().Head(url, query);
    public Task<HttpResponse> Post(string url, object? data = null) => New().Post(url, data);
    public Task<HttpResponse> Put(string url, object? data = null) => New().Put(url, data);
    public Task<HttpResponse> Patch(string url, object? data = null) => New().Patch(url, data);
    public Task<HttpResponse> Delete(string url, object? data = null) => New().Delete(url, data);

    PendingRequest Request(string? name) => new(Facade.Resolve<IHttpClientFactory>().CreateClient("dotblaze"), this, name);

    internal Task<HttpResponse> Add(string? name, Func<Task<HttpResponse>> send)
    {
        if (start.Task.IsCompleted) throw new InvalidOperationException("This pool has already been sent.");
        if (name is not null && !names.Add(name)) throw new ArgumentException($"The pool already has a request named '{name}'.");
        var task = Run(send);
        added.Add(task, name);
        return task;
    }

    async Task<HttpResponse> Run(Func<Task<HttpResponse>> send)
    {
        await start.Task;
        if (slots is null) return await send();
        // Waiting for a slot does not count toward the request's own timeout.
        await slots.WaitAsync(Job.CurrentCancellation);
        try { return await send(); }
        finally { slots.Release(); }
    }

    internal async Task<HttpPoolResponses> Send(Func<HttpPool, IEnumerable<Task<HttpResponse>>> requests)
    {
        var tasks = requests(this).ToList();
        if (tasks.Any(t => !added.ContainsKey(t))) throw new InvalidOperationException("Create every request of the pool with the pool itself: pool.Get(...), not Http.Get(...).");
        if (tasks.Distinct().Count() != added.Count || tasks.Count != added.Count) throw new InvalidOperationException("Return every request of the pool from the callback, once.");

        start.SetResult();
        try { await Task.WhenAll(tasks); }
        catch (Exception)
        {
            // The job was cancelled: stop, as a single request does.
            Job.CurrentCancellation.ThrowIfCancellationRequested();
            // Connection errors and timeouts are reported per request. Anything else is a mistake in the request itself.
            foreach (var task in tasks)
                if (task.Exception?.InnerException is { } error and not HttpRequestException) ExceptionDispatchInfo.Throw(error);
        }
        var outcomes = new List<(string?, HttpResponse?, Exception?)>();
        foreach (var task in tasks)
        {
            try { outcomes.Add((added[task], await task, null)); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { outcomes.Add((added[task], null, e)); }
        }
        return new HttpPoolResponses(outcomes);
    }
}

/// <summary>
/// The responses of <see cref="Http.Pool"/>, by position or by the name given with <see cref="HttpPool.As"/>. Reading the
/// response of a request that got none (connection error or timeout) throws its exception; check <see cref="Exception(int)"/> first.
/// </summary>
public sealed class HttpPoolResponses
{
    readonly List<(string? Name, HttpResponse? Response, Exception? Exception)> items;

    internal HttpPoolResponses(List<(string?, HttpResponse?, Exception?)> items) => this.items = items;

    public int Count => items.Count;

    public HttpResponse this[int index] => Read(items[index]);
    public HttpResponse this[string name] => Read(Named(name));

    /// <summary>Why the request got no response, or null. An error status such as 500 is a response, not an exception.</summary>
    public Exception? Exception(int index) => items[index].Exception;
    public Exception? Exception(string name) => Named(name).Exception;

    /// <summary>True if every request got a 2xx response.</summary>
    public bool Successful() => items.All(i => i.Response?.Successful() == true);

    static HttpResponse Read((string? Name, HttpResponse? Response, Exception? Exception) item)
    {
        if (item.Exception is { } error) ExceptionDispatchInfo.Throw(error);
        return item.Response!;
    }

    (string? Name, HttpResponse? Response, Exception? Exception) Named(string name)
    {
        foreach (var item in items) if (item.Name == name) return item;
        throw new KeyNotFoundException($"The pool has no request named '{name}'.");
    }
}
