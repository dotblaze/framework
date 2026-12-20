# Routing

- [Basic Routing](#basic-routing)
- [Complete Example](#complete-example)
    - [The Default Route Files](#the-default-route-files)
    - [Available Router Methods](#available-router-methods)
    - [Resource Routes](#resource-routes)
    - [Listing Your Routes](#listing-your-routes)
- [Route Parameters](#route-parameters)
- [Named Routes](#named-routes)
    - [Inspecting the Current Route](#inspecting-the-current-route)
- [Route Groups](#route-groups)
    - [Middleware](#route-group-middleware)
    - [Route Prefixes](#route-group-prefixes)
    - [Route Name Prefixes](#route-group-name-prefixes)
- [Route Model Binding](#route-model-binding)
- [Form Method Spoofing](#form-method-spoofing)
- [Redirects, views and fallback routes](#route-helpers)

<a name="basic-routing"></a>

## Basic Routing

DotBlaze routes map a URL and an HTTP verb to an action on an MVC controller. Instead of a string such as Laravel's `[PostController::class, 'show']`, the action is a lambda that points at a method group, so a typo in the action name is a compile error:

```csharp
Route.Get<PostController>("/posts/{post}", c => c.Show);
```

The lambda is never executed against a real controller; DotBlaze only reads which method it names. Under the hood every route becomes an ASP.NET Core conventional MVC endpoint, so controllers are plain MVC controllers (see [controllers](controllers.md)). Each route maps to exactly the controller type it names, so controllers in different namespaces may share a name (`PostController` and `Api.PostController`).

<a name="the-default-route-files"></a>

### The Default Route Files

Routes are defined in C# in `routes/web.cs` and `routes/api.cs`, static classes that are called while the application boots. Routes in `web.cs` get the `web` [middleware group](middleware.md#middleware-groups) (CSRF protection, trimmed input); routes in `api.cs` are under `/api` and get the `api` group instead (CSRF for cookie-authenticated writes, rate limited). The application template registers both from `app/Providers/RouteServiceProvider.cs`:

```csharp
// routes/web.cs
using DotBlazeApp.Controllers;

namespace DotBlazeApp.Routes;

public static class Web
{
    public static void Map()
    {
        Route.Get<HomeController>("/", c => c.Index).Name("home");
    }
}
```

```csharp
// app/Providers/RouteServiceProvider.cs
using DotBlazeApp.Routes;

namespace DotBlazeApp.Providers;

public class RouteServiceProvider : Provider
{
    public override void Boot(WebApplication app)
    {
        Web.Map();
        Api.Map();
    }
}
```

```csharp
// routes/api.cs
public static class Api
{
    public static void Map()
    {
        Route.Prefix("api").Middleware("api").Name("api.").Group(() =>
        {
            Route.Get<Controllers.Api.PostController>("/posts", c => c.Index).Name("posts.index");
        });
    }
}
```

The groups are decided by the middleware, not by the file: a route is in `web` unless it (or one of its groups) names `web` or `api`. Routes may be registered from the `Boot` method of any [service provider](providers.md). They are mapped to endpoints after every provider has booted.

> [!NOTE]
> `Microsoft.AspNetCore.Routing` also contains a type called `Route`. The application template adds `<Using Include="DotBlaze.Route" Alias="Route" />` to the project file so that `Route` always means DotBlaze's facade.

<a name="available-router-methods"></a>

### Available Router Methods

```csharp
Route.Get<TController>(pattern, c => c.Action);     // GET and HEAD
Route.Post<TController>(pattern, c => c.Action);
Route.Put<TController>(pattern, c => c.Action);
Route.Patch<TController>(pattern, c => c.Action);
Route.Delete<TController>(pattern, c => c.Action);
```

Each method returns a route definition you can chain `.Name(...)` and `.Middleware(...)` on:

```csharp
Route.Post<AuthController>("/logout", c => c.Logout).Name("logout").Middleware("auth");
```

The action may be synchronous or asynchronous. An `Async` suffix is dropped from the action name (`c => c.IndexAsync` maps to the `Index` action), and an `[ActionName]` attribute on the method is respected.

<a name="resource-routes"></a>

### Resource Routes

`Route.Resource` registers the conventional CRUD routes for a controller in one call, like Laravel's `Route::resource`:

```csharp
Route.Resource<PostController>("/posts", parameter: "post");
```

| Verb | URI | Action | Route Name |
|---|---|---|---|
| GET | `/posts` | Index | `posts.index` |
| GET | `/posts/create` | Create | `posts.create` |
| POST | `/posts` | Store | `posts.store` |
| GET | `/posts/{post}` | Show | `posts.show` |
| GET | `/posts/{post}/edit` | Edit | `posts.edit` |
| PUT | `/posts/{post}` | Update | `posts.update` |
| PATCH | `/posts/{post}` | Update | (unnamed) |
| DELETE | `/posts/{post}` | Destroy | `posts.destroy` |

Only actions that exist as public methods on the controller are registered, so a controller without `Edit` simply has no edit route. The route name prefix is the last path segment (`/admin/users` gives `users.index`, ...). The `parameter` argument is optional: by default it is the singular form of the last segment (`/posts` → `{post}`, `/categories` → `{category}`).

<a name="listing-your-routes"></a>

### Listing Your Routes

The `route:list` command prints every registered route with its verbs, URI, name, action, and middleware:

```shell
dotblaze route:list
```

<a name="route-parameters"></a>

## Route Parameters

Route patterns use the ASP.NET Core route template syntax. Segments in braces are route parameters and are passed to action parameters with the same name:

```csharp
Route.Get<UserController>("/users/{id}", c => c.Show);
```

```csharp
public class UserController : BaseController
{
    public IActionResult Show(long id) => Content($"User {id}");
}
```

Because the pattern is handed to ASP.NET Core unchanged, its constraints and optional parameters also work, for example `{id:int}` or `{page?}`.

<a name="named-routes"></a>

## Named Routes

Name a route with `.Name(...)` and generate its URL with `Url.Route` in a controller or `{{ Route(...) }}` in a view:

```csharp
Route.Get<PostController>("/posts/{post}", c => c.Show).Name("posts.show");
```

```csharp
// In a controller
var url = Url.Route("posts.show", new { post = 1 });   // "/posts/1"

return RedirectRoute("posts.show", new { post = post.Id });
```

```html
<a href="{{ Route("posts.show", new { post = post.Id }) }}">{{ post.Title }}</a>
```

`Url.Route` throws an `InvalidOperationException` when the route does not exist or a required parameter is missing, so a broken link fails loudly instead of rendering an empty `href`. For absolute URLs outside a request (queued mail) and signed URLs, use the [`URL` facade](urls.md).

To authorize a route with the Gate after model binding, add `.Can(...)`: `Route.Get<PostController>("/posts/{post}/edit", c => c.Edit).Can("update", "post")`. See [authorization](authorization.md#via-middleware).

<a name="inspecting-the-current-route"></a>

### Inspecting the Current Route

`RouteIs` checks the name of the route that matched the request, like Laravel's `request()->routeIs()`. A `*` matches any characters, dots included, and any of several patterns may match:

```html
<a href="{{ Route("dashboard") }}" @class(("is-active", RouteIs("dashboard")))>Dashboard</a>
<a href="{{ Route("posts.index") }}" @class(("is-active", RouteIs("posts.*")))>Posts</a>
<a href="{{ Route("settings") }}" @class(("is-active", RouteIs("settings", "two-factor.*")))>Settings</a>
```

Prefer it to comparing `Context.Request.Path`: it still works when a URL changes, covers `/posts/5/edit` with `posts.*`, and ignores the path base and trailing slashes.

```csharp
Request.RouteIs("admin.*");     // in a controller or middleware (an HttpRequest extension)
Request.RouteName();            // "admin.users.index", or null
Route.Is("admin.*");            // anywhere during a request, like Route::is()
Route.CurrentRouteName();       // like Route::currentRouteName()
```

Matching is case-sensitive, as in Laravel. A route without `.Name(...)`, or a request no route matched (a 404 page), matches no pattern. A [live component](live.md) re-rendering after an action runs in its own `/_live/update` request, which has no route name, so check the route in the layout or page around the component, or pass the result in as a property.

<a name="route-groups"></a>

## Route Groups

Groups share middleware, a URI prefix, or a name prefix across many routes. Start a group with `Route.Middleware`, `Route.Prefix`, or `Route.Name`, chain the others, and finish with `.Group(...)`:

```csharp
Route.Middleware("auth").Prefix("/admin").Name("admin.").Group(() =>
{
    Route.Get<UserController>("/users", c => c.Index).Name("users.index");   // GET /admin/users, "admin.users.index"
});
```

Groups can be nested; prefixes, name prefixes, and middleware of the outer group are applied first.

There is also a shorthand that takes a prefix and middleware together:

```csharp
Route.Group("/admin", ["auth", "admin"], () =>
{
    Route.Resource<UserController>("/users");
});
```

<a name="route-group-middleware"></a>

### Middleware

```csharp
Route.Middleware("auth").Group(() =>
{
    Route.Post<AuthController>("/logout", c => c.Logout).Name("logout");
    Route.Resource<PostController>("/posts", parameter: "post");
});
```

Group middleware runs before middleware added to an individual route with `.Middleware(...)`. See [middleware](middleware.md) for the built-in `auth` and `guest` aliases and how to write your own.

<a name="route-group-prefixes"></a>

### Route Prefixes

```csharp
Route.Prefix("/admin").Group(() =>
{
    Route.Get<DashboardController>("/dashboard", c => c.Index);   // GET /admin/dashboard
});
```

<a name="route-group-name-prefixes"></a>

### Route Name Prefixes

The name prefix is prepended as is, so include the trailing dot yourself:

```csharp
Route.Name("admin.").Group(() =>
{
    Route.Get<UserController>("/users", c => c.Index).Name("users");   // "admin.users"
});
```

Resource route names get the prefix too (`admin.users.index`, ...).

<a name="route-model-binding"></a>

## Route Model Binding

When an action parameter is a model (a class deriving from `Model<T>`), DotBlaze loads it by primary key from the route parameter with the same name. If no row matches, the response is a `404 Not Found`:

```csharp
Route.Get<PostController>("/posts/{post}", c => c.Show).Name("posts.show");
```

```csharp
public async Task<IActionResult> Show(Post post)
{
    await post.Load(p => p.User);
    return View(post);
}
```

The parameter name must match the route parameter name (`{post}` → `Post post`). The default lookup uses the primary key. For a unique string column, register a binding on the route. In this registration excerpt the controller receives a `TeamNote note` and the model has a string property named Slug.

```csharp
Route.Get<NotesController>("/notes/{note:slug}", c => c.Show)
    .Bind<TeamNote>("note", note => note.Slug)
    .Name("notes.show").Can("view", "note");
```

Use the lowercase property name after the colon. Only registered tokens are transformed, so existing route constraints remain available. The scoped query must find exactly one record or the response is 404. Enforce uniqueness in the database, including the tenant key where applicable. The policy receives the bound record. Generate a link using `URL.Route("notes.show", new { note })` or pass the slug directly. See the [working tenant route](../samples/SampleApp/app/Workspaces/TeamPanel.cs).

<a name="form-method-spoofing"></a>

## Form Method Spoofing

HTML forms can only send `GET` and `POST`. To reach a `PUT`, `PATCH`, or `DELETE` route from a form, post a hidden `_method` field. The `@method` directive writes it for you:

```html
<form method="post" action="{{ Route("posts.update", new { post = Model.Id }) }}">
    @csrf
    {{ Method("PUT") }}
    ...
</form>
```

The override is applied to `POST` requests with form content before routing, so the route above is matched as a `PUT`. Do not forget `@csrf`; see [CSRF protection](csrf.md).

<a name="route-helpers"></a>

## Redirects, views and fallback routes

These helpers accept GET and HEAD. They inherit the group's middleware. Fallback routes are registered after ordinary routes, including those declared later.

```csharp
// Inside Web.Map(), using the sample's resources/views/about.blade.html.
Route.Prefix("/help").Group(() =>
{
    Route.Fallback();
    Route.Redirect("/old", "/help/about", 301);
    Route.View("/about", "about", "DotBlaze");
});
```

Redirect accepts a local path and status 301, 302 (default), 307 or 308. A missing page under /help returns 404. API groups return a JSON message. Use `Route.Fallback<ErrorsController>(c => c.Missing)` to supply your own action and status. A static view model is shared across requests, so use immutable public data.

<a name="complete-example"></a>

## Complete Example

The [blog walkthrough](examples.md#controller-and-routes) supplies the full `PostController`, `Post`, `PostRequest`, policy, and views behind this registration. In its existing `routes/web.cs`, inside `Web.Map()`:

```csharp
Route.Middleware("auth").Group(() =>
{
    Route.Resource<Blog.Controllers.PostController>("/posts", parameter: "post");
});
```

Run `dotblaze route:list`. Expect eight verb/path mappings for the seven resource actions (both PUT and PATCH call `Update`). Visit `/posts/create` while signed in; the form submits to the named `posts.store` route. A missing `/posts/999999` returns 404, while a guest is redirected to login before reaching the controller. Do not register the same resource twice when combining examples.

The [complete HTTP test](examples.md#automated-http-tests) checks route binding, redirects, validation, and forbidden access together. A route is usable only after its containing method is called from a provider; creating a file alone does not register it.
