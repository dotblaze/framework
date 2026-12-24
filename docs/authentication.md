# Authentication

- [Introduction](#introduction)
- [Complete Example: Generated Login Flow](#complete-example)
    - [Configuration](#configuration)
    - [The User Model](#the-user-model)
- [Authentication Quickstart](#authentication-quickstart)
    - [Routes](#routes)
    - [Registering Users](#registering-users)
    - [Retrieving the Authenticated User](#retrieving-the-authenticated-user)
    - [Protecting Routes](#protecting-routes)
    - [Redirecting to the Intended URL](#redirecting-to-the-intended-url)
- [Manually Authenticating Users](#authenticating-users)
    - [Remembering Users](#remembering-users)
    - [Logging In a User Instance](#logging-in-a-user-instance)
- [Logging Out](#logging-out)
    - [Logging Out Other Devices](#logging-out-other-devices)
- [Several Guards](#several-guards)
- [Password Confirmation](#password-confirmation)
- [More Authentication Features](#more-authentication-features)

<a name="introduction"></a>

## Introduction

DotBlaze's authentication is modelled on Laravel's session guard and Breeze, integrated with ASP.NET Core authentication using the `Session` scheme. It does not use ASP.NET Core Identity. The framework provides the `Auth` facade, the `auth`, `guest`, and `verified` middleware, "remember me" tokens, the [`Password`](passwords.md) broker, and password [hashing](hashing.md); the controllers and views are your own code. Run `dotblaze make:auth` to add a complete, tested implementation to your application: it copies the sample blog's login, registration, [password reset](passwords.md), and [email verification](verification.md) controllers, requests, views, and `routes/auth.cs`, and registers the routes in `RouteServiceProvider` (see [console](console.md#authentication-scaffolding)).

Related pages: [Authorization](authorization.md) (Gate and policies), [Resetting Passwords](passwords.md), [Email Verification](verification.md), and [Rate Limiting](rate-limiting.md) (login throttling).

<a name="configuration"></a>

### Configuration

Authentication is configured in `config/Auth.cs`:

```csharp
public class AuthConfig : ConfigFile
{
    public override object Values() => new
    {
        home = "/",
        login = "/login",
        remember_days = 400,
        passwords = new { expire = 60, throttle = 60 },
        verification = new { expire = 60 },
    };
}
```

| Key | Default | Description |
|---|---|---|
| `home` | `/` | Where the `guest` middleware sends users who are already logged in. |
| `login` | `/login` | Where the `auth` middleware sends guests. |
| `remember_days` | `400` | How long the "remember me" cookie lasts. |
| `passwords.expire`, `passwords.throttle` | `60`, `60` | Reset token lifetime (minutes) and the wait between reset emails (seconds). See [passwords](passwords.md#configuration). |
| `verification.expire` | `60` | Lifetime of email verification links in minutes. |
| `password_timeout` | `10800` | Seconds a [password confirmation](#password-confirmation) lasts. |
| `model` | (auto) | Full type name of the user model, only needed if several types implement `IAuthenticatable`. |
| `guard`, `guards` | `web`, (none) | The name of the default guard, and [more guards](#several-guards) with their own user model. |

Login uses the [session driver](session.md#configuration) in `config/Session.cs`: `memory`, `redis`, `database`, or `cookie`. The session cookie defaults to `.dotblaze.session`; the "remember me" cookie is `.dotblaze.remember`. `session.lifetime` controls the sliding lifetime of both session data and login. There is no separate `.dotblaze.auth` ticket. See [session upgrading notes](session.md#authentication-and-upgrading) when migrating an existing app.

<a name="the-user-model"></a>

### The User Model

Any [model](models.md) that implements `IAuthenticatable` can log in. By default DotBlaze uses its `Id` and `Password` properties:

```csharp
namespace DotBlazeApp.Models;

public class User : Model<User>, IAuthenticatable, INotifiable, ICanResetPassword, IMustVerifyEmail
{
    public long Id { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable] public string Email { get; set; } = "";
    public DateTime? EmailVerifiedAt { get; set; }
    [Fillable, Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";
    [Hidden] public string? RememberToken { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
```

`RememberToken` (the `remember_token` column, `t.RememberToken()` in a migration) is needed for "remember me". `INotifiable`, `ICanResetPassword`, and `IMustVerifyEmail` are for [notifications](notifications.md), [password reset](passwords.md), and [email verification](verification.md); leave out the ones you do not use.

The `Hashed` cast hashes the password when the model is saved (an already hashed value is left alone), and `[Hidden]` keeps it out of JSON. If your properties are named differently, implement the interface's methods yourself:

```csharp
public class Member : Model<Member>, IAuthenticatable
{
    public long MemberId { get; set; }
    public string PasswordHash { get; set; } = "";

    public object GetAuthIdentifier() => MemberId;
    public string GetAuthPassword() => PasswordHash;
}
```

DotBlaze finds the user type automatically when exactly one type in your application implements `IAuthenticatable`. With more than one, set `model` in `config/Auth.cs` to the full type name (for example `model = "DotBlazeApp.Models.User"`), and give the others a [guard](#several-guards).

<a name="authentication-quickstart"></a>

## Authentication Quickstart

<a name="routes"></a>

### Routes

```csharp
Route.Middleware("guest").Group(() =>
{
    Route.Get<AuthController>("/login", c => c.ShowLogin).Name("login");
    Route.Post<AuthController>("/login", c => c.Login);
    Route.Get<AuthController>("/register", c => c.ShowRegister).Name("register");
    Route.Post<AuthController>("/register", c => c.Register);
});

Route.Middleware("auth").Group(() =>
{
    Route.Post<AuthController>("/logout", c => c.Logout).Name("logout");
});

Route.Middleware("auth", "verified").Group(() =>
{
    Route.Resource<PostController>("/posts", parameter: "post");
});
```

`routes/auth.cs` from `make:auth` also has the [password reset](passwords.md#routing) and [verification](verification.md#verification-routing) routes.

<a name="registering-users"></a>

### Registering Users

```csharp
using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class AuthController : BaseController
{
    // Where users go after logging in or registering.
    const string Home = "/posts";

    // Failed logins allowed per email and IP address before the form is locked for a minute.
    const int MaxAttempts = 5;

    public IActionResult ShowLogin() => View("Login");

    public async Task<IActionResult> Login(LoginRequest request)
    {
        var key = $"login:{request.Email.ToLowerInvariant()}|{HttpContext.Connection.RemoteIpAddress}";
        if (await RateLimiter.TooManyAttempts(key, MaxAttempts))
        {
            var seconds = await RateLimiter.AvailableIn(key);
            return Back().WithErrors(new { Email = $"Too many login attempts. Please try again in {seconds} seconds." }).WithInput();
        }

        var user = await Auth.Validate(new { request.Email, request.Password });
        if (user is null)
        {
            await RateLimiter.Hit(key);
            return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
        }
        await RateLimiter.Clear(key);

        if (user is ITwoFactorAuthenticatable twoFactor && TwoFactor.Enabled(twoFactor))
        {
            await TwoFactor.Challenge(twoFactor, request.Remember);
            return RedirectRoute("two-factor.login");
        }
        await Auth.Login(user, request.Remember);
        return Intended(Home);
    }

    public IActionResult ShowRegister() => View("Register");

    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = await Models.User.Create(new { request.Name, request.Email, request.Password });
        await user.SendEmailVerificationNotification();
        await Auth.Login(user);
        return RedirectTo(Home);
    }

    public async Task<IActionResult> Logout()
    {
        await Auth.Logout();
        return RedirectTo("/");
    }
}
```

Registration sends the [verification email](verification.md); failed logins are [throttled](rate-limiting.md#throttling-logins).

`LoginRequest` and `RegisterRequest` are [form requests](validation.md#creating-form-requests). The login form posts `Email`, `Password`, and a `Remember` checkbox:

```html
<form method="post" action="{{ Route("login") }}">
    @csrf
    <input type="email" name="Email" value="{{ Old("Email") }}" />
    @if (Error("Email") is string error)  <span>{{ error }}</span> @endif
    <input type="password" name="Password" />
    <label><input type="checkbox" name="Remember" value="true" /> Remember me</label>
    <button type="submit">Log in</button>
</form>
```

> [!NOTE]
> Inside the `SampleApp.Controllers` namespace, `User` refers to the controller's `User` property (the `ClaimsPrincipal`), so the model is written as `Models.User`.

<a name="retrieving-the-authenticated-user"></a>

### Retrieving the Authenticated User

```csharp
if (Auth.Check()) { /* logged in */ }
if (Auth.Guest()) { /* not logged in */ }

var user = Auth.User<User>();   // the User model, or null
var id = Auth.Id();             // the identifier as object, or null
```

The user is loaded from the database once per request, so `Auth.User<User>()` returns current data. If the user's row has been deleted, the cookie is cleared and the request continues as a guest. The facade works in controllers, views, middleware, and form requests:

```html
@if (Auth.Check())
    <span>{{ Auth.User<User>()!.Name }}</span>
@endif
```

<a name="protecting-routes"></a>

### Protecting Routes

Attach the `auth` middleware to routes that need a logged-in user, and `guest` to pages only guests should see. Guests hitting an `auth` route are redirected to `login`; JSON requests get `401`. See [middleware](middleware.md#built-in-middleware).

<a name="redirecting-to-the-intended-url"></a>

### Redirecting to the Intended URL

When the `auth` middleware redirects a `GET` request, it remembers the URL. After a successful login, `Intended(fallback)` redirects there, or to the fallback when nothing was remembered:

```csharp
return Intended("/posts");
```

<a name="authenticating-users"></a>

## Manually Authenticating Users

`Auth.Attempt` takes the credentials as an anonymous object (or dictionary). The `Password` entry is checked against the stored hash; every other entry must equal the matching model property:

```csharp
if (await Auth.Attempt(new { request.Email, request.Password }))
{
    return Intended("/posts");
}
```

Extra conditions are just more properties: `new { request.Email, request.Password, Active = true }` only logs in active users (assuming the model has an `Active` property). It returns `true` and logs the user in when the credentials match, `false` otherwise. Credentials without a `Password`, or with a name that is not a model property, throw an `ArgumentException`.

When no user matches, DotBlaze still checks the password against a dummy hash, so the response time does not reveal whether an email address is registered.

<a name="remembering-users"></a>

### Remembering Users

Pass `true` as the second argument to keep the user logged in after the browser closes:

```csharp
await Auth.Attempt(new { request.Email, request.Password }, remember: true);
```

Like Laravel, the login cookie itself still ends with the browser session (or after `lifetime` minutes of inactivity). "Remember me" adds a second, encrypted `.dotblaze.remember` cookie that lasts `remember_days` and holds the user id, a random token stored in the `remember_token` column, and a fingerprint of the password hash. When a request arrives without a valid login cookie, DotBlaze logs the user in again from it. The cookie stops working when:

- the user logs out (a new token is saved, which logs out every remembered device), or
- the password changes (the fingerprint no longer matches).

A user model without a `RememberToken` property throws when `remember` is `true`.

Login tickets also contain a fingerprint of the password hash. Each HTTP request checks it against the current user: changing or resetting the password invalidates existing login tickets and clears their session on the next request. Tickets issued before this protection was added are rejected too; plan for users to sign in again after upgrading. This does not revoke personal API tokens or disconnect already-open WebSocket connections.

<a name="logging-in-a-user-instance"></a>

### Logging In a User Instance

To log in a user you already have, for example right after registration:

```csharp
await Auth.Login(user);
await Auth.Login(user, remember: true);
```

<a name="logging-out"></a>

## Logging Out

```csharp
public async Task<IActionResult> Logout()
{
    await Auth.Logout();
    return RedirectTo("/");
}
```

Logging out also deletes the "remember me" cookie, replaces the user's remember token, and clears the [session](session.md) (logging in gives the session a new id). Log out from a `POST` route with a CSRF-protected form, never from a link:

```html
<form method="post" action="{{ Route("logout") }}">
    @csrf
    <button type="submit">Log out</button>
</form>
```

<a name="logging-out-other-devices"></a>

### Logging Out Other Devices

`Auth.LogoutOtherDevices` ends the user's logins in every other browser, "remember me" cookies included, and keeps this one. Ask for the current password; the method returns `false` when it is wrong:

```csharp
if (!await Auth.LogoutOtherDevices(request.Password))
    return Back().WithErrors(new { Password = "The provided password is incorrect." });
```

It hashes the same password again, so the fingerprint in the other logins no longer matches. [API tokens](api-tokens.md) keep working; revoke them separately. A model that stores its hash in a property not named `Password` must also implement `SetAuthPassword(string hash)`.

<a name="several-guards"></a>

## Several Guards

An application can have separate logins for different kinds of users, for example customers and staff. Each login is a guard with its own user model. The settings outside `guards` belong to the default guard, which is called `web`; add the others in `config/Auth.cs`:

```csharp
home = "/",
login = "/login",
model = "DotBlazeApp.Models.User",
guards = new
{
    staff = new { model = "DotBlazeApp.Models.Employee", login = "/staff/login", home = "/staff" },
},
```

`model` is required for every guard except the default; `login` and `home` fall back to the default guard's. To give the default guard another name, set `guard = "customers"`.

Name the guard in the `auth` and `guest` [middleware](middleware.md#built-in-middleware):

```csharp
Route.Middleware("guest:staff").Group(() =>
{
    Route.Get<StaffLoginController>("/staff/login", c => c.Show);
    Route.Post<StaffLoginController>("/staff/login", c => c.Login);
});
Route.Middleware("auth:staff").Group(() => Route.Get<StaffController>("/staff", c => c.Index));
```

The middleware also makes that guard the current one, so `Auth.User<Employee>()`, `Auth.Attempt(...)`, `Auth.Logout()`, `password.confirm`, and the [Gate](authorization.md) use it for the rest of the request. `auth:staff,web` accepts either login and uses the first guard that has a user. Use `Auth.Guard` for a guard that is not the current one, or `Auth.ShouldUse("staff")` to switch yourself:

```csharp
var employee = Auth.Guard("staff").User<Employee>();
await Auth.Guard("staff").Login(employee);
await Auth.Guard("staff").Logout();
```

A visitor can be logged in with several guards at once. They share one session: logging out of one guard removes only its login, and logging out of the last one clears the session. Each guard has its own "remember me" cookie. In tests, pass the guard to [`ActingAs`](testing.md): `app.Client().ActingAs(employee, "staff")`.

> [!NOTE]
> [Password resets](passwords.md) look for the email address with the current guard, so put the reset routes of another guard in a `guest:staff` group. [Panels](panel.md), [broadcasting](broadcasting.md) channels, and ASP.NET Core's `HttpContext.User` always use the default guard.

<a name="password-confirmation"></a>

## Password Confirmation

Some pages should ask for the password again, even from a logged-in user: account deletion, changing an email address, billing. Put the `password.confirm` [middleware](middleware.md) on them (after `auth`). A user who has not confirmed their password in the last three hours (`auth.password_timeout`) is sent to the `password.confirm` route, and back afterwards; JSON requests get `423 Locked`. From the sample app:

```csharp
Route.Get<AccountController>("/settings", c => c.Show).Name("settings").Middleware("password.confirm");
Route.Delete<AccountController>("/settings/account", c => c.Destroy).Name("account.destroy").Middleware("password.confirm");
```

`dotblaze make:auth` adds the confirmation screen (`ConfirmablePasswordController` and `auth/ConfirmPassword.blade.html`) and its routes. The controller checks the password with `Auth.ValidatePassword` and records the confirmation in the session with `Auth.PasswordConfirmed()`:

```csharp
public async Task<IActionResult> Store([FromForm] string? password)
{
    if (string.IsNullOrEmpty(password) || !Auth.ValidatePassword(password))
        return Back().WithErrors(new { Password = "The provided password is incorrect." });

    await Auth.PasswordConfirmed();
    return Intended("/");
}
```

To send users to another route, name it: `password.confirm:account.confirm`.

<a name="more-authentication-features"></a>

## More Authentication Features

- [API tokens](api-tokens.md) for scripts and mobile apps (`Authorization: Bearer`), with abilities.
- [Two-factor authentication](two-factor.md) with authenticator apps and recovery codes.
- [Passkeys](passkeys.md): log in with a fingerprint, face, or security key.
- [Social login](socialite.md) with GitHub, Google, Microsoft, and other OAuth providers.

<a name="complete-example"></a>

## Complete Example: Generated Login Flow

Follow [application creation](examples.md#create-the-application), including `dotblaze make:auth`. It supplies complete login/register requests, controllers, Blade forms, password confirmation, reset, verification, social login, and two-factor challenge routes. Run:

```shell
dotblaze migrate
dotblaze db:seed
dotblaze route:list
dotblaze serve
```

Open `/login`, use `test@example.com` / `password`, and visit the walkthrough's `/posts`. To show the login state, add this inside the Blade layout's body:

```html
@auth
    <p>Signed in as {{ Auth.User<Blog.Models.User>()!.Name }}</p>
    <form method="post" action="{{ Route('logout') }}">
        @csrf
        <button type="submit">Log out</button>
    </form>
@else
    <a href="{{ Route('login') }}">Log in</a>
@endauth
```

Expected: the name appears after login; after logout `/posts` redirects to `/login`. Invalid credentials stay on the form with errors; repeated failures are throttled. Keep the generated `Auth.Validate → TwoFactor.Challenge → Auth.Login` sequence for users with two-factor authentication. `Auth.Attempt` is a lower-level immediate login operation, not a complete replacement for that sequence.

The [sample auth controller](../samples/SampleApp/app/Http/Controllers/AuthController.cs) and [`AuthFeaturesTest.cs`](../tests/SampleApp.Tests/AuthFeaturesTest.cs) provide the complete executable flow. `ActingAs` tests authorization but does not exercise password validation; use the generated login form or those auth tests for sign-in behavior.

