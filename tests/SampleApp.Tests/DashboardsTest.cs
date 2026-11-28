using System.Text.Json.Nodes;
using DotBlaze;
using DotBlaze.Horizon;
using DotBlaze.Pulse;
using DotBlaze.Telescope;
using DotBlaze.Testing;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>SampleApp with Telescope and Pulse recording, jobs on the database queue, and every Pulse threshold at 0 ms.</summary>
public class DashboardApp : BlogApp
{
    protected override string QueueConnection => "database";

    protected override void Settings(IDictionary<string, string?> settings)
    {
        base.Settings(settings);
        settings["telescope:enabled"] = "true";
        settings["pulse:enabled"] = "true";
        settings["pulse:recorders:servers:enabled"] = "false";
        foreach (var recorder in new[] { "slow_requests", "slow_queries", "slow_jobs", "slow_outgoing_requests" })
            settings[$"pulse:recorders:{recorder}:threshold"] = "0";
    }

    /// <summary>A user the viewHorizon, viewTelescope, and viewPulse gates allow, and a browser logged in as them.</summary>
    public async Task<(User User, TestClient Client)> Admin()
    {
        var admin = await Run(() => User.Factory().Create());
        await Run(() =>
        {
            foreach (var ability in new[] { "viewHorizon", "viewTelescope", "viewPulse" }) Gate.Define<User>(ability, u => u.Email == admin.Email);
            return Task.CompletedTask;
        });
        return (admin, Client().ActingAs(admin));
    }

    public Task Flush() => Run(async () =>
    {
        await Telescope.Flush();
        await Pulse.Flush();
        await Horizon.Flush();
    });

    public Task Work() => Run(async () =>
    {
        while (await ServiceScope.Current.GetRequiredService<Worker>().RunNext("default")) { }
    });
}

public sealed class Greet : Job, IShouldQueue
{
    public string Name { get; set; } = "";
    public override Task Handle() => Task.CompletedTask;
}

public sealed class Explode : Job, IShouldQueue
{
    public override Task Handle() => throw new InvalidOperationException("The job exploded");
}

[Collection("app")]
public class DashboardsTest(DashboardApp app) : IClassFixture<DashboardApp>
{
    static JsonArray Items(TestResponse response, string property) => response.AssertOk().Json()![property]!.AsArray();

    [Fact]
    public async Task Dashboards_are_closed_outside_development_unless_the_gate_allows()
    {
        var (_, admin) = await app.Admin();
        var someone = await app.Run(() => User.Factory().Create());
        foreach (var path in new[] { "/horizon", "/telescope", "/pulse", "/horizon/api/stats", "/telescope/api/entries", "/pulse/api/dashboard" })
        {
            (await app.Client().Get(path)).AssertForbidden();
            (await app.Client().ActingAs(someone).Get(path)).AssertForbidden();
        }

        (await admin.Get("/horizon")).AssertOk().AssertSee("<title>SampleApp – Horizon</title>", escape: false).AssertSee("/_dotblaze/dashboard.js", escape: false);
        (await admin.Get("/telescope")).AssertOk().AssertSee("Telescope");
        (await admin.Get("/pulse")).AssertOk().AssertSee("Pulse");
        (await app.Client().Get("/_dotblaze/dashboard.css")).AssertOk().AssertHeader("Content-Type", "text/css; charset=utf-8");
    }

    [Fact]
    public async Task Telescope_records_requests_with_their_queries_and_the_jobs_they_queue()
    {
        var (user, admin) = await app.Admin();
        var author = await app.Run(() => User.Factory().Create());
        (await app.Client().ActingAs(author).Post("/posts", new { Title = "Seen by Telescope", Body = "Body" })).AssertRedirect();
        await app.Work();
        await app.Flush();

        var requests = Items(await admin.Get("/telescope/api/entries?type=request"), "entries");
        var store = requests.Single(e => (string?)e!["content"]!["method"] == "POST" && (string?)e["content"]!["uri"] == "/posts")!;
        Assert.Equal(302, (int)store["content"]!["response_status"]!);
        Assert.Contains($"Auth:{author.Id}", store["tags"]!.AsArray().Select(t => (string?)t));
        Assert.DoesNotContain(requests, e => ((string?)e!["content"]!["uri"])!.StartsWith("/telescope"));

        var detail = (await admin.Get($"/telescope/api/entries/{store["uuid"]}")).AssertOk().Json()!;
        Assert.Equal("********", (string?)detail["entry"]!["content"]!["headers"]!["requestverificationtoken"]);
        Assert.Equal("Seen by Telescope", (string?)detail["entry"]!["content"]!["payload"]!["Title"]);
        var related = detail["related"]!.AsArray();
        Assert.Contains(related, e => (string?)e!["type"] == "query" && ((string?)e["content"]!["sql"])!.Contains("INSERT INTO", StringComparison.OrdinalIgnoreCase));
        var job = related.First(e => (string?)e!["type"] == "job")!;

        // The job's entry was queued in the request and updated by the worker.
        var jobDetail = (await admin.Get($"/telescope/api/entries/{job["uuid"]}")).AssertOk().Json()!;
        Assert.Equal("processed", (string?)jobDetail["entry"]!["content"]!["status"]);
        Assert.Equal("SendQueuedNotification", (string?)jobDetail["entry"]!["content"]!["name"]);
        Assert.Contains(jobDetail["related"]!.AsArray(), e => (string?)e!["type"] == "notification");

        Assert.NotEmpty(Items(await admin.Get($"/telescope/api/entries?type=request&tag=Auth:{author.Id}"), "entries"));
        Assert.Empty(Items(await admin.Get($"/telescope/api/entries?type=request&tag=Auth:{user.Id}"), "entries"));
    }

