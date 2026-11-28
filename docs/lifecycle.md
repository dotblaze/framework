# Request Lifecycle

- [Introduction](#introduction)
- [Lifecycle Overview](#lifecycle-overview)
    - [First Steps](#first-steps)
    - [Configuration and Services](#configuration-and-services)
    - [Service Providers](#service-providers)
    - [Routing](#routing)
    - [Web Server or Console Command](#web-server-or-console-command)
- [The Middleware Pipeline](#the-middleware-pipeline)
- [The Service Scope](#the-service-scope)
- [Complete Example: Observe a Request](#complete-example)

<a name="introduction"></a>

## Introduction

When using any tool in the "real world", you feel more confident if you understand how that tool works. This page gives a high-level overview of how a DotBlaze application starts and how a request travels through it. If some terms are unfamiliar, keep reading; the other pages explain them in detail.

DotBlaze does not have its own HTTP kernel. A DotBlaze application is an ASP.NET Core `WebApplication`, and DotBlaze configures it the Laravel way.

<a name="lifecycle-overview"></a>

## Lifecycle Overview

<a name="first-steps"></a>

### First Steps

The entry point is `Program.cs`. It is the equivalent of Laravel's `public/index.php` and `artisan` at the same time:

```csharp
var app = DotBlaze.Application.Create(args);
app.Run();

public partial class Program;
```

`Application.Create` builds the whole application. `Run` then either starts the web server or runs a console command.

<a name="configuration-and-services"></a>

### Configuration and Services

`Application.Create` first creates a `WebApplicationBuilder`, then:

1. Loads `.env` from the application root into the process environment (existing variables are not overwritten).
2. Runs every `ConfigFile` class (the `config/*.cs` files) and adds the result as the lowest-priority configuration source. See [Configuration](configuration.md).
3. Registers DotBlaze's services: Data Protection, `IHttpClientFactory`, hashing, the database manager, migrator and seeder runner, the event dispatcher, the queue and worker, storage, routing, and authentication.
4. Registers MVC with DotBlaze's conventions: views under `resources/views`, the model binder for `Model<T>` route parameters, the `FormRequest` validation filter, automatic CSRF validation, JSON settings for models, and session-backed authentication.

<a name="service-providers"></a>

### Service Providers

Next, DotBlaze finds every non-abstract class that extends `Provider` in your application assembly, creates them in order of their full type name, and calls `Register(services, config)` on each one. This is where your application adds its own services.

DotBlaze then builds the `WebApplication`, sets up the [middleware pipeline](#the-middleware-pipeline), and calls `Boot(app)` on each provider in the same order. `Boot` runs inside a service scope, so facades such as `Route`, `Event`, and `Config` already work there. See [Service Providers](providers.md).

<a name="routing"></a>

### Routing

The template's `RouteServiceProvider` calls `Web.Map()` from `routes/web.cs` during `Boot`. Each `Route.Get(...)`, `Route.Post(...)`, and so on records a route definition. After every provider has booted, DotBlaze maps all recorded routes to MVC controller endpoints. See [Routing](routing.md).

<a name="web-server-or-console-command"></a>

### Web Server or Console Command

If the first command line argument is not an option (`--x` or `x=y`) it is treated as a command name; for a built-in command (for example `dotblaze migrate`), `Run` executes that command inside a new service scope, sets the process exit code, and returns. The web server is not started, so hosted services (including the in-app queue worker) do not run. See [Console Commands](console.md).

Otherwise `Run` starts the web server and begins handling requests.

<a name="the-middleware-pipeline"></a>

## The Middleware Pipeline

Every HTTP request passes through this pipeline, in order:

1. **Developer exception page**, in debug mode only (`Development` and `Testing` by default), which shows the stack trace of an unhandled exception.
2. **Static files** from `wwwroot`, and files on the `public` disk at its `url` (default `/storage`).
3. **Method override**: a form field named `_method` turns a `POST` into `PUT`, `PATCH`, or `DELETE`, like Laravel's `@method`.
4. **Service scope**: the request's services become the active scope for facades (see [below](#the-service-scope)).
5. **Exception handler**: reports exceptions and renders error responses. `Abort(...)` and `ModelNotFoundException` (for example from route model binding) give their status page, `AuthorizationException` a `403`, and anything else a `500` page outside debug mode. See [Error Handling](errors.md).
6. **Routing**, which selects the endpoint.
7. **Authentication**: the auth cookie is read and the current user is loaded, so `Auth.User<T>()` works.
8. **Authorization**.
9. **Route middleware**: the `auth`, `guest`, or application aliases attached to the matched route. See [Middleware](middleware.md).
10. **The controller action**, wrapped in MVC filters: CSRF validation for unsafe methods and `FormRequest` validation.

Middleware you add with `app.Use(...)` in a provider's `Boot` method runs after step 9, just before the controller.

<a name="the-service-scope"></a>

## The Service Scope

Facades need to know which services to use. ASP.NET Core creates a dependency injection scope per request; step 4 of the pipeline stores it in `ServiceScope`, an `AsyncLocal` value that flows with the request's async code. Every facade call during that request resolves its service from that scope, so scoped services (such as the database context) are shared within one request and disposed when it ends.

Outside a request, such as in a queue job, a console command, or a seeder, DotBlaze creates a scope with `ServiceScope.Run(...)` before running your code. Your own background code does the same. See [Facades](facades.md#facades-outside-requests).

<a name="complete-example"></a>

## Complete Example: Observe a Request

Create this provider in a [Blog application](examples.md#sample-conventions). It has a unique name so it can coexist with the generated providers:

```csharp
// app/Providers/RequestTraceProvider.cs
using DotBlaze;
using Microsoft.AspNetCore.Builder;

namespace Blog.Providers;

public class RequestTraceProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var id = context.TraceIdentifier;
            DotBlaze.Context.Add("request_id", id);
            Log.Info($"Starting {context.Request.Method} {context.Request.Path} [{id}]");
            try
            {
                await next(context);
            }
            finally
            {
                Log.Info($"Leaving request pipeline [{id}]");
            }
        });
    }
}
```

Run `dotblaze serve` and open `/`. Expect two log messages with the same identifier around the action. A second request receives a different identifier and a new context repository. Requests completed by earlier middleware (for example static assets or a guest rejected by `auth`) do not reach this provider middleware.

The `finally` message describes leaving this middleware, not a guaranteed successful response: an exception can still be rendered by the outer exception handler. This is why application services and facade calls belong inside the request delegate, while service registrations belong in `Register`.
