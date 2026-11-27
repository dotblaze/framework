using System.Collections.Concurrent;
using Microsoft.AspNetCore.Antiforgery;

namespace DotBlaze;

/// <summary>
/// Collects records (from <see cref="Instrumentation"/> listeners) and writes them in the background, in batches, in their own
/// service scope with instrumentation paused, so recording never slows down or recurses into the request that produced them.
/// Used by DotBlaze.Telescope, DotBlaze.Pulse, and DotBlaze.Horizon.
/// </summary>
internal sealed class RecordingBuffer<T> : IDisposable
{
    readonly ConcurrentQueue<T> items = new();
    readonly IServiceProvider root;
    readonly Func<IReadOnlyList<T>, Task> write;
    readonly TimeSpan interval;
    readonly SemaphoreSlim flushing = new(1, 1);
    readonly CancellationTokenSource stop = new();
    readonly ILogger log;
    int started;

    public RecordingBuffer(IServiceProvider root, Func<IReadOnlyList<T>, Task> write, TimeSpan? interval = null)
    {
        this.root = root;
        this.write = write;
        this.interval = interval ?? TimeSpan.FromSeconds(1);
        log = root.GetRequiredService<ILoggerFactory>().CreateLogger("DotBlaze.Recording");
        // Write what is left when the app stops, and when a console command (queue:work, a scheduled command, ...) ends.
        root.GetService<IHostApplicationLifetime>()?.ApplicationStopping.Register(() => FlushNow());
        root.GetRequiredService<InstrumentationHub>().Listen<CommandFinished>(_ => FlushNow());
    }

    /// <summary>Records waiting to be written; past this many, new ones are dropped (the database is down or too slow).</summary>
    public int Limit { get; init; } = 10_000;

    public int Count => items.Count;

    public void Add(T item)
    {
        if (items.Count >= Limit) return;
        items.Enqueue(item);
        if (Interlocked.Exchange(ref started, 1) == 0) _ = Task.Run(Loop);
    }

    async Task Loop()
    {
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(interval, stop.Token); }
            catch (OperationCanceledException) { return; }
            await Flush();
        }
    }

    void FlushNow()
    {
        try { Flush().Wait(TimeSpan.FromSeconds(5)); }
        catch (Exception) { /* logged in Flush */ }
    }

    /// <summary>Write every waiting record now.</summary>
    public async Task Flush()
    {
        await flushing.WaitAsync();
        try
        {
            while (!items.IsEmpty)
            {
                var batch = new List<T>(500);
                while (batch.Count < 500 && items.TryDequeue(out var item)) batch.Add(item);
                try
                {
                    await ServiceScope.Run(root, async () =>
                    {
                        using (Instrumentation.Pause()) await write(batch);
                    });
                }
                catch (Exception e) { log.LogWarning(e, "Writing {Count} {Type} records failed", batch.Count, typeof(T).Name); }
            }
        }
        finally { flushing.Release(); }
    }

    public void Dispose() => stop.Cancel();
}

/// <summary>Shared pieces of the Telescope, Pulse, and Horizon dashboards: authorization, the page shell, and its assets.</summary>
internal static class Dashboard
{
    /// <summary>
    /// Like Laravel: everyone may open the dashboard in the local (Development) environment; elsewhere only users the
    /// <paramref name="ability"/> gate allows (<c>Gate.Define&lt;User&gt;("viewTelescope", user =&gt; ...)</c>), or whom a custom callback allows.
    /// </summary>
    public static async Task<bool> Authorized(HttpContext context, string ability, Func<HttpContext, Task<bool>>? custom)
    {
        if (custom is not null) return await custom(context);
        if (context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment()) return true;
        return await Gate.Allows(ability);
    }

    /// <summary>The dashboard page: <paramref name="body"/> and <paramref name="script"/> inside the shared shell.</summary>
    public static string Page(HttpContext context, string title, string basePath, string body, string script)
    {
        var token = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context).RequestToken;
        static string e(string value) => System.Net.WebUtility.HtmlEncode(value);
        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="csrf-token" content="{{e(token ?? "")}}">
            <meta name="dashboard-base" content="{{e(basePath)}}">
            <title>{{e(title)}}</title>
            <link rel="stylesheet" href="/_dotblaze/dashboard.css?v={{Assets.Version}}">
            </head>
            <body>
            {{body}}
            <script src="/_dotblaze/dashboard.js?v={{Assets.Version}}"></script>
            <script>{{script}}</script>
            </body>
            </html>
            """;
    }

    /// <summary>Serve /_dotblaze/dashboard.css and /_dotblaze/dashboard.js.</summary>
    public static void Map(WebApplication app)
    {
        app.MapGet("/_dotblaze/dashboard.css", (HttpContext c) => Asset(c, Assets.Css, "text/css; charset=utf-8"));
        app.MapGet("/_dotblaze/dashboard.js", (HttpContext c) => Asset(c, Assets.Js, "text/javascript; charset=utf-8"));
    }

    static IResult Asset(HttpContext context, byte[] content, string type)
    {
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.Bytes(content, type);
    }

    static class Assets
    {
        public static readonly byte[] Css = Load("dashboard.css");
        public static readonly byte[] Js = Load("dashboard.js");
        public static readonly string Version = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([.. Css, .. Js]))[..12].ToLowerInvariant();

        static byte[] Load(string name)
        {
            using var stream = typeof(Dashboard).Assembly.GetManifestResourceStream("DotBlaze.Dashboard." + name)!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }
}