    [Fact]
    public async Task Telescope_records_exceptions_logs_and_mail_and_can_be_paused()
    {
        var (_, admin) = await app.Admin();
        await app.Run(async () =>
        {
            await Exceptions.Report(new InvalidOperationException("Recorded by Telescope"));
            Log.Warning("A warning for Telescope");
            await Mail.To("ada@example.com").Send(new SampleApp.Tests.TelescopeMail());
        });
        await app.Flush();

        var exceptions = Items(await admin.Get("/telescope/api/entries?type=exception"), "entries");
        var exception = exceptions.First(e => (string?)e!["content"]!["message"] == "Recorded by Telescope")!;
        Assert.Equal("System.InvalidOperationException", (string?)exception["content"]!["class"]);
        Assert.Contains(Items(await admin.Get("/telescope/api/entries?type=log"), "entries"), e => (string?)e!["content"]!["message"] == "A warning for Telescope");
        Assert.Contains(Items(await admin.Get("/telescope/api/entries?type=mail"), "entries"), e => (string?)e!["content"]!["subject"] == "Hello from Telescope");

        // Paused from the dashboard: nothing is recorded until it is resumed.
        Assert.False((bool)(await admin.PostJson("/telescope/api/recording")).AssertOk().Json()!["recording"]!);
        await app.Run(() => Exceptions.Report(new InvalidOperationException("Not recorded")));
        Assert.True((bool)(await admin.PostJson("/telescope/api/recording")).AssertOk().Json()!["recording"]!);
        await app.Flush();
        Assert.DoesNotContain(Items(await admin.Get("/telescope/api/entries?type=exception"), "entries"), e => (string?)e!["content"]!["message"] == "Not recorded");
    }

    [Fact]
    public async Task Horizon_shows_completed_and_failed_jobs_and_retries_them()
    {
        var (_, admin) = await app.Admin();
        await app.Run(async () =>
        {
            await new Greet { Name = "Ada" }.Dispatch();
            await new Explode().Dispatch();
        });
        await app.Flush();
        Assert.Contains(Items(await admin.Get("/horizon/api/jobs/pending"), "jobs"), j => (string?)j!["name"] == "Greet");
        var workload = (await admin.Get("/horizon/api/workload")).AssertOk().Json()!.AsArray();
        Assert.Contains(workload, w => (string?)w!["queue"] == "default" && (long)w["pending"]! >= 2);

        await app.Work();
        await app.Flush();

        var completed = Items(await admin.Get("/horizon/api/jobs/completed"), "jobs");
        var greet = completed.First(j => (string?)j!["name"] == "Greet")!;
        var detail = (await admin.Get($"/horizon/api/job/{greet["uuid"]}")).AssertOk().Json()!;
        Assert.Equal("Ada", (string?)detail["payload"]!["data"]!["name"]);
        Assert.Equal("completed", (string?)detail["job"]!["status"]);

        var stats = (await admin.Get("/horizon/api/stats")).AssertOk().Json()!;
        Assert.Equal("inactive", (string?)stats["status"]);   // no queue:manager in tests
        Assert.True((long)stats["completedJobs"]! >= 1);
        var metrics = (await admin.Get("/horizon/api/metrics")).AssertOk().Json()!;
        Assert.Contains(metrics["jobs"]!.AsArray(), j => (string?)j!["name"] == "Greet" && (long)j["count"]! >= 1);
        Assert.Equal(60, metrics["throughput"]!.AsArray().Count);

        var failed = Items(await admin.Get("/horizon/api/failed"), "jobs").First(j => (string?)j!["name"] == "Explode")!;
        Assert.Equal("System.InvalidOperationException: The job exploded", (string?)failed["exception"]);
        var id = (long)failed["id"]!;
        Assert.Contains("The job exploded", (string?)(await admin.Get($"/horizon/api/failed/{id}")).AssertOk().Json()!["exception"]);

        Assert.Equal(1, (int)(await admin.PostJson($"/horizon/api/failed/{id}/retry")).AssertOk().Json()!["retried"]!);
        (await admin.Get($"/horizon/api/failed/{id}")).AssertNotFound();
        await app.Flush();
        Assert.Contains(Items(await admin.Get("/horizon/api/jobs/pending"), "jobs"), j => (string?)j!["name"] == "Explode");
        await app.Work();   // fails again
    }

