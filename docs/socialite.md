# Social Login

- [Introduction](#introduction)
- [Complete Example: Generated OAuth Login](#complete-example)
- [Configuration](#configuration)
    - [Microsoft](#microsoft)
- [Authentication](#authentication)
    - [Routing](#routing)
    - [Authentication and Storage](#authentication-and-storage)
    - [Scopes and Parameters](#scopes-and-parameters)
    - [Stateless Authentication](#stateless-authentication)
- [Retrieving User Details](#retrieving-user-details)
- [Other Providers](#other-providers)
- [Testing](#testing)

<a name="introduction"></a>

## Introduction

Social login lets users log in with an account they already have, like Laravel Socialite. DotBlaze has GitHub, Google, and Microsoft built in, speaks OAuth 2 for any other provider, and makes its HTTP calls with the [`Http`](http-client.md) client, so they can be faked in tests.

<a name="configuration"></a>

## Configuration

Create an OAuth app at the provider and put its credentials in `config/Services.cs`. The callback URL is made absolute with `app.url`:

```csharp
public class ServicesConfig : ConfigFile
{
    public override object Values() => new
    {
        github = new
        {
            client_id = Env("GITHUB_CLIENT_ID"),
            client_secret = Env("GITHUB_CLIENT_SECRET"),
            redirect = "/auth/github/callback",
        },
    };
}
```

`Socialite.Configured("github")` tells whether a client id is set; the sample's login page shows its buttons only then.

<a name="microsoft"></a>

### Microsoft

Register an application in Microsoft Entra ID, choose its supported account types, and add a **Web** redirect URI matching your absolute callback URL (for example, `https://example.com/auth/microsoft/callback`). Create a client secret and configure:

```csharp
microsoft = new
{
    client_id = Env("MICROSOFT_CLIENT_ID"),
    client_secret = Env("MICROSOFT_CLIENT_SECRET"),
    redirect = "/auth/microsoft/callback",
    tenant = Env("MICROSOFT_TENANT", "common"),
},
```

Use the application's client ID and the client secret **value** in `.env`:

```dotenv
MICROSOFT_CLIENT_ID=
MICROSOFT_CLIENT_SECRET=
MICROSOFT_TENANT=common
```

The optional `tenant` defaults to `common` (personal Microsoft accounts and work/school accounts). Use `consumers` for personal accounts, `organizations` for work/school accounts, or a tenant ID/domain for a single tenant. The app registration's supported account types must match.

```csharp
public Task<IActionResult> ToMicrosoft() => Socialite.Driver("microsoft").Redirect();
// In the callback:
var microsoft = await Socialite.Driver("microsoft").User();
```

The driver uses Microsoft identity platform v2 endpoints, the `openid` and `email` scopes, and the delegated `User.Read` permission to retrieve the profile from Microsoft Graph `/v1.0/me`. `Id` is the Graph user ID, `Name` is `displayName`, `Nickname` is `userPrincipalName`, and `Email` is described below. Graph does not return a public avatar URL, so `Avatar` is null.

**`Email` is null unless it can be trusted.** The administrator of any Entra tenant can put any address in a user's `mail`, so matching accounts with it would let them log in as your users:

- With a shared tenant (`common`, `organizations`, or `consumers`), `Email` is the ID token's address, and only for a personal Microsoft account or when the token has a true `xms_edov` claim ("email domain owner verified"). To accept work and school accounts, add the optional claims `email` and `xms_edov` to the ID token in your app registration. Without them these users have no `Email`, and the generated controller refuses their first login.
- With one tenant ID or domain, you trust that directory: `Email` is `mail`, falling back to `userPrincipalName`. Guests (`#EXT#`) have no `Email`.

The unchecked values stay available in `Raw`, for display only.

Add `.Scopes("offline_access")` when you need Microsoft to issue a refresh token. `RefreshToken` and `ExpiresIn` are populated from the token response; tokens are not refreshed automatically.

<a name="authentication"></a>

## Authentication

<a name="routing"></a>

### Routing

Two routes: one sends the user to the provider, the other receives them back. `dotblaze make:auth` adds them, with `SocialiteController`:

```csharp
Route.Get<SocialiteController>("/auth/{provider}/redirect", c => c.ToProvider).Name("socialite.redirect");
Route.Get<SocialiteController>("/auth/{provider}/callback", c => c.Callback).Name("socialite.callback");
```

```csharp
public Task<IActionResult> ToProvider(string provider) => Socialite.Driver(provider).Redirect();

public async Task<IActionResult> Callback(string provider)
{
    var github = await Socialite.Driver(provider).User();
    ...
}
```

`Redirect` keeps a random state in the session; `User()` checks it (an old or forged callback throws `InvalidStateException`), exchanges the code for an access token, and fetches the user.

<a name="authentication-and-storage"></a>

### Authentication and Storage

Identify a returning user by the provider's `Id`, not by email: an address can change hands, and not every provider checks it. `make:auth` adds a `social_accounts` table (`provider`, `provider_id`, `user_id`) for this. From the sample app:

```csharp
var account = await SocialAccount.Where(a => a.Provider == provider && a.ProviderId == social.Id).First();
var user = account is null ? null : await User.Find(account.UserId);
if (user is null)
{
    if (social.Email is null) return RedirectRoute("login").WithErrors(new { Email = "Your account has no verified email address." });
    user = await Link(provider, social, account ?? new SocialAccount());   // find or create the user by the verified email, and save the link
}
```

The email is only used on the first login. When it belongs to an existing account whose own address was **never verified**, someone else may have registered it in advance, so `Link` first replaces the password and remember token (which ends existing sessions) and removes API tokens, two-factor authentication, and other linked accounts. The owner can set a password again with "forgot password". An account with a verified email keeps everything.

Users with [two-factor authentication](two-factor.md) should still get the challenge, as the sample's controller does.

<a name="scopes-and-parameters"></a>

### Scopes and Parameters

```csharp
return await Socialite.Driver("github").Scopes("read:org", "repo").Redirect();        // in addition to the defaults
return await Socialite.Driver("github").SetScopes("read:user").Redirect();            // instead of them
return await Socialite.Driver("google").With(new { prompt = "select_account" }).Redirect();
```

GitHub asks for `user:email` by default (to read a private address), Google for `openid profile email`, and Microsoft for `openid email User.Read`.

<a name="stateless-authentication"></a>

### Stateless Authentication

`Stateless()` skips the state check, for APIs without a session.

<a name="retrieving-user-details"></a>

## Retrieving User Details

`SocialiteUser` has `Id`, `Name`, `Nickname`, `Email` (null when the provider does not vouch for it), `Avatar`, `Token`, `RefreshToken`, `ExpiresIn`, and `Raw`, the provider's own JSON.

<a name="other-providers"></a>

## Other Providers

Subclass `SocialiteProvider` with the provider's URLs and how to read its user, and register it. Return an `Email` only if the provider verified it; otherwise leave it null:

```csharp
public sealed class GitLabProvider(IConfigurationSection config) : SocialiteProvider(config)
{
    protected override string AuthorizeUrl => "https://gitlab.com/oauth/authorize";
    protected override string TokenUrl => "https://gitlab.com/oauth/token";
    protected override IEnumerable<string> DefaultScopes => ["read_user"];

    protected override async Task<SocialiteUser> UserFromToken(string token, JsonNode tokenResponse)
    {
        var user = (await Http.WithToken(token).Get("https://gitlab.com/api/v4/user")).Throw().Json()!;
        return new SocialiteUser { Id = user["id"]!.ToString(), Name = user["name"]?.GetValue<string>(), Email = user["email"]?.GetValue<string>(), Token = token, Raw = user };
    }
}

// AppServiceProvider.Boot
Socialite.Extend("gitlab", config => new GitLabProvider(config));
```

<a name="testing"></a>

## Testing

Fake the provider's endpoints with `Http.Fake`; the fake reaches the requests of the [test client](http-tests.md#fakes-and-http-tests):

```csharp
Http.Fake(new()
{
    ["github.com/login/oauth/access_token"] = Http.Response(new { access_token = "gho_token" }),
    ["api.github.com/user"] = Http.Response(new { id = 42, login = "octocat", name = "The Octocat", email = "octo@example.com" }),
});

var browser = app.Client();
var redirect = await browser.Get("/auth/github/redirect");
var state = Regex.Match(redirect.Location!, "state=([^&]+)").Groups[1].Value;
(await browser.Get($"/auth/github/callback?code=abc&state={state}")).AssertRedirect("/posts");
```

<a name="complete-example"></a>

## Complete Example: Generated OAuth Login

Use `dotblaze make:auth` in the [Blog application](examples.md#create-the-application). The generated `SocialiteController` supplies provider allowlisting, missing-email handling, OAuth error handling, user persistence, and the two-factor challenge. Keep those checks when adapting the smaller reference excerpts.

Set the GitHub client ID, client secret, and callback URL read by the existing `config/Services.cs` (see [configuration](#configuration)). Register that **exact** callback URL with GitHub, including scheme, host, port, and `/auth/github/callback`. Then run:

```shell
dotblaze migrate
dotblaze serve
```

Open `/auth/github/redirect` in a browser and authorize the application. Expected: the callback creates or finds the user, then redirects to the application's home or two-factor challenge. An unconfigured provider returns 404; a callback without the matching session state fails. Do not call `Stateless()` to fix a lost browser cookie.

The complete source is [`SocialiteController.cs`](../samples/SampleApp/app/Http/Controllers/SocialiteController.cs); executable provider-response and state checks are in [`SocialiteTest.cs`](../tests/DotBlaze.Tests/SocialiteTest.cs) and [`AuthPackagesTest.cs`](../tests/SampleApp.Tests/AuthPackagesTest.cs). The generated controller's account matching assumes the configured provider has verified the email; custom provider adapters must enforce that contract before returning a usable email.
