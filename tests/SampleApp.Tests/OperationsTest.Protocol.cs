using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DotBlaze.Passport;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;

namespace SampleApp.Tests;

public sealed partial class OperationsTest
{
    public sealed class OAuthDb(DbContextOptions<OAuthDb> options) : DbContext(options);

    [Fact]
    public async Task Passport_code_exchange_requires_consent_registered_redirect_and_pkce()
    {
        await using var db = new SqliteConnection("Data Source=:memory:");
        await db.OpenAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDbContext<OAuthDb>(o => { o.UseSqlite(db); o.UseOpenIddict(); });
        builder.Services.AddAuthentication();
        builder.Services.AddAntiforgery();
        builder.Services.AddPassport<OAuthDb>(o => o.AddEphemeralEncryptionKey().AddEphemeralSigningKey(), "read", "write");
        await using var host = builder.Build();
        host.UseAuthentication();
        host.MapMethods("/oauth/authorize", ["GET", "POST"], (HttpContext context, Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf) =>
            Consent.Handle(context, csrf, () => Task.FromResult<string?>("alice"), (_, _, _) => Task.FromResult(true)));
        host.MapGet("/resource", async (HttpContext context) =>
        {
            var result = await context.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            return result.Principal?.HasScope("read") == true ? Results.Ok() : Results.Unauthorized();
        });
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OAuthDb>().Database.EnsureCreatedAsync();
            await PassportServer.RegisterPublicClient(scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>(),
                "test", new Uri("https://client.example/callback"), "read");
        }
        await host.StartAsync();
        var client = host.GetTestClient();
        client.BaseAddress = new Uri("https://server.example");
        const string callback = "https://client.example/callback";
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize = "/oauth/authorize?response_type=code&client_id=test&redirect_uri=" + Uri.EscapeDataString(callback) +
            "&scope=read&code_challenge_method=S256&code_challenge=" + challenge;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(authorize.Replace("client.example", "other.example"))).StatusCode);
        var consent = await client.GetAsync(authorize);
        var html = await consent.Content.ReadAsStringAsync();
        Assert.Contains("Allow test?", html);
        var fields = System.Text.RegularExpressions.Regex.Matches(html, "name=\"([^\"]+)\" value=\"([^\"]+)\"")
            .Where(m => m.Groups[1].Value != "decision").ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
        client.DefaultRequestHeaders.Add("Cookie", consent.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        fields["decision"] = "no";
        Assert.Contains("error=", (await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(fields))).Headers.Location?.Query);
        fields["decision"] = "yes";
        var excessive = await client.GetAsync(authorize.Replace("scope=read", "scope=write"));
        Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
        Assert.Contains("error", await excessive.Content.ReadAsStringAsync());
        var location = (await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(fields))).Headers.Location!;
        var code = QueryHelpers.ParseQuery(location.Query)["code"].ToString();
        Assert.NotEmpty(code);
        Task<HttpResponseMessage> Token() => client.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = code, ["grant_type"] = "authorization_code", ["client_id"] = "test",
            ["redirect_uri"] = callback, ["code_verifier"] = verifier
        }));
        var response = await Token();
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        var token = JsonDocument.Parse(body).RootElement.GetProperty("access_token").GetString()!;
        Task<HttpResponseMessage> Resource() => client.SendAsync(new(HttpMethod.Get, "/resource")
            { Headers = { Authorization = new("Bearer", token) } });
        Assert.Equal(HttpStatusCode.OK, (await Resource()).StatusCode);
        var revoked = await client.PostAsync("/oauth/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["client_id"] = "test", ["token"] = token }));
        revoked.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Resource()).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Token()).StatusCode);
    }
}
