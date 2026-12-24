using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Testing;
using SampleApp.Models;

namespace SampleApp.Tests;

/// <summary>The sample app with a second guard for staff. Both guards use the User model, so ids alone do not tell them apart.</summary>
public sealed class GuardApp : BlogApp
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("auth:guards:staff:model", "SampleApp.Models.User");
        builder.UseSetting("auth:guards:staff:login", "/staff/login");
        builder.UseSetting("auth:guards:staff:home", "/staff");
    }
}

[Collection("app")]
public class GuardTest(GuardApp app) : IClassFixture<GuardApp>
{
    async Task<User> Person() => await app.Run(() => User.Factory().Set(new { Password = "secret-password" }).Create());

    static async Task<(long? Current, long? Web, long? Staff)> Who(TestClient client, string page = "/_testing/who")
    {
        var body = (await client.Get(page)).AssertOk().Json()!;
        return ((long?)body["current"], (long?)body["web"], (long?)body["staff"]);
    }

    [Fact]
    public async Task Each_guard_has_its_own_user_and_middleware_picks_the_current_one()
    {
        var (customer, staff) = (await Person(), await Person());
        var client = app.Client().ActingAs(customer);
        Assert.Equal((customer.Id, customer.Id, null), await Who(client));
        (await client.Get("/_testing/staff")).AssertRedirect("/staff/login");
        Assert.Equal(customer.Id, (await Who(client, "/_testing/either")).Current);

        client.ActingAs(staff, "staff");
        Assert.Equal((customer.Id, customer.Id, staff.Id), await Who(client));
        Assert.Equal((staff.Id, customer.Id, staff.Id), await Who(client, "/_testing/staff"));
        Assert.Equal(staff.Id, (await Who(client, "/_testing/either")).Current);
        (await client.Post("/_testing/staff/login", new { })).AssertRedirect("/staff");

        // Logging out of one guard keeps the other.
        (await client.Post("/_testing/staff/logout")).AssertStatus(204);
        Assert.Equal((customer.Id, customer.Id, null), await Who(client));

        var onlyStaff = app.Client().ActingAs(staff, "staff");
        (await onlyStaff.Get("/posts")).AssertRedirect("/login");
        (await onlyStaff.Get("/")).AssertOk();
    }

    [Fact]
    public async Task A_guest_page_of_a_guard_logs_in_and_remembers_there()
    {
        var staff = await Person();
        var browser = app.Browser();
        var token = await browser.GetStringAsync("/_dotblaze/testing/csrf");
        var request = new HttpRequestMessage(HttpMethod.Post, "/_testing/staff/login")
        { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["email"] = staff.Email, ["password"] = "secret-password" }) };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var remember = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".dotblaze.remember.staff=")).Split(';')[0];

        // The cookie logs in with its own guard only, also under the other guard's name.
        async Task<JsonElement> With(string cookie)
        {
            var message = new HttpRequestMessage(HttpMethod.Get, "/_testing/who");
            message.Headers.Add("Cookie", cookie);
            using var plain = app.CreateClient(new() { HandleCookies = false });
            return await (await plain.SendAsync(message)).Content.ReadFromJsonAsync<JsonElement>();
        }
        var who = await With(remember);
        Assert.Equal(staff.Id, who.GetProperty("staff").GetInt64());
        Assert.Equal(JsonValueKind.Null, who.GetProperty("web").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await With(remember.Replace(".staff=", "="))).GetProperty("web").ValueKind);
    }

    [Fact]
    public async Task Api_writes_need_csrf_when_only_another_guard_is_logged_in()
    {
        var client = app.Client().ActingAs(await Person(), "staff").WithoutCsrfToken();
        (await client.PostJson("/api/posts", new { Title = "x", Body = "y" })).AssertStatus(419);
    }

    [Fact]
    public async Task A_two_factor_challenge_stays_with_its_guard()
    {
        var staff = await Person();
        var client = app.Client().ActingAs(staff, "staff");
        (await client.Post("/_testing/staff/challenge")).AssertStatus(204);
        Assert.Equal(staff.Id, (long)(await client.Get("/_testing/challenged")).Json()!["id"]!);
        await app.Run(async () =>
        {
            Assert.Throws<InvalidOperationException>(() => Auth.Guard("missing"));
            await Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Logout_other_devices_ends_only_the_other_logins()
    {
        var user = await Person();
        var (here, there) = (app.Client().ActingAs(user), app.Client().ActingAs(user));
        Assert.Equal(user.Id, (await Who(there)).Web);
        (await here.Post("/_testing/devices", new { password = "wrong" })).AssertStatus(401);
        Assert.Equal(user.Id, (await Who(there)).Web);
        (await here.Post("/_testing/devices", new { password = "secret-password" })).AssertStatus(204);
        Assert.Null((await Who(there)).Web);
        Assert.Equal(user.Id, (await Who(here)).Web);
        Assert.True(await app.Run(async () => Hash.Check("secret-password", (await User.FindOrFail(user.Id)).Password)));
    }
}
