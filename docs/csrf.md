# CSRF Protection

- [Introduction](#introduction)
- [Complete Example: Blade Form and Rejection Test](#complete-example)
- [Preventing CSRF Requests](#preventing-csrf-requests)
    - [Forms With an `action` Attribute](#forms-with-an-action-attribute)
    - [Forms Without an `action` Attribute](#forms-without-an-action-attribute)
    - [Excluding Actions From CSRF Protection](#excluding-actions)
- [JavaScript Requests](#javascript-requests)
- [How It Works](#how-it-works)

<a name="introduction"></a>

## Introduction

Cross-site request forgery (CSRF) is an attack where another site makes a logged-in user's browser submit a request to your application. DotBlaze protects every state-changing request with ASP.NET Core antiforgery tokens, the same idea as Laravel's `@csrf` token.

<a name="preventing-csrf-requests"></a>

## Preventing CSRF Requests

The `csrf` middleware, part of the `web` [middleware group](middleware.md#middleware-groups) that every route gets by default, validates a CSRF token on every `POST`, `PUT`, `PATCH`, and `DELETE` request. `GET`, `HEAD`, `OPTIONS`, and `TRACE` requests are not checked. A request without a valid token is rejected with the `419 | Page Expired` error page, which you can replace with a `resources/views/errors/419` view (see [Error Handling](errors.md#custom-http-error-pages)) (for JSON requests: `{ "message": "CSRF token mismatch." }`) before your action runs, like in Laravel.

<a name="forms-with-an-action-attribute"></a>

### Forms With an `action` Attribute

> [!WARNING]
> Every form that posts and has an explicit `action` attribute **must** contain `@Csrf()`. Without it the form gets a `419 | Page Expired` on submit.

`@Csrf()` renders a hidden `__RequestVerificationToken` input, like Blade's `@csrf`:

```html
<form method="post" action="@Route("login")">
    @Csrf()
    <input type="email" name="Email" />
    <input type="password" name="Password" />
    <button type="submit">Log in</button>
</form>
```

This also applies to forms that use [method spoofing](routing.md#form-method-spoofing):

```html
<form method="post" action="@Route("posts.destroy", new { post = Model.Id })">
    @Csrf()
    @Method("DELETE")
    <button type="submit">Delete</button>
</form>
```

<a name="forms-without-an-action-attribute"></a>

### Forms Without an `action` Attribute

The ASP.NET Core form tag helper adds the token automatically, but only when the `<form>` has no `action` attribute (it posts to the current URL) or uses `asp-*` attributes such as `asp-action`. DotBlaze's views use named routes and explicit `action` attributes, so in practice you should add `@Csrf()` to every form. Adding it to a form that also gets the tag helper token is harmless.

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

<a name="javascript-requests"></a>

## JavaScript Requests

JavaScript requests may send the token in the `RequestVerificationToken` header instead of a form field. Render `@Csrf()` somewhere on the page and read its value:

```html
@Csrf()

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

- The check is the `csrf` route middleware (`ValidateCsrfToken`) in the `web` group, so it applies to every route registered with `Route.*` that is not in the `api` group.
- It runs before the route's own [middleware](middleware.md#the-request-pipeline): a guest posting without a token to an `auth` route gets `419`, not a redirect to the login page.
- The `_method` override is applied before the check, so a spoofed `DELETE` is validated like any other unsafe request.
- Tokens are protected with ASP.NET Core Data Protection, the same key ring used by [encryption](encryption.md). The keys are persisted to `storage/framework/keys` by default. If your application runs on several servers, they must share that folder (or another key store) or tokens issued by one server are rejected by another.

<a name="complete-example"></a>

## Complete Example: Blade Form and Rejection Test

The earlier `@Csrf()` examples are **Razor** syntax. For the generated Blade views, use `@csrf` (or `{{ Csrf() }}`). The [walkthrough's form](examples.md#blade-views) includes it in every POST, PUT, and DELETE form.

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
