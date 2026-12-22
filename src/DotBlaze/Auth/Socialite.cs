using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;

namespace DotBlaze;

/// <summary>
/// OAuth login with GitHub, Google, Microsoft, and others (Laravel Socialite). Credentials live in <c>config/Services.cs</c>:
/// <code>github = new { client_id = Env("GITHUB_CLIENT_ID"), client_secret = Env("GITHUB_CLIENT_SECRET"), redirect = "/auth/github/callback" }</code>
/// <code>
/// public Task&lt;IActionResult&gt; Redirect() => Socialite.Driver("github").Redirect();
/// public async Task&lt;IActionResult&gt; Callback() { var github = await Socialite.Driver("github").User(); ... }
/// </code>
/// </summary>
public static class Socialite
{
    static readonly ConcurrentDictionary<string, Func<IConfigurationSection, SocialiteProvider>> drivers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["github"] = c => new GitHubProvider(c),
        ["google"] = c => new GoogleProvider(c),
        ["microsoft"] = c => new MicrosoftProvider(c),
    };

    /// <summary>A provider configured in <c>services.{name}</c>.</summary>
    public static SocialiteProvider Driver(string name)
    {
        var section = Facade.Resolve<IConfiguration>().GetSection("services:" + name);
        if (!drivers.TryGetValue(name, out var create)) throw new InvalidOperationException($"Unknown Socialite driver '{name}'. Register it with Socialite.Extend.");
        if (string.IsNullOrEmpty(section["client_id"])) throw new InvalidOperationException($"Set services.{name}.client_id (and client_secret, redirect) in config/Services.cs.");
        return create(section);
    }

    /// <summary>Is the provider configured (a client id is set)?</summary>
    public static bool Configured(string name) => !string.IsNullOrEmpty(Facade.Resolve<IConfiguration>()[$"services:{name}:client_id"]);

    /// <summary>Add a provider: <c>Socialite.Extend("gitlab", config => new GitLabProvider(config))</c>.</summary>
    public static void Extend(string name, Func<IConfigurationSection, SocialiteProvider> create) => drivers[name] = create;
}

/// <summary>The user returned by a provider.</summary>
public sealed record SocialiteUser
{
    public required string Id { get; init; }
    public string? Name { get; init; }
    public string? Nickname { get; init; }
    /// <summary>
    /// An address the provider vouches for, or null. Applications find existing users with it, so a provider must never
    /// return one its user or their administrator could have typed in. Identify a returning user by <see cref="Id"/>.
    /// </summary>
    public string? Email { get; init; }
    public string? Avatar { get; init; }
    public required string Token { get; init; }
    public string? RefreshToken { get; init; }
    public int? ExpiresIn { get; init; }
    /// <summary>The provider's own user data.</summary>
    public JsonNode? Raw { get; init; }
}

/// <summary>An OAuth 2 authorization-code provider. Subclass it for other services.</summary>
public abstract class SocialiteProvider(IConfigurationSection config)
{
    const string StateKey = "socialite.state";
    readonly List<string> scopes = [];
    readonly Dictionary<string, string> parameters = [];
    bool stateless, replaceScopes;

    protected IConfigurationSection Config => config;
    protected string ClientId => config["client_id"]!;
    protected string ClientSecret => config["client_secret"] ?? "";

    /// <summary>The callback URL: <c>services.{name}.redirect</c>, made absolute with <c>app.url</c>.</summary>
    protected string RedirectUrl => config["redirect"] is { } r && r.StartsWith('/') ? URL.To(r) : config["redirect"] ?? "";

    protected abstract string AuthorizeUrl { get; }
    protected abstract string TokenUrl { get; }
    protected abstract IEnumerable<string> DefaultScopes { get; }
    protected virtual string ScopeSeparator => " ";

    /// <summary>Fetch and map the user with the access token.</summary>
    protected abstract Task<SocialiteUser> UserFromToken(string token, JsonNode tokenResponse);

