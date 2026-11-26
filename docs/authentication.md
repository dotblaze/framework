# Authentication

- [Introduction](#introduction)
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
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

DotBlaze's authentication is modelled on Laravel's session guard and Breeze, built on ASP.NET Core cookie authentication. It does not use ASP.NET Core Identity. The framework provides the `Auth` facade, the `auth` and `guest` middleware, and password [hashing](hashing.md); the login and registration controllers and views are your own code. The sample blog in `samples/SampleApp` contains a complete, tested implementation you can copy.

<a name="configuration"></a>

### Configuration

Authentication is configured in `config/auth.json`:

```json
{
  "home": "/",
  "login": "/login",
  "lifetime": 120
}
```

| Key | Default | Description |
|---|---|---|
| `home` | `/` | Where the `guest` middleware sends users who are already logged in. |
| `login` | `/login` | Where the `auth` middleware sends guests. |
| `lifetime` | `120` | Cookie lifetime in minutes. The expiry slides: it is renewed while the user is active. |
| `model` | (auto) | Full type name of the user model, only needed if several types implement `IAuthenticatable`. |

The authentication cookie is named `.dotblaze.auth`.

<a name="the-user-model"></a>

### The User Model

Any [model](models.md) that implements `IAuthenticatable` can log in. By default DotBlaze uses its `Id` and `Password` properties:

```csharp
namespace DotBlazeApp.Models;

public class User : Model<User>, IAuthenticatable
{
    public long Id { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable] public string Email { get; set; } = "";
    [Fillable, Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
```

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

DotBlaze finds the user type automatically when exactly one type in your application implements `IAuthenticatable`. With more than one, set `model` in `config/auth.json` to the full type name (for example `"DotBlazeApp.Models.User"`).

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
    Route.Resource<PostController>("/posts", parameter: "post");
});
```

<a name="registering-users"></a>

### Registering Users

```csharp
using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class AuthController : BaseController
{
    public IActionResult ShowLogin() => View("Login");

    public async Task<IActionResult> Login(LoginRequest request)
    {
        if (await Auth.Attempt(new { request.Email, request.Password }, request.Remember))
            return Intended("/posts");

        return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
    }

    public IActionResult ShowRegister() => View("Register");

    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var user = await Models.User.Create(new { request.Name, request.Email, request.Password });
        await Auth.Login(user);
        return RedirectTo("/posts");
    }

    public async Task<IActionResult> Logout()
    {
        await Auth.Logout();
        return RedirectTo("/");
    }
}
```

`LoginRequest` and `RegisterRequest` are [form requests](validation.md#creating-form-requests). The login form posts `Email`, `Password`, and a `Remember` checkbox:

```html
<form method="post" action="@Route("login")">
    @Csrf()
    <input type="email" name="Email" value="@Old("Email")" />
    @if (Error("Email") is string error) { <span>@error</span> }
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
{
    <span>@(Auth.User<User>()!.Name)</span>
}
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

> [!NOTE]
> "Remember me" currently makes the authentication cookie persistent; it is still bound by the `lifetime` setting (sliding). Laravel-style long-lived remember tokens stored on the users table are planned for Phase 7.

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

Log out from a `POST` route with a CSRF-protected form, never from a link:

```html
<form method="post" action="@Route("logout")">
    @Csrf()
    <button type="submit">Log out</button>
</form>
```

<a name="not-yet-available"></a>

## Not Yet Available

> [!NOTE]
> Planned for Phase 7: authorization with `Gate` and policies (including `.Can()` on routes), long-lived remember-me tokens, login rate limiting, password reset, and email verification. The `make:auth` scaffolding (copying the sample's controllers and views into your app) is planned for Phase 6. API token authentication is planned for a later, separate package. Until then, use the sample app's `AuthController` and views as your starting point.
