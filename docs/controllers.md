# Controllers

- [Introduction](#introduction)
- [Writing Controllers](#writing-controllers)
    - [Basic Controllers](#basic-controllers)
    - [Controller Namespace](#controller-namespace)
- [Resource Controllers](#resource-controllers)
- [Action Parameters](#action-parameters)
- [Dependency Injection](#dependency-injection)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

Controllers group related request handling into one class. DotBlaze controllers are ordinary ASP.NET Core MVC controllers. Extending `DotBlaze.BaseController` (which extends MVC's `Controller`) adds Laravel-style redirect helpers such as `Back()` and `Intended()`. Controllers live in `app/Http/Controllers`.

<a name="writing-controllers"></a>

## Writing Controllers

<a name="basic-controllers"></a>

### Basic Controllers

```csharp
using Microsoft.AspNetCore.Mvc;

namespace DotBlazeApp.Controllers;

public class HomeController : BaseController
{
    public IActionResult Index() => View(model: Config.Get<string>("app.name"));
}
```

Point a route at the action:

```csharp
Route.Get<HomeController>("/", c => c.Index).Name("home");
```

Actions are public instance methods that return an `IActionResult` (or `Task<IActionResult>`). Everything MVC offers, such as `View()`, `Json()`, `Content()`, and `StatusCode()`, is available, plus the helpers described in [responses](responses.md#redirects).

<a name="controller-namespace"></a>

### Controller Namespace

The templates put controllers in the `DotBlazeApp.Controllers` namespace, not `DotBlazeApp.Http.Controllers`, even though the files live in `app/Http/Controllers`. A namespace segment called `Http` would hide the [`Http` client facade](http-client.md) inside your controllers.

<a name="resource-controllers"></a>

## Resource Controllers

A controller with the seven conventional actions can be registered with a single [resource route](routing.md#resource-routes). This is the controller from the sample blog:

```csharp
using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class PostController : BaseController
{
    public async Task<IActionResult> Index() =>
        View(await Post.Scope(Post.Latest).With(p => p.User).Paginate(10));

    public IActionResult Create() => View(new Post());

    public async Task<IActionResult> Store(PostRequest request)
    {
        var post = new Post { UserId = (long)Auth.Id()! };
        await post.Update(new { request.Title, request.Body });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post created.");
    }

    public async Task<IActionResult> Show(Post post)
    {
        await post.Load(p => p.User);
        return View(post);
    }

    public IActionResult Edit(Post post) => Owns(post) ? View(post) : Forbid();

    public async Task<IActionResult> Update(Post post, PostRequest request)
    {
        if (!Owns(post)) return Forbid();
        await post.Update(new { request.Title, request.Body });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post updated.");
    }

    public async Task<IActionResult> Destroy(Post post)
    {
        if (!Owns(post)) return Forbid();
        await post.Delete();
        return RedirectRoute("posts.index").With("status", "Post deleted.");
    }

    static bool Owns(Post post) => Equals(Auth.Id(), post.UserId);

    new IActionResult Forbid() => StatusCode(StatusCodes.Status403Forbidden);
}
```

```csharp
Route.Middleware("auth").Group(() =>
{
    Route.Resource<PostController>("/posts", parameter: "post");
});
```

> [!NOTE]
> MVC's own `Forbid()` issues an authentication challenge, which for cookie authentication becomes a redirect. The sample shadows it to return a plain `403`. Until Gate and policies arrive in Phase 7, ownership checks like `Owns` are written inline.

<a name="action-parameters"></a>

## Action Parameters

Action parameters are filled by MVC model binding, with two DotBlaze additions:

- **Route parameters** bind by name: `{id}` → `long id`.
- **Models** bind from the route parameter with the same name and return `404` when not found: `{post}` → `Post post`. See [route model binding](routing.md#route-model-binding).
- **Form requests** (classes deriving from `FormRequest<T>`) are bound from the form and validated before the action runs. See [validation](validation.md#form-request-validation).
- **Uploaded files** bind to `IFormFile` parameters, or read them with [`Request.File("name")`](requests.md#files).

<a name="dependency-injection"></a>

## Dependency Injection

Controllers are created by the ASP.NET Core container, so constructor injection works for any registered service:

```csharp
public class ReportController(ILogger<ReportController> logger) : BaseController
{
    public IActionResult Index()
    {
        logger.LogInformation("Report viewed");
        return View();
    }
}
```

Most framework services are also reachable through [facades](facades.md) (`Auth`, `Config`, `Storage`, `Http`, ...), which need no injection.

<a name="not-yet-available"></a>

## Not Yet Available

> [!NOTE]
> - The `make:controller` generator is planned for Phase 6. Create controller files by hand for now.
> - Authorizing actions with `Gate` / policies (Laravel's `$this->authorize(...)`) is planned for Phase 7.
