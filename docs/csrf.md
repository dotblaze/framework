# CSRF Protection

- [Introduction](#introduction)
- [Complete Example: Blade Form and Rejection Test](#complete-example)
- [Preventing CSRF Requests](#preventing-csrf-requests)
    - [Forms With an `action` Attribute](#forms-with-an-action-attribute)
    - [Forms Without an `action` Attribute](#forms-without-an-action-attribute)
    - [Excluding Actions From CSRF Protection](#excluding-actions)
- [Checking the Request Origin](#origin-verification)
- [JavaScript Requests](#javascript-requests)
- [How It Works](#how-it-works)

<a name="introduction"></a>

## Introduction

Cross-site request forgery (CSRF) is an attack where another site makes a logged-in user's browser submit a request to your application. DotBlaze protects every state-changing request: the browser confirms that it comes from your own pages, or it carries an ASP.NET Core antiforgery token, the same idea as Laravel's `@csrf` token.

<a name="preventing-csrf-requests"></a>

## Preventing CSRF Requests

The `csrf` middleware, part of the `web` [middleware group](middleware.md#middleware-groups) that every route gets by default, checks every `POST`, `PUT`, `PATCH`, and `DELETE` request: its [origin](#origin-verification) first, then its CSRF token. `GET`, `HEAD`, `OPTIONS`, and `TRACE` requests are not checked. A request that passes neither check is rejected with the `419 | Page Expired` error page, which you can replace with a `resources/views/errors/419` view (see [Error Handling](errors.md#custom-http-error-pages)) (for JSON requests: `{ "message": "CSRF token mismatch." }`) before your action runs, like in Laravel.

<a name="forms-with-an-action-attribute"></a>

### Forms With an `action` Attribute

> [!WARNING]
> Every form that posts and has an explicit `action` attribute **must** contain `@csrf`. Without it the form gets a `419 | Page Expired` on submit in browsers that do not send their origin, and on sites without HTTPS.

`@csrf` renders a hidden `__RequestVerificationToken` input, like Blade's `@csrf`:

```html
<form method="post" action="{{ Route("login") }}">
    @csrf
    <input type="email" name="Email" />
    <input type="password" name="Password" />
    <button type="submit">Log in</button>
</form>
```

This also applies to forms that use [method spoofing](routing.md#form-method-spoofing):

```html
<form method="post" action="{{ Route("posts.destroy", new { post = Model.Id }) }}">
    @csrf
    {{ Method("DELETE") }}
    <button type="submit">Delete</button>
</form>
```

<a name="forms-without-an-action-attribute"></a>

### Forms Without an `action` Attribute

The ASP.NET Core form tag helper adds the token automatically, but only when the `<form>` has no `action` attribute (it posts to the current URL) or uses `asp-*` attributes such as `asp-action`. DotBlaze's views use named routes and explicit `action` attributes, so in practice you should add `@csrf` to every form. Adding it to a form that also gets the tag helper token is harmless.

<a name="excluding-actions"></a>

### Excluding Actions From CSRF Protection

Laravel excludes URIs in its middleware configuration. In DotBlaze, leave the middleware out of the route, for example for a webhook that a third-party service posts to:

```csharp
Route.Post<WebhookController>("/webhooks/stripe", c => c.Stripe).WithoutMiddleware("csrf");
```

ASP.NET Core's `[IgnoreAntiforgeryToken]` attribute on the action or controller works too:

```csharp
using Microsoft.AspNetCore.Mvc;

public class WebhookController : BaseController
{
    [IgnoreAntiforgeryToken]
    public IActionResult Stripe() => Ok();
}
```

Routes in the `api` group (`routes/api.cs`) require CSRF tokens for cookie-authenticated writes. Bearer-only and anonymous requests do not require a CSRF token. A login cookie takes precedence over a bearer header, so adding that header does not bypass the cookie check.

<a name="origin-verification"></a>

## Checking the Request Origin

Browsers tell where a request comes from in the `Sec-Fetch-Site` header, which a web page cannot change. With the value `same-origin`, the request comes from your own pages and needs no token. In every other case the token decides, for example with an older browser or on a site without HTTPS, where browsers do not send the header.

Two options in `config/Session.cs` change this:

```csharp
csrf = new { origin_only = false, allow_same_site = false },
```

| Option | |
|---|---|
| `allow_same_site` | Also accept `same-site`: requests from other subdomains, such as `app.example.com` to `api.example.com`. Only when you trust every subdomain. |
| `origin_only` | Do not look at tokens at all. Other requests get `403` instead of `419`. The site must use HTTPS, and older browsers and non-browser clients can no longer submit forms. |

The same rules apply to [Live](live.md) requests.

<a name="javascript-requests"></a>

## JavaScript Requests

A `fetch` from your own pages passes the [origin check](#origin-verification). To support browsers and sites without that header, send the token in the `RequestVerificationToken` header instead of a form field. Render `@csrf` somewhere on the page and read its value:

```html
@csrf

<script>
    const token = document.querySelector('input[name="__RequestVerificationToken"]').value;

    fetch('/posts', {
        method: 'POST',
        headers: { 'RequestVerificationToken': token, 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({ Title: 'Hello', Body: 'From fetch' }),
    });
</script>
```

The browser must also send the antiforgery cookie, which it does automatically for same-origin `fetch` calls.

<a name="how-it-works"></a>

## How It Works

- A request with several `Sec-Fetch-Site` headers is treated as one without.
- The check is the `csrf` route middleware (`ValidateCsrfToken`) in the `web` group, so it applies to every route registered with `Route.*` that is not in the `api` group.
- It runs before the route's own [middleware](middleware.md#the-request-pipeline): a guest posting without a token to an `auth` route gets `419`, not a redirect to the login page.
- The `_method` override is applied before the check, so a spoofed `DELETE` is validated like any other unsafe request.
- Tokens are protected with ASP.NET Core Data Protection, the same key ring used by [encryption](encryption.md). The keys are persisted to `storage/framework/keys` by default. If your application runs on several servers, they must share that folder (or another key store) or tokens issued by one server are rejected by another.

<a name="complete-example"></a>

## Complete Example: Blade Form and Rejection Test

Use `@csrf` in every state-changing Blade form. The [walkthrough's form](examples.md#blade-views) includes it in every POST, PUT, and DELETE form.

For example, inside its `Show.blade.html`:

```html
@can('delete', Model)
    <form method="post" action="{{ Route('posts.destroy', new { post = Model.Id }) }}">
        @csrf
        @method('DELETE')
        <button type="submit">Delete this post</button>
    </form>
@endcan
```

The [complete HTTP test](examples.md#automated-http-tests) includes a request with `WithoutCsrfToken()` and expects 419, followed by a successful authenticated update using the normal test client. Keeping an auth cookie alone is not sufficient for web writes; the request also needs the token bound to that browser session.

For multi-server applications, use the same `APP_KEY` and `app.name`, or share the generated Data Protection keys when no `APP_KEY` is configured. Excluding a webhook from CSRF only removes this browser-origin protection; authenticate the webhook using its provider's signature.