    [Fact]
    public async Task Pulse_records_usage_slow_requests_queries_jobs_queues_exceptions_and_cache()
    {
        var (admin, client) = await app.Admin();
        (await client.Get("/posts")).AssertOk();
        await app.Run(async () =>
        {
            await new Greet { Name = "Pulse" }.Dispatch();
            await Cache.Remember("pulse-test", TimeSpan.FromMinutes(1), () => Task.FromResult(1));
            await Cache.Remember("pulse-test", TimeSpan.FromMinutes(1), () => Task.FromResult(1));
            await Exceptions.Report(new TimeoutException("Seen by Pulse"));
        });
        await app.Work();
        await app.Run(() => ServiceScope.Current.GetRequiredService<PulseServers>().Record());
        await app.Flush();

        var data = (await client.Get("/pulse/api/dashboard?period=1h")).AssertOk().Json()!;
        Assert.Contains(data["usage"]!["requests"]!.AsArray(), u => (string?)u!["name"] == admin.Name && (string?)u["extra"] == admin.Email);
        Assert.Contains(data["slowRequests"]!.AsArray(), r => (string?)r!["method"] == "GET" && (string?)r["uri"] == "/posts");
        Assert.NotEmpty(data["slowQueries"]!.AsArray());
        Assert.Contains(data["slowJobs"]!.AsArray(), j => (string?)j!["job"] == "Greet");
        Assert.Contains(data["exceptions"]!.AsArray(), e => (string?)e!["type"] == "System.TimeoutException");
        var queue = data["queues"]!.AsArray().Single(q => (string?)q!["queue"] == "database:default")!;
        Assert.True((long)queue["counts"]!["queued"]! >= 1 && (long)queue["counts"]!["processed"]! >= 1);
        Assert.Contains(data["cache"]!["keys"]!.AsArray(), k => (string?)k!["key"] == "pulse-test" && (long)k["hits"]! >= 1 && (long)k["misses"]! >= 1);
        var server = data["servers"]!.AsArray().Single()!;
        Assert.True((bool)server["online"]!);
        Assert.True((long)server["memoryTotal"]! > 0);

        // The dashboard's own requests are not recorded.
        Assert.DoesNotContain(data["slowRequests"]!.AsArray(), r => ((string?)r!["uri"])!.StartsWith("/pulse"));
    }
}

public sealed class TelescopeMail : Mailable
{
    public override MailMessage Build() => new MailMessage().Subject("Hello from Telescope").Line("Hi!");
}

[Collection("app")]
public class TelescopeSecurityTest(DashboardApp app) : IClassFixture<DashboardApp>
{
    [Fact]
    public async Task Telescope_hides_normalized_and_nested_request_secrets()
    {
        var (_, admin) = await app.Admin();
        var author = await app.Run(() => User.Factory().Create());
        var client = app.Client().ActingAs(author);
        await app.Run(() => { Telescope.HideRequestParameters("api_secret"); return Task.CompletedTask; });
        (await client.Post("/posts", new Dictionary<string, string>
        {
            ["Title"] = "Redacted form", ["Body"] = "Visible body",
            ["PasswordConfirmation"] = "form-secret", ["profile[CurrentPassword]"] = "nested-form-secret",
            ["profile.Password"] = "dot-form-secret", ["ApiSecret"] = "custom-form-secret",
        })).AssertRedirect();
        (await client.PostJson("/posts", new
        {
            Title = "Redacted JSON", Body = "Visible body", PasswordConfirmation = "json-secret",
            profile = new { CurrentPassword = "nested-json-secret", name = "Visible name" },
            accounts = new[] { new { password = "array-secret", apiSecret = "custom-json-secret", enabled = true } },
        })).AssertRedirect();
        await app.Flush();
        var requests = (await admin.Get("/telescope/api/entries?type=request")).AssertOk().Json()!["entries"]!.AsArray();
        var payloads = new List<JsonNode>();
        foreach (var request in requests.Where(e => (string?)e!["content"]!["method"] == "POST" && (string?)e["content"]!["uri"] == "/posts"))
        {
            var detail = (await admin.Get($"/telescope/api/entries/{request!["uuid"]}")).AssertOk().Json()!;
            payloads.Add(detail["entry"]!["content"]!["payload"]!);
        }
        var form = payloads.Single(p => (string?)p["Title"] == "Redacted form");
        foreach (var field in new[] { "PasswordConfirmation", "profile[CurrentPassword]", "profile.Password", "ApiSecret" })
            Assert.Equal("********", (string?)form[field]);
        var json = payloads.Single(p => (string?)p["title"] == "Redacted JSON");
        Assert.Equal("********", (string?)json["passwordConfirmation"]);
        Assert.Equal("********", (string?)json["profile"]!["currentPassword"]);
        Assert.Equal("Visible name", (string?)json["profile"]!["name"]);
        Assert.Equal("********", (string?)json["accounts"]![0]!["password"]);
        Assert.Equal("********", (string?)json["accounts"]![0]!["apiSecret"]);
        Assert.True((bool)json["accounts"]![0]!["enabled"]!);
        Assert.Equal("Visible body", (string?)form["Body"]);
    }
}
