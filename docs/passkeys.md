# Passkeys

- [Introduction](#introduction)
- [Complete Example: Log In With a Passkey](#complete-example)
- [Installation](#installation)
    - [Configuration](#configuration)
    - [Routes](#routes)
- [JavaScript Client](#javascript-client)
    - [Registering Passkeys](#registering-passkeys)
    - [Logging In](#logging-in)
    - [Confirming the Password](#confirming-the-password)
- [Managing Passkeys](#managing-passkeys)
- [Your Own Controllers](#your-own-controllers)
- [Security](#security)

<a name="introduction"></a>

## Introduction

With a passkey a user logs in with a fingerprint, face, PIN, or security key instead of a password. The device keeps a private key; your application stores only the public key, so there is nothing to steal or to type on a false website. `DotBlaze.Passkeys` is the counterpart of the passkeys feature in Laravel Fortify. It uses the WebAuthn standard, verified by the [Fido2](https://github.com/passwordless-lib/fido2-net-lib) library.

<a name="installation"></a>

## Installation

```shell
dotnet add package DotBlaze.Passkeys
dotblaze migrate
```

The package adds the `passkeys` table. Implement `IPasskeyUser` on the user model:

```csharp
using DotBlaze.Passkeys;

public class User : Model<User>, IAuthenticatable, IPasskeyUser
```

The browser shows the model's `Email` and `Name` to tell accounts apart. If your properties are named differently, implement `GetPasskeyName()` and `GetPasskeyDisplayName()`.

<a name="configuration"></a>

### Configuration

With `APP_URL` set, no configuration is needed. To change a setting, publish `config/Passkeys.cs`:

```shell
dotblaze vendor:publish --tag=passkeys-config
```

| Key | Default | Description |
|---|---|---|
| `relying_party_id` | The host of `app.url` | The domain the passkeys belong to. For passkeys that also work on subdomains, use the parent domain. |
| `allowed_origins` | The origin of `app.url` | The origins (scheme, host and port) whose pages may use the passkeys. |
| `timeout` | `60000` | Milliseconds the browser may take, and the lifetime of a challenge. |
| `confirm_password` | `true` | Require the [password confirmation](authentication.md#password-confirmation) before passkeys are added or deleted. |

> [!WARNING]
> A passkey belongs to its `relying_party_id` forever. Existing passkeys stop working when you change it.

Browsers only offer passkeys on HTTPS pages and on `http://localhost`, never on an IP address. In development, set `APP_URL` to `http://localhost:5000`, with your own port, and open that address.

<a name="routes"></a>

### Routes

Register the endpoints in `routes/auth.cs`:

```csharp
using DotBlaze.Passkeys;

Passkeys.Routes();
```

| Method and path | Name | Middleware |
|---|---|---|
| `GET /passkeys/login/options` | `passkeys.login.options` | `guest` |
| `POST /passkeys/login` | `passkeys.login` | `guest` |
| `GET /passkeys/confirm/options` | `passkeys.confirm.options` | `auth` |
| `POST /passkeys/confirm` | `passkeys.confirm` | `auth` |
| `GET /user/passkeys/options` | `passkeys.register.options` | `auth`, `password.confirm` |
| `POST /user/passkeys` | `passkeys.register` | `auth`, `password.confirm` |
| `DELETE /user/passkeys/{id}` | `passkeys.destroy` | `auth`, `password.confirm` |

All of them share the `passkeys` [rate limiter](rate-limiting.md): 20 requests per minute per user or IP address. Define your own with `RateLimiter.For("passkeys", ...)`.

For another [guard](authentication.md#several-guards), add them again with a prefix:

```csharp
Route.Prefix("/staff").Name("staff.").Group(() => Passkeys.Routes("staff"));
```

<a name="javascript-client"></a>

## JavaScript Client

The package serves a small script that talks to the browser and to these endpoints. It has no dependencies and defines `window.Passkeys`:

```html
<script src="/_dotblaze/passkeys.js"></script>
```

It sends the [CSRF token](csrf.md) from an `@csrf` field or a `<meta name="csrf-token">` on the page. When a call fails, it throws an `Error` with a `message`, and with a `status` and `errors` if the server refused it. If an endpoint answers with a redirect, for example because the user is already logged in, the `status` is `409` and `redirect` is the page. `Passkeys.supported()` tells whether the browser has WebAuthn.

<a name="registering-passkeys"></a>

### Registering Passkeys

```js
const { id, name } = await Passkeys.register({ name: 'My phone' });
```

`error.status` is `423` when the user must confirm their password first. Put the form on a page with the `password.confirm` middleware to avoid that.

<a name="logging-in"></a>

### Logging In

```js
const { redirect } = await Passkeys.verify({ remember: true });
location.assign(redirect);
```

The user does not type an email address: the device knows the account. `redirect` is the page the user was going to, or the guard's `home`.

To offer passkeys in the browser's autofill, give the email field `autocomplete="username webauthn"` and call `Passkeys.verify({ autofill: true, signal })` when the page loads. Abort the signal before you start another request.

<a name="confirming-the-password"></a>

### Confirming the Password

On the `password.confirm` page, a passkey can replace the password:

```js
const { redirect } = await Passkeys.confirm();
location.assign(redirect);
```

Each method accepts `routes: { options, submit }` for endpoints at other paths, such as those of another guard.

<a name="managing-passkeys"></a>

## Managing Passkeys

`Passkeys.For` returns a user's passkeys, with their `Name`, `LastUsedAt`, and `CreatedAt`:

```html
@foreach (var passkey in await Passkeys.For(Model))
    <form method="post" action="{{ Route('passkeys.destroy', new { id = passkey.Id }) }}">
        @csrf
        @method('DELETE')
        {{ passkey.Name }} <button type="submit">Delete</button>
    </form>
@endforeach
```

The passkeys are not deleted with the user model. Call `await Passkeys.DeleteAll(user)` when you delete an account.

<a name="your-own-controllers"></a>

## Your Own Controllers

The endpoints are thin. For other rules, such as refusing blocked users, map your own routes and call the same methods:

```csharp
public async Task<IActionResult> Options() => Content(await Passkeys.LoginOptions(), "application/json");

public async Task<IActionResult> Store([FromBody] JsonElement credential)
{
    try
    {
        var user = (User)await Passkeys.Validate(credential);
        if (user.BlockedAt is not null) return Forbid();
        await Auth.Login(user);
        return NoContent();
    }
    catch (PasskeyException) { return UnprocessableEntity(); }
}
```

`RegistrationOptions` and `Register` add a passkey, `ConfirmationOptions` and `Confirm` confirm the password. These methods do not limit the rate; add `throttle:passkeys` to your routes.

<a name="security"></a>

## Security

- The device must verify the user (fingerprint, face, or PIN). A passkey login is therefore not followed by the [two-factor challenge](two-factor.md). Security keys without a PIN cannot be used.
- A challenge works once, in the session that asked for it, until `timeout`. Used challenges are kept in the default [cache](cache.md) store; with several servers, use a shared store.
- The device's signature counter is checked, so a copied key that counts is detected.
- Passkeys keep working after a password change or reset. Delete them when an account was taken over.
- The attestation, which says what kind of device made the passkey, is not requested.

<a name="complete-example"></a>

## Complete Example: Log In With a Passkey

In the [Blog application](examples.md#create-the-application) with `dotblaze make:auth`, follow the [installation](#installation), set `APP_URL=http://localhost:5000` in `.env`, and add `Passkeys.Routes();` to `routes/auth.cs`. Create `resources/views/auth/PasskeyLogin.blade.html`:

```html
@extends('layouts.app')

@section('content')
    <form id="passkey-login">
        @csrf
        <button type="submit">Use a passkey</button>
        <p role="alert"></p>
    </form>
    <script src="/_dotblaze/passkeys.js"></script>
    <script>
        document.getElementById('passkey-login').addEventListener('submit', async event => {
            event.preventDefault();
            try { location.assign((await Passkeys.verify()).redirect); }
            catch (error) { event.target.querySelector('[role=alert]').textContent = error.message; }
        });
    </script>
@endsection
```

Return it from a `guest` route. On a page behind `auth` and `password.confirm`, add a passkey with a form that calls `Passkeys.register({ name })`. The sample application has both, on `/login/passkey` and `/settings`.

Expected: after registering, log out, open the page, and press the button. The browser asks for your fingerprint or PIN, and you are logged in. Press **Delete** in the settings and try again: the page says that the passkey could not be verified. The repository's `tests/Browser/passkeys.e2e.js` does the same with Chromium's virtual authenticator.
