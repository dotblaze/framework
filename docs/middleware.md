# Middleware

- [Introduction](#introduction)
- [Built-in Middleware](#built-in-middleware)
    - [Authenticate (`auth`)](#authenticate)
    - [Redirect If Authenticated (`guest`)](#redirect-if-authenticated)
    - [Ensure Email Is Verified (`verified`)](#ensure-email-is-verified)
    - [Validate Signature (`signed`)](#validate-signature)
- [Defining Middleware](#defining-middleware)
    - [Middleware Parameters](#middleware-parameters)
- [Registering Middleware](#registering-middleware)
    - [Middleware Aliases](#middleware-aliases)
    - [Assigning Middleware to Routes](#assigning-middleware-to-routes)
    - [Global Middleware](#global-middleware)
- [The Request Pipeline](#the-request-pipeline)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

Route middleware inspects or filters requests before they reach a controller, for example to send guests to the login page. In DotBlaze, route middleware is a class that implements `IRouteMiddleware`, is registered under a short alias, and is attached to routes by that alias, just like Laravel's `->middleware('auth')`.

<a name="built-in-middleware"></a>

## Built-in Middleware

Four aliases are available out of the box.

<a name="authenticate"></a>

### Authenticate (`auth`)

`auth` lets authenticated users through. For everyone else:

- A request that [wants JSON](requests.md#content-negotiation) gets an empty `401 Unauthorized`.
- Any other request is redirected to the login page (the `login` key in `config/auth.json`, default `/login`). For `GET` requests the original URL is remembered so the login action can send the user back with `Intended()` (see [authentication](authentication.md#redirecting-to-the-intended-url)).

<a name="redirect-if-authenticated"></a>

### Redirect If Authenticated (`guest`)

`guest` is for pages such as login and register. An authenticated user is redirected to the `home` key in `config/auth.json` (default `/`).

<a name="ensure-email-is-verified"></a>

### Ensure Email Is Verified (`verified`)

`verified` goes after `auth`. A user whose model implements `IMustVerifyEmail` and has not verified the email address is redirected to the `verification.notice` route; JSON requests get `403`. See [email verification](verification.md).

<a name="validate-signature"></a>

### Validate Signature (`signed`)

`signed` returns `403` unless the URL carries a valid, unexpired signature from [`URL.SignedRoute`](urls.md#signed-urls).

```json
{
  "home": "/",
  "login": "/login",
  "lifetime": 120
}
```

<a name="defining-middleware"></a>

## Defining Middleware

Implement `IRouteMiddleware`. Call `next()` to pass the request on; return without calling it to short-circuit with your own response:

```csharp
using SampleApp.Models;

namespace SampleApp.Middleware;

public sealed class EnsureAdmin : IRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        // Assumes the User model has an IsAdmin property.
        if (Auth.User<User>()?.IsAdmin != true)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    }
}
```

Code placed after `await next()` runs once the controller has produced its response.

A new instance is created for every request, and its constructor dependencies are resolved from the request's service container:

```csharp
public sealed class LogRequests(ILogger<LogRequests> logger) : IRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next)
    {
        logger.LogInformation("{Method} {Path}", context.Request.Method, context.Request.Path);
        await next();
    }
}
```

<a name="middleware-parameters"></a>

### Middleware Parameters

Like Laravel's `role:editor`, a middleware can take parameters after its alias. Implement `IParameterizedRouteMiddleware` (or run `dotblaze make:middleware EnsureRole --parameters`); the text after the colon is split on commas and passed as `parameters`:

```csharp
public sealed class EnsureRole : IParameterizedRouteMiddleware
{
    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        // Assumes the User model has a Role property.
        if (!parameters.Contains(Auth.User<User>()?.Role))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next();
    }
}
```

```csharp
Route.AliasMiddleware<EnsureRole>("role");

Route.Get<ReportController>("/reports", c => c.Index).Middleware("auth", "role:admin,editor");   // ["admin", "editor"]
Route.Middleware("auth", "role:admin").Group(() => { ... });
```

Spaces around the values are trimmed. Used without a colon (`"role"`), the middleware receives an empty array. Passing parameters to a middleware that does not implement `IParameterizedRouteMiddleware` throws an `InvalidOperationException` when the application starts, like an unknown alias.

<a name="registering-middleware"></a>

## Registering Middleware

<a name="middleware-aliases"></a>

### Middleware Aliases

Give your middleware an alias with `Route.AliasMiddleware` in a service provider's `Boot` method:

```csharp
public class AppServiceProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        Route.AliasMiddleware<EnsureAdmin>("admin");
    }
}
```

Routes are mapped after every provider has booted, so the alias may be registered in any provider regardless of order. Using an alias that was never registered throws an `InvalidOperationException` ("Unknown route middleware") when the application starts.

<a name="assigning-middleware-to-routes"></a>

### Assigning Middleware to Routes

Attach middleware to a single route or to a [group](routing.md#route-groups):

```csharp
Route.Get<ReportController>("/reports", c => c.Index).Middleware("auth", "admin");

Route.Middleware("auth").Group(() =>
{
    Route.Resource<PostController>("/posts", parameter: "post");
});
```

Middleware runs in the order listed, outer group first, then the route's own `.Middleware(...)`.

<a name="global-middleware"></a>

### Global Middleware

There is no DotBlaze API for global middleware. Because DotBlaze runs on ASP.NET Core, you can add ordinary ASP.NET Core middleware with `app.Use(...)` in a provider's `Boot` method. It is added after DotBlaze's own pipeline, so it runs after routing, authentication, and route middleware, just before the controller:

```csharp
public override void Boot(WebApplication app)
{
    app.Use(async (context, next) =>
    {
        context.Response.Headers["X-Frame-Options"] = "DENY";
        await next(context);
    });
}
```

<a name="the-request-pipeline"></a>

## The Request Pipeline

For reference, this is the order in which DotBlaze handles a request:

1. Exception handler (plain-text `500 | Server Error`, outside the `Development` environment only).
2. Static files from `wwwroot`, then files of the `public` disk at its relative `url`, `/storage` by default (see [file storage](filesystem.md#the-public-disk)).
3. HTTP method override from the `_method` form field (see [method spoofing](routing.md#form-method-spoofing)).
4. A handler that turns a missing [bound model](routing.md#route-model-binding) into a `404`.
5. Routing, authentication (the `.dotblaze.auth` cookie), and loading the current user.
6. Route middleware (`auth`, `guest`, `verified`, `signed`, your aliases).
7. MVC: model binding, then filters, including the [CSRF check](csrf.md) and [form request validation](validation.md#form-request-validation), then your controller action.

Because route middleware runs before MVC filters, a guest posting to a route protected by `auth` is redirected to the login page before the CSRF token or form request is checked.

<a name="not-yet-available"></a>

## Not Yet Available

> [!NOTE]
> - There are no `web` and `api` middleware groups; CSRF protection applies to every controller action (see [CSRF protection](csrf.md)).
> - There is no `can:update,post` middleware alias; use `.Can("update", "post")` on the route instead (see [authorization](authorization.md#via-middleware)), which runs after model binding.
> - There is no built-in `throttle` middleware; write one with [parameters](#middleware-parameters) and the [`RateLimiter`](rate-limiting.md) facade.
