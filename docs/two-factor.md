# Two-Factor Authentication

- [Introduction](#introduction)
- [Installation](#installation)
- [Enabling Two-Factor Authentication](#enabling-two-factor-authentication)
    - [Recovery Codes](#recovery-codes)
- [Authenticating With Two-Factor Authentication](#authenticating-with-two-factor-authentication)
- [Disabling Two-Factor Authentication](#disabling-two-factor-authentication)

<a name="introduction"></a>

## Introduction

Two-factor authentication asks for a six-digit code from an authenticator app (Google Authenticator, 1Password, Authy, ...) after the password, like Laravel Fortify. Codes are time-based one-time passwords (TOTP, RFC 6238); recovery codes let a user in who lost their phone. The sample app shows the whole flow: its settings page turns it on and off, and its login asks for the code.

<a name="installation"></a>

## Installation

New applications have it: three columns on `users`, and a `User` model that implements `ITwoFactorAuthenticatable`:

```csharp
public class User : Model<User>, IAuthenticatable, ITwoFactorAuthenticatable
{
    [Hidden] public string? TwoFactorSecret { get; set; }
    [Hidden] public string? TwoFactorRecoveryCodes { get; set; }
    public DateTime? TwoFactorConfirmedAt { get; set; }
}
```

```csharp
t.Text("two_factor_secret").Nullable();
t.Text("two_factor_recovery_codes").Nullable();
t.DateTime("two_factor_confirmed_at").Nullable();
```

The secret and the recovery codes are stored encrypted with [`Crypt`](encryption.md). `dotblaze make:auth` adds the login challenge (`TwoFactorChallengeController`, `auth/TwoFactorChallenge.blade.html`, and its routes).

<a name="enabling-two-factor-authentication"></a>

## Enabling Two-Factor Authentication

Turning it on takes two steps, so a user cannot lock themselves out with a mistyped secret:

```csharp
await TwoFactor.Enable(user);        // a new secret and recovery codes; not active yet
```

Show the secret, as text and as a QR code of the `otpauth://` URL, so the user can add it to their app:

```html
<p>@TwoFactor.Secret(Model)</p>
<a href="@TwoFactor.QrCodeUrl(Model)">Open in an authenticator app</a>
```

DotBlaze does not draw QR codes; render `QrCodeUrl` with a QR library of your choice. Then ask for the first code from the app:

```csharp
if (!await TwoFactor.Confirm(user, request.Code))
    return Back().WithErrors(new { Code = "The provided two factor authentication code was invalid." });
```

`TwoFactor.Enabled(user)` is true once it is confirmed; `TwoFactor.Pending(user)` while it waits for the first code. Put these pages behind [`password.confirm`](authentication.md#password-confirmation).

<a name="recovery-codes"></a>

### Recovery Codes

`TwoFactor.RecoveryCodes(user)` lists the eight codes to show the user once; `TwoFactor.RegenerateRecoveryCodes(user)` makes new ones. A used recovery code is replaced by a new one.

<a name="authenticating-with-two-factor-authentication"></a>

## Authenticating With Two-Factor Authentication

The login checks the password with `Auth.Validate`, which does not log in. For a user with two-factor authentication it remembers them in the [session](session.md) and sends them to the challenge instead:

```csharp
var user = await Auth.Validate(new { request.Email, request.Password });
if (user is null) return Back().WithErrors(new { Email = "These credentials do not match our records." });

if (user is ITwoFactorAuthenticatable twoFactor && TwoFactor.Enabled(twoFactor))
{
    await TwoFactor.Challenge(twoFactor, request.Remember);
    return RedirectRoute("two-factor.login");
}
await Auth.Login(user, request.Remember);
```

The challenge page accepts a code or a recovery code, and logs the user in when it is right:

```csharp
public async Task<IActionResult> Store([FromForm] string? code, [FromForm(Name = "recovery_code")] string? recoveryCode)
{
    if (!await TwoFactor.CompleteChallenge(code, recoveryCode))
        return Back().WithErrors(new { Code = "The provided two factor authentication code was invalid." });
    return Intended("/");
}
```

Codes from the current 30-second step and one step either side are accepted (clock drift), each only once. Throttle the challenge route (`throttle:5,1`).

<a name="disabling-two-factor-authentication"></a>

## Disabling Two-Factor Authentication

```csharp
await TwoFactor.Disable(user);
```

The `Totp` class (`GenerateSecret`, `Code`, `Matches`) is public too, for one-time codes of your own.