    /// <summary>Ask for more scopes than the defaults.</summary>
    public SocialiteProvider Scopes(params string[] more) { scopes.AddRange(more); return this; }
    /// <summary>Only these scopes.</summary>
    public SocialiteProvider SetScopes(params string[] only) { scopes.Clear(); scopes.AddRange(only); replaceScopes = true; return this; }
    /// <summary>Extra query parameters for the authorization request, e.g. <c>new { prompt = "select_account" }</c>.</summary>
    public SocialiteProvider With(object values)
    {
        foreach (var (k, v) in Support.Naming.ToDictionary(values)) parameters[k] = v?.ToString() ?? "";
        return this;
    }
    /// <summary>No state check (APIs without a session).</summary>
    public SocialiteProvider Stateless() { stateless = true; return this; }

    /// <summary>Send the browser to the provider. A random state is kept in the session and checked on the way back.</summary>
    public async Task<IActionResult> Redirect() => new RedirectResult(await RedirectUrlAsync());

    /// <summary>The provider's authorization URL (and the state stored in the session).</summary>
    public async Task<string> RedirectUrlAsync()
    {
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = ClientId,
            ["redirect_uri"] = RedirectUrl,
            ["response_type"] = "code",
            ["scope"] = string.Join(ScopeSeparator, (replaceScopes ? scopes : DefaultScopes.Concat(scopes)).Distinct()),
        };
        if (!stateless)
        {
            var state = Str.Random(40);
            await Session.Put(StateKey, state);
            query["state"] = state;
        }
        foreach (var (k, v) in parameters) query[k] = v;
        return Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(AuthorizeUrl, query);
    }

    /// <summary>On the callback: check the state, exchange the code for a token, and fetch the user.</summary>
    public async Task<SocialiteUser> User()
    {
        var request = Facade.Resolve<IHttpContextAccessor>().HttpContext?.Request
            ?? throw new InvalidOperationException("Socialite.User() must be called in the callback request.");
        if (!stateless)
        {
            var expected = await Session.Pull<string>(StateKey);
            if (expected is null || expected != request.Query["state"].ToString()) throw new InvalidStateException();
        }
        if (request.Query["error"].ToString() is { Length: > 0 } error)
            throw new InvalidOperationException($"The provider refused the login: {error} {request.Query["error_description"]}".Trim());
        var code = request.Query["code"].ToString();
        if (code.Length == 0) throw new InvalidOperationException("The callback has no authorization code.");

        var response = await Http.AsForm().AcceptJson().Post(TokenUrl, new Dictionary<string, string>
        {
            ["client_id"] = ClientId, ["client_secret"] = ClientSecret, ["code"] = code,
            ["redirect_uri"] = RedirectUrl, ["grant_type"] = "authorization_code",
        });
        var json = response.Json();
        var token = json?["access_token"]?.GetValue<string>()
            ?? throw new InvalidOperationException($"The provider returned no access token: {response.Body}");
        var user = await UserFromToken(token, json!);
        return user with
        {
            RefreshToken = json?["refresh_token"]?.GetValue<string>(),
            ExpiresIn = json?["expires_in"]?.GetValue<int>(),
        };
    }
}

/// <summary>The OAuth state in the callback did not match the session (an old or forged callback).</summary>
public sealed class InvalidStateException() : Exception("The OAuth state is missing or does not match. Start the login again.");

public sealed class GitHubProvider(IConfigurationSection config) : SocialiteProvider(config)
{
    protected override string AuthorizeUrl => "https://github.com/login/oauth/authorize";
    protected override string TokenUrl => "https://github.com/login/oauth/access_token";
    protected override IEnumerable<string> DefaultScopes => ["user:email"];

    protected override async Task<SocialiteUser> UserFromToken(string token, JsonNode tokenResponse)
    {
        var api = Http.WithToken(token).AcceptJson().WithHeaders(new Dictionary<string, string> { ["User-Agent"] = "DotBlaze" });
        var user = (await api.Get("https://api.github.com/user")).Throw().Json()!;
        var email = user["email"]?.GetValue<string>();
        if (email is null)
        {
            // A private email: ask for the primary verified one.
            var emails = (await api.Get("https://api.github.com/user/emails")).Json()?.AsArray();
            email = emails?.FirstOrDefault(e => e?["primary"]?.GetValue<bool>() == true && e?["verified"]?.GetValue<bool>() == true)?["email"]?.GetValue<string>();
        }
        return new SocialiteUser
        {
            Id = user["id"]!.ToString(),
            Nickname = user["login"]?.GetValue<string>(),
            Name = user["name"]?.GetValue<string>(),
            Email = email,
            Avatar = user["avatar_url"]?.GetValue<string>(),
            Token = token,
            Raw = user,
        };
    }
}

