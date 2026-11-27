# URL Generation

- [Introduction](#introduction)
- [URLs for Named Routes](#urls-for-named-routes)
    - [Signed URLs](#signed-urls)
- [The Application URL](#the-application-url)

<a name="introduction"></a>

## Introduction

In controllers and views, `Url.Route(...)` and `@Route(...)` build links from the current request (see [named routes](routing.md#named-routes)). The `URL` facade (named like Laravel's, so it does not clash with the controller's `Url` property) builds **absolute** URLs that also work outside a request, for example in a queued [mail](mail.md) or [notification](notifications.md), and signs URLs.

<a name="urls-for-named-routes"></a>

## URLs for Named Routes

```csharp
URL.Route("posts.show", new { post = 1 });                    // https://example.com/posts/1
URL.Route("posts.show", new { post = 1, tab = "comments" });  // https://example.com/posts/1?tab=comments
URL.Route("posts.index", absolute: false);                    // /posts
URL.To("/about");                                             // https://example.com/about
```

Values that are not route parameters become the query string. A missing required parameter or an unknown route name throws.

<a name="signed-urls"></a>

### Signed URLs

A signed URL carries a `signature` query parameter, so any change to its path or query makes it invalid. It is how the [email verification](verification.md) link works:

```csharp
var url = URL.SignedRoute("unsubscribe", new { user = 1 });
var temporary = URL.TemporarySignedRoute("unsubscribe", TimeSpan.FromMinutes(30), new { user = 1 });
```

Protect the route with the `signed` [middleware](middleware.md#validate-signature) (invalid or expired → `403`), or check it yourself:

```csharp
Route.Get<SubscriptionController>("/unsubscribe/{user}", c => c.Unsubscribe).Name("unsubscribe").Middleware("signed");

if (!URL.HasValidSignature(Request)) return StatusCode(403);
```

The signature covers the path and query, not the host name, and is made with the application's [Data Protection keys](encryption.md), so links survive a restart as long as the keys do.

<a name="the-application-url"></a>

## The Application URL

Inside a request, absolute URLs use the request's scheme and host. Outside a request (queue worker, console command), they use `url` in `config/App.cs`:

```csharp
public override object Values() => new
{
    name = "SampleApp",
    url = Env("APP_URL"),
};
```

Building an absolute URL outside a request without it throws an error that names the setting.
