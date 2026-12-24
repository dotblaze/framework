using DotBlaze.Testing;
using Microsoft.Playwright;

namespace DotBlaze.Dusk;

/// <summary>
/// Your application on a real local port, with a browser to test it in:
/// <code>
/// public class LoginTest(DuskApp&lt;Program&gt; app) : IClassFixture&lt;DuskApp&lt;Program&gt;&gt;
/// {
///     [Fact]
///     public async Task Users_can_log_in()
///     {
///         await app.RefreshDatabase();
///         var user = await app.Run(() => User.Factory().Create());
///         await app.Browse(browser => browser.Visit("/login")
///             .Type("email", user.Email).Type("password", "password").Press("Log in")
///             .AssertPathIs("/home"));
///     }
/// }
/// </code>
/// It has the settings and database helpers of <see cref="TestApp{TProgram}"/>. Fakes such as <c>Mail.Fake()</c> do not reach
/// the application, because its requests really come in over the network; look at the <c>array</c> mailer or the database instead.
/// </summary>
public class DuskApp<TProgram> : TestApp<TProgram>, IAsyncDisposable where TProgram : class
{
    readonly SemaphoreSlim starting = new(1);
    IPlaywright? playwright;
    IBrowser? chromium;

    // Chosen before the application starts, so app:url (links in mails) has it.
    readonly int port = FreePort();

    public DuskApp() => UseKestrel(port);

    static int FreePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    protected override void Settings(IDictionary<string, string?> settings)
    {
        base.Settings(settings);
        settings["app:url"] = $"http://127.0.0.1:{port}";
    }

    Task<string> Route(string name, object? parameters) => Run(() => Task.FromResult(URL.Route(name, parameters, absolute: false)));

    /// <summary>How the browser starts. Override to show it (<c>Headless = false</c>) or to pass arguments.</summary>
    protected virtual BrowserTypeLaunchOptions LaunchOptions() => new()
    {
        Headless = Environment.GetEnvironmentVariable("DUSK_HEADFUL") is null or "" or "0",
        ExecutablePath = Environment.GetEnvironmentVariable("DUSK_BROWSER_PATH") is { Length: > 0 } path ? path : null,
    };

    /// <summary>What every new browser window has, e.g. its size, language, or a phone to emulate.</summary>
    protected virtual BrowserNewContextOptions WindowOptions() => new() { ViewportSize = new() { Width = 1920, Height = 1080 } };

    /// <summary>Where screenshots, page sources, and console logs are written.</summary>
    protected virtual string ArtifactsPath => Path.Combine(AppContext.BaseDirectory, "dusk");

    /// <summary>The address the application listens on.</summary>
    public string Url { get { StartServer(); return $"http://127.0.0.1:{port}"; } }

    async Task<IBrowser> Chromium()
    {
        await starting.WaitAsync();
        try
        {
            if (chromium is { IsConnected: true }) return chromium;
            playwright ??= await Playwright.CreateAsync();
            try { return chromium = await playwright.Chromium.LaunchAsync(LaunchOptions()); }
            catch (PlaywrightException e) when (e.Message.Contains("Executable doesn't exist", StringComparison.Ordinal) && LaunchOptions().ExecutablePath is null)
            {
                // The first run on this machine: get the Chromium build that belongs to this Playwright version.
                if (Microsoft.Playwright.Program.Main(["install", "chromium"]) != 0)
                    throw new InvalidOperationException("Chromium could not be downloaded. Set DUSK_BROWSER_PATH to a Chrome or Chromium that is installed.", e);
                return chromium = await playwright.Chromium.LaunchAsync(LaunchOptions());
            }
        }
        finally { starting.Release(); }
    }

    /// <summary>Test in a new browser window, with its own cookies.</summary>
    public Task Browse(Func<Browser, Browser> test) => Windows(1, async windows => await test(windows[0]));
    public Task Browse(Func<Browser, Task> test) => Windows(1, windows => test(windows[0]));
    /// <summary>Two windows that do not share cookies, such as two users in a chat.</summary>
    public Task Browse(Func<Browser, Browser, Task> test) => Windows(2, windows => test(windows[0], windows[1]));

    async Task Windows(int count, Func<Browser[], Task> test)
    {
        var url = Url;
        var browser = await Chromium();
        var contexts = new List<IBrowserContext>();
        var windows = new List<Browser>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                var options = WindowOptions();
                options.BaseURL = url;
                contexts.Add(await browser.NewContextAsync(options));
                windows.Add(new Browser(await contexts[i].NewPageAsync(), url, ArtifactsPath, Route));
            }
            try
            {
                await test([.. windows]);
                foreach (var window in windows) await window;   // steps nobody awaited
            }
            catch (Exception e)
            {
                var name = $"failure-{Date.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
                var files = new List<string>();
                foreach (var (window, i) in windows.Select((w, i) => (w, i))) files.AddRange(await window.Capture(count == 1 ? name : $"{name}-{i + 1}"));
                if (e is AssertionFailedException or PlaywrightException or TimeoutException)
                    throw new AssertionFailedException($"{e.Message}\nPage: {string.Join(", ", windows.Select(w => w.Page.Url))}\nSaved: {string.Join(", ", files)}");
                throw;
            }
        }
        finally { foreach (var context in contexts) await context.DisposeAsync(); }
    }

    public override async ValueTask DisposeAsync()
    {
        if (chromium is not null) await chromium.DisposeAsync();
        playwright?.Dispose();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected override void Dispose(bool disposing)
    {
        // xUnit 2 disposes fixtures without await; without this the browser process would stay.
        if (disposing && chromium is { IsConnected: true } open) { Task.Run(() => open.CloseAsync()).Wait(TimeSpan.FromSeconds(10)); playwright?.Dispose(); }
        base.Dispose(disposing);
    }
}
