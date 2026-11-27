# Social Login

- [Introduction](#introduction)
- [Configuration](#configuration)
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

Social login lets users log in with an account they already have, like Laravel Socialite. DotBlaze has GitHub and Google built in, speaks OAuth 2 for any other provider, and makes its HTTP calls with the [`Http`](http-client.md) client, so they can be faked in tests.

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

Find or create your user and log them in. From the sample app:

```csharp
var user = await User.Where(u => u.Email == social.Email).First()
           ?? await User.Create(new { Name = social.Name ?? social.Nickname ?? social.Email, social.Email, Password = Str.Random(40) });
if (user.EmailVerifiedAt is null)
{
    user.EmailVerifiedAt = DateTime.UtcNow;   // the provider verified the address
    await user.Save();
}
await Auth.Login(user, remember: true);
```

Users with [two-factor authentication](two-factor.md) should still get the challenge, as the sample's controller does.

<a name="scopes-and-parameters"></a>

### Scopes and Parameters

```csharp
return await Socialite.Driver("github").Scopes("read:org", "repo").Redirect();        // in addition to the defaults
return await Socialite.Driver("github").SetScopes("read:user").Redirect();            // instead of them
return await Socialite.Driver("google").With(new { prompt = "select_account" }).Redirect();
```

GitHub asks for `user:email` by default (to read a private address), Google for `openid profile email`.

<a name="stateless-authentication"></a>

### Stateless Authentication

`Stateless()` skips the state check, for APIs without a session.

<a name="retrieving-user-details"></a>

## Retrieving User Details

`SocialiteUser` has `Id`, `Name`, `Nickname`, `Email` (null when the provider has no verified address), `Avatar`, `Token`, `RefreshToken`, `ExpiresIn`, and `Raw`, the provider's own JSON.

<a name="other-providers"></a>

## Other Providers

Subclass `SocialiteProvider` with the provider's URLs and how to read its user, and register it:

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
