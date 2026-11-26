# CSRF Protection

- [Introduction](#introduction)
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

DotBlaze validates a CSRF token on every `POST`, `PUT`, `PATCH`, and `DELETE` request handled by a controller. `GET`, `HEAD`, `OPTIONS`, and `TRACE` requests are not checked. A request without a valid token is rejected with `400 Bad Request` before your action runs.

<a name="forms-with-an-action-attribute"></a>

### Forms With an `action` Attribute

> [!WARNING]
> Every form that posts and has an explicit `action` attribute **must** contain `@Csrf()`. Without it the form gets a `400 Bad Request` on submit.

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

Laravel excludes URIs in its middleware configuration. In DotBlaze, put ASP.NET Core's `[IgnoreAntiforgeryToken]` attribute on the action or controller, for example for a webhook that a third-party service posts to:

```csharp
using Microsoft.AspNetCore.Mvc;

public class WebhookController : BaseController
{
    [IgnoreAntiforgeryToken]
    public IActionResult Stripe() => Ok();
}
```

> [!NOTE]
> DotBlaze has no separate `api` middleware group, so JSON endpoints are CSRF-checked too. Either send the token (see below) or exclude the action explicitly.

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

- The check is a global MVC filter (`AutoValidateAntiforgeryTokenAttribute`), so it applies to all controller actions registered with `Route.*`.
- It runs after [route middleware](middleware.md#the-request-pipeline): a guest posting to an `auth` route is redirected to login before the token is checked.
- The `_method` override is applied before the check, so a spoofed `DELETE` is validated like any other unsafe request.
- Tokens are protected with ASP.NET Core Data Protection, the same key ring used by [encryption](encryption.md). The keys are persisted to `storage/framework/keys` by default. If your application runs on several servers, they must share that folder (or another key store) or tokens issued by one server are rejected by another.
