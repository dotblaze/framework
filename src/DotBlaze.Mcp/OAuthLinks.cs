using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using ModelContextProtocol.Authentication;

namespace DotBlaze.Mcp;

/// <summary>Browser-based outbound MCP OAuth linking. Persist received tokens encrypted in the application's user store.</summary>
public sealed class OAuthLinkOptions
{
    public required Uri Endpoint { get; init; }
    public required Uri RedirectUri { get; init; }
    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }
    public Uri? ClientMetadataDocumentUri { get; init; }
    public string[] Scopes { get; init; } = [];
    public required Func<HttpContext, TokenContainer, Task<IResult>> Linked { get; init; }
}

public static class OAuthLinks
{
    /// <summary>Map authenticated connect/callback routes. Protect these routes with the application's session authentication.</summary>
    public static Microsoft.AspNetCore.Routing.RouteGroupBuilder MapMcpOAuthLink(this WebApplication app, string path, OAuthLinkOptions options)
    {
        McpAuthentication.ValidateSecureUri(options.Endpoint, nameof(options.Endpoint));
        McpAuthentication.ValidateSecureUri(options.RedirectUri, nameof(options.RedirectUri));
        if (options.RedirectUri.Query.Length != 0 || options.RedirectUri.AbsolutePath != path.TrimEnd('/') + "/callback")
            throw new ArgumentException("RedirectUri must match the mapped callback path without a query.");
        var pending = new ConcurrentDictionary<string, Linking>();
        var slots = new SemaphoreSlim(100, 100);
        var group = app.MapGroup(path);
        group.RequireAuthorization();
        group.MapGet("/connect", async (HttpContext context) =>
        {
            var user = UserId(context);
            if (user is null) return Results.Unauthorized();
            if (!await slots.WaitAsync(0, context.RequestAborted)) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            var browser = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var flow = new Linking(user, browser);
            flow.Work = Run(flow);
            try
            {
                var authorization = await flow.Authorization.Task.WaitAsync(context.RequestAborted);
                context.Response.Cookies.Append(Cookie(path), browser, new CookieOptions
                {
                    HttpOnly = true, Secure = options.RedirectUri.Scheme == "https", SameSite = SameSiteMode.Lax,
                    Path = path, MaxAge = TimeSpan.FromMinutes(5), IsEssential = true,
                });
                return Results.Redirect(authorization.AbsoluteUri);
            }
            catch (OperationCanceledException) { flow.Cancel(); throw; }
            catch { flow.Cancel(); return Results.Problem("Could not start MCP authorization.", statusCode: 502); }
        });
        group.MapGet("/callback", async (HttpContext context) =>
        {
            var state = context.Request.Query["state"].ToString();
            if (!pending.TryGetValue(state, out var flow) || flow.User != UserId(context) ||
                context.Request.Cookies[Cookie(path)] != flow.Browser)
                return Results.BadRequest("Invalid or expired authorization transaction.");
            if (!pending.TryRemove(state, out _)) return Results.BadRequest("Authorization transaction already consumed.");
            context.Response.Cookies.Delete(Cookie(path), new CookieOptions { Path = path });
            if (context.Request.Query.ContainsKey("error"))
            {
                flow.Cancel();
                return Results.BadRequest("Authorization was declined.");
            }
            flow.Response.TrySetResult(new AuthorizationResult
            {
                Code = context.Request.Query["code"], State = state, Iss = context.Request.Query["iss"].FirstOrDefault(),
            });
            try
            {
                var tokens = await flow.Tokens.Task.WaitAsync(context.RequestAborted);
                return await options.Linked(context, tokens);
            }
            catch (OperationCanceledException) { return Results.BadRequest("Authorization transaction expired."); }
            catch { return Results.Problem("MCP authorization failed.", statusCode: 502); }
        });
        return group;

        async Task Run(Linking flow)
        {
            string? state = null;
            try
            {
                var oauth = new ClientOAuthOptions
                {
                    RedirectUri = options.RedirectUri, ClientId = options.ClientId, ClientSecret = options.ClientSecret,
                    ClientMetadataDocumentUri = options.ClientMetadataDocumentUri, Scopes = options.Scopes,
                    TokenCache = flow,
                    AuthorizationCallbackHandler = async (callback, ct) =>
                    {
                        state = QueryHelpers.ParseQuery(callback.AuthorizationUri.Query)["state"].ToString();
                        if (string.IsNullOrEmpty(state) || !pending.TryAdd(state, flow)) throw new InvalidOperationException("Invalid OAuth state.");
                        flow.Authorization.TrySetResult(callback.AuthorizationUri);
                        return await flow.Response.Task.WaitAsync(ct);
                    },
                };
                await using var client = Client.Web(options.Endpoint.AbsoluteUri, oauth: oauth).WithTimeout(TimeSpan.FromMinutes(5));
                await client.Connect(flow.Stop.Token);
                if (flow.Token is null) throw new InvalidOperationException("The server did not return OAuth tokens.");
                flow.Tokens.TrySetResult(flow.Token);
            }
            catch (Exception error)
            {
                flow.Authorization.TrySetException(error);
                flow.Tokens.TrySetException(error);
            }
            finally
            {
                if (state is not null) pending.TryRemove(state, out _);
                flow.Stop.Dispose();
                slots.Release();
            }
        }
    }

    static string? UserId(HttpContext context) => context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
    static string Cookie(string path) => "mcp-link-" + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)))[..16];

    // shortcut: pending OAuth transactions live in memory; use sticky routing, replace with durable transactions for cross-node callbacks.
    sealed class Linking(string user, string browser) : ITokenCache
    {
        internal string User { get; } = user;
        internal string Browser { get; } = browser;
        internal CancellationTokenSource Stop { get; } = new(TimeSpan.FromMinutes(5));
        internal TaskCompletionSource<Uri> Authorization { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<AuthorizationResult?> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<TokenContainer> Tokens { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task? Work { get; set; }
        internal void Cancel()
        {
            try { Stop.Cancel(); } catch (ObjectDisposedException) { }
        }
        internal TokenContainer? Token;
        public ValueTask<TokenContainer?> GetTokensAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Volatile.Read(ref Token));
        public ValueTask StoreTokensAsync(TokenContainer tokens, CancellationToken cancellationToken)
        { Volatile.Write(ref Token, tokens); return ValueTask.CompletedTask; }
    }
}
