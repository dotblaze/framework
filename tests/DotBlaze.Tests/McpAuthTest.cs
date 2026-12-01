using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using DotBlaze.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using McpRoutes = DotBlaze.Mcp.Mcp;

namespace DotBlaze.Tests;

public sealed class McpAuthTest
{
    [Fact]
    public async Task OAuth_challenge_discovery_and_scope_are_enforced()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", _ => { });
        builder.Services.AddMcpOAuth(new("https://resource.example/mcp"), new("https://issuer.example"), "test");
        new McpServiceProvider().Register(builder.Services, builder.Configuration);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        McpRoutes.Web<McpTest.EmptyServer>(app, "/mcp").RequireOAuth();
        app.MapMcpOAuthLink("/link", new()
        {
            Endpoint = new("https://resource.example/mcp"), RedirectUri = new("https://app.example/link/callback"),
            Linked = (_, _) => Task.FromResult<IResult>(Results.Ok()),
        });
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        var anonymous = await http.PostAsync("/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Contains("resource_metadata", string.Join(",", anonymous.Headers.WwwAuthenticate));
        var metadata = await http.GetStringAsync("/.well-known/oauth-protected-resource/mcp");
        Assert.Contains("https://issuer.example", metadata);
        Assert.Contains("mcp:use", metadata);
        http.DefaultRequestHeaders.Add("X-Test-User", "user");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsync("/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"))).StatusCode);
        http.DefaultRequestHeaders.Add("X-Test-Scope", "mcp:use");
        var authorized = await http.PostAsync("/mcp", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.NotEqual(HttpStatusCode.Unauthorized, authorized.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, authorized.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync("/link/callback?state=forged&code=forged")).StatusCode);
    }

    [Fact]
    public async Task Browser_link_exchanges_a_pkce_code_and_rejects_callback_replay()
    {
        var remoteBuilder = WebApplication.CreateBuilder();
        remoteBuilder.Logging.ClearProviders();
        remoteBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        new McpServiceProvider().Register(remoteBuilder.Services, remoteBuilder.Configuration);
        await using var remote = remoteBuilder.Build();
        string? challenge = null;
        remote.Use(async (context, next) =>
        {
            if (context.Request.Path == "/mcp" && context.Request.Headers.Authorization != "Bearer linked-token")
            {
                context.Response.StatusCode = 401;
                context.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{context.Request.Scheme}://{context.Request.Host}/.well-known/oauth-protected-resource\"";
                return;
            }
            await next(context);
        });
        remote.MapGet("/.well-known/oauth-protected-resource", (HttpContext c) => Results.Json(new
        {
            resource = $"http://{c.Request.Host}/mcp", authorization_servers = new[] { $"http://{c.Request.Host}" }, scopes_supported = new[] { "mcp:use" },
        }));
        remote.MapGet("/.well-known/oauth-authorization-server", (HttpContext c) => Results.Json(new
        {
            issuer = $"http://{c.Request.Host}", authorization_endpoint = $"http://{c.Request.Host}/authorize", token_endpoint = $"http://{c.Request.Host}/token",
            response_types_supported = new[] { "code" }, code_challenge_methods_supported = new[] { "S256" }, token_endpoint_auth_methods_supported = new[] { "none" },
        }));
        remote.MapPost("/token", async (HttpContext c) =>
        {
            var form = await c.Request.ReadFormAsync();
            var actual = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(form["code_verifier"].ToString())));
            if (actual != challenge || form["code"] != "approved") return Results.BadRequest();
            return Results.Json(new { access_token = "linked-token", token_type = "Bearer", expires_in = 3600, scope = "mcp:use" });
        });
        McpRoutes.Web<McpTest.EmptyServer>(remote, "/mcp");
        await remote.StartAsync();
        var remoteUrl = remote.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", _ => { });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication(); app.UseAuthorization();
        app.MapMcpOAuthLink("/link", new()
        {
            Endpoint = new(remoteUrl + "/mcp"), RedirectUri = new("http://localhost/link/callback"), ClientId = "test-client",
            Linked = (_, _) => Task.FromResult<IResult>(Results.Ok("linked")),
        });
        await app.StartAsync();
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new() };
        using var http = new HttpClient(handler) { BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()), Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.Add("X-Test-User", "alice");
        var connect = await http.GetAsync("/link/connect");
        Assert.Equal(HttpStatusCode.Redirect, connect.StatusCode);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(connect.Headers.Location!.Query);
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        challenge = query["code_challenge"];
        var callback = "/link/callback?code=approved&state=" + Uri.EscapeDataString(query["state"].ToString());
        http.DefaultRequestHeaders.Remove("X-Test-User"); http.DefaultRequestHeaders.Add("X-Test-User", "bob");
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync(callback)).StatusCode);
        http.DefaultRequestHeaders.Remove("X-Test-User"); http.DefaultRequestHeaders.Add("X-Test-User", "alice");
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(callback)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync(callback)).StatusCode);
    }

    [Theory]
    [InlineData("http://external.example/mcp")]
    [InlineData("https://user:password@external.example/mcp")]
    [InlineData("https://external.example/mcp#fragment")]
    public void OAuth_rejects_insecure_or_ambiguous_resource_urls(string resource)
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentException>(() => services.AddMcpOAuth(new(resource), new("https://issuer.example")));
    }

    public sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logs, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logs, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey("X-Test-User")) return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Request.Headers["X-Test-User"].ToString()) };
            if (Request.Headers.TryGetValue("X-Test-Scope", out var scopes)) claims.Add(new("scope", scopes.ToString()));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