public sealed class GoogleProvider(IConfigurationSection config) : SocialiteProvider(config)
{
    protected override string AuthorizeUrl => "https://accounts.google.com/o/oauth2/v2/auth";
    protected override string TokenUrl => "https://oauth2.googleapis.com/token";
    protected override IEnumerable<string> DefaultScopes => ["openid", "profile", "email"];

    protected override async Task<SocialiteUser> UserFromToken(string token, JsonNode tokenResponse)
    {
        var user = (await Http.WithToken(token).AcceptJson().Get("https://www.googleapis.com/oauth2/v3/userinfo")).Throw().Json()!;
        return new SocialiteUser
        {
            Id = user["sub"]!.GetValue<string>(),
            Name = user["name"]?.GetValue<string>(),
            Email = user["email_verified"]?.GetValue<bool>() == true ? user["email"]?.GetValue<string>() : null,
            Avatar = user["picture"]?.GetValue<string>(),
            Token = token,
            Raw = user,
        };
    }
}

/// <summary>
/// Microsoft Entra ID and personal accounts. Any Entra administrator can put any address in a user's <c>mail</c>, so with a
/// shared tenant (common, organizations, consumers) <see cref="SocialiteUser.Email"/> is only set when Microsoft vouches for
/// it: a personal account, or the <c>xms_edov</c> optional claim. With one tenant configured, its directory is trusted.
/// </summary>
public sealed class MicrosoftProvider(IConfigurationSection config) : SocialiteProvider(config)
{
    string Tenant => Config["tenant"] is { Length: > 0 } tenant ? Uri.EscapeDataString(tenant) : "common";
    protected override string AuthorizeUrl => $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/authorize";
    protected override string TokenUrl => $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/token";
    protected override IEnumerable<string> DefaultScopes => ["openid", "email", "User.Read"];

    protected override async Task<SocialiteUser> UserFromToken(string token, JsonNode tokenResponse)
    {
        var user = (await Http.WithToken(token).AcceptJson().Get("https://graph.microsoft.com/v1.0/me")).Throw().Json()!;
        var principal = user["userPrincipalName"]?.GetValue<string>();
        var email = SharedTenant ? VerifiedEmail(tokenResponse) : DirectoryEmail(user["mail"]?.GetValue<string>(), principal);
        return new SocialiteUser
        {
            Id = user["id"]!.GetValue<string>(),
            Name = user["displayName"]?.GetValue<string>(),
            Nickname = principal,
            Email = string.IsNullOrWhiteSpace(email) ? null : email,
            Token = token,
            Raw = user,
        };
    }

    const string PersonalAccounts = "9188040d-6c67-4c5b-b112-36a304b66dad";

    bool SharedTenant => Tenant.ToLowerInvariant() is "common" or "organizations" or "consumers" or PersonalAccounts;

    /// <summary>A guest's address comes from another directory, so it is not the tenant's to vouch for.</summary>
    static string? DirectoryEmail(string? mail, string? principal) =>
        principal?.Contains("#EXT#", StringComparison.OrdinalIgnoreCase) == true ? null
        : string.IsNullOrWhiteSpace(mail) ? principal : mail;

    /// <summary>The ID token's email, when its domain owner is verified. It came straight from Microsoft over TLS, so its signature needs no check.</summary>
    static string? VerifiedEmail(JsonNode tokenResponse)
    {
        if (tokenResponse["id_token"]?.GetValue<string>().Split('.') is not [_, var payload, _]) return null;
        JsonNode? claims;
        try { claims = JsonNode.Parse(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(payload)); }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException) { return null; }
        var verified = claims?["tid"]?.ToString() == PersonalAccounts || claims?["xms_edov"]?.ToString() is "1" or "true" or "True";
        return verified ? claims!["email"]?.ToString() : null;
    }
}
