using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace DotBlaze.Cli.Tests;

public class WatchTest(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task Editing_a_blade_view_updates_the_http_response()
    {
        using var app = new TempApp();
        var view = Path.Combine(app.Dir, "resources", "views", "home", "Index.blade.html");
        File.WriteAllText(view, "<p>blade-before-watch</p>");
        var build = await GeneratorTest.Dotnet(app.Dir, "build", "--verbosity", "quiet");
        Assert.True(build.Code == 0, build.Output);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var address = $"http://127.0.0.1:{port}";
        var start = Cli.StartInfo(app.Dir, Cli.ServeArguments(Path.Combine(app.Dir, "Blog.csproj"), ["--watch", "--no-launch-profile", "--", "--urls", address]));
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.Environment["APP_ENV"] = "local";
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        start.Environment["DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER"] = "1";
        var log = new ConcurrentQueue<string>();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) log.Enqueue(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) log.Enqueue(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            async Task AwaitContent(string expected)
            {
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed < TimeSpan.FromSeconds(60) && !process.HasExited)
                {
                    try { if ((await client.GetStringAsync(address)).Contains(expected)) return; }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
                    await Task.Delay(250);
                }
                Assert.Fail($"Did not render {expected}. Watch output:\n{string.Join('\n', log)}");
            }
            await AwaitContent("blade-before-watch");
            File.WriteAllText(view, "<p>blade-after-watch</p>");
            await AwaitContent("blade-after-watch");
            File.WriteAllText(view, "<p>blade-second-edit</p>");
            await AwaitContent("blade-second-edit");
            output.WriteLine(string.Join('\n', log));
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            // Waits for the end of the output too, which an app that outlived the watcher would hold open: fail instead of hanging.
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
    }
}
