# Encryption

- [Introduction](#introduction)
- [Configuration](#configuration)
    - [Replacing the Key](#replacing-the-key)
- [Using the Encrypter](#using-the-encrypter)
    - [Encrypting a Value](#encrypting-a-value)
    - [Decrypting a Value](#decrypting-a-value)
- [Complete Example: Encrypted Payload Self-Check](#complete-example)

<a name="introduction"></a>

## Introduction

The `Crypt` facade encrypts and decrypts values with authenticated encryption on top of ASP.NET Core Data Protection. Encrypted values cannot be read or modified without the key; a tampered payload is rejected on decryption. This is the counterpart of Laravel's `Crypt` facade, but payloads are not interchangeable with Laravel's.

<a name="configuration"></a>

## Configuration

Like Laravel, encryption uses the application key, `APP_KEY` in your `.env` file:

```ini
APP_KEY=base64:2fl+Ktvkfl+Fuz4Qp/A75G2RTiWVA/ZoKZvp6fiiM10=
```

`dotblaze new` creates `.env` with a fresh key. To make one yourself, run `key:generate`, which writes it to `.env` (`--show` only prints it):

```bash
dotblaze key:generate
```

A key is `base64:` followed by 32 random bytes, or any string of at least 32 characters. Every server and worker with the same `APP_KEY` can decrypt each other's values. The same key also protects the authentication cookie, CSRF tokens, sessions, flash data, signed URLs, and live components.

> [!WARNING]
> Keep `APP_KEY` secret and out of source control. Replacing it without [keeping the old one](#replacing-the-key) logs every user out and makes values encrypted with the old key unreadable. `key:generate` therefore refuses to replace a key unless you pass `--force`.

Under the hood, DotBlaze derives an ASP.NET Core [Data Protection](https://learn.microsoft.com/aspnet/core/security/data-protection/introduction) key from `APP_KEY` and uses `app.name` as the application name. Without an `APP_KEY`, Data Protection creates and rotates its own keys and stores them in `storage/framework/keys` (change the folder with `app.keys_path`); several servers then have to share that folder.

To keep Data Protection's own keys in another store instead, leave `APP_KEY` empty and call the standard Data Protection API in a [service provider](providers.md):

```csharp
using Microsoft.AspNetCore.DataProtection;

public class AppServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo("/var/dotblaze/keys"));
    }
}
```

<a name="replacing-the-key"></a>

### Replacing the Key

Put the old key in `APP_PREVIOUS_KEYS` (several keys are separated by commas) and set a new `APP_KEY`:

```ini
APP_KEY=base64:new...
APP_PREVIOUS_KEYS=base64:old...
```

New values are encrypted with `APP_KEY`; values made with a previous key can still be read, so users stay logged in and signed URLs keep working. `config/App.cs` reads the variable, which you need to add in applications created before this option existed:

```csharp
key = Env("APP_KEY"),
previous_keys = Env("APP_PREVIOUS_KEYS"),
```

Give every server and worker the same keys. While you deploy, servers that do not have the new key yet cannot read values made with it. Remove a previous key once nothing encrypted with it is left: it stays valid until then, so if a key has **leaked**, do not list it here.

<a name="using-the-encrypter"></a>

## Using the Encrypter

<a name="encrypting-a-value"></a>

### Encrypting a Value

`Crypt.Encrypt` serializes any value to JSON and encrypts it, returning a URL-safe string:

```csharp
var token = Crypt.Encrypt(new { UserId = 1, Expires = DateTime.UtcNow.AddHours(1) });

var secret = Crypt.Encrypt("a plain string");
```

<a name="decrypting-a-value"></a>

### Decrypting a Value

`Crypt.Decrypt<T>` decrypts the payload and deserializes it to `T`. If the payload is corrupt, has been tampered with, or was encrypted with a key that is no longer in the key ring, a `DotBlaze.DecryptException` is thrown:

```csharp
public record ResetPayload(int UserId, DateTime Expires);

try
{
    var payload = Crypt.Decrypt<ResetPayload>(token);
}
catch (DecryptException)
{
    // invalid token
}
```

> [!NOTE]
> Encrypted values carry no expiry of their own. If a value should expire, include a timestamp in it, as above, and check it after decrypting.

<a name="complete-example"></a>

## Complete Example: Encrypted Payload Self-Check

The [Blog template](examples.md#sample-conventions) already configures Data Protection. This command exercises serialization and rejection of invalid ciphertext without printing a secret:

```csharp
// app/Commands/EncryptionDemo.cs
using DotBlaze;

namespace Blog.Commands;

public record DemoPayload(long DocumentId, DateTimeOffset ExpiresAt);

public class EncryptionDemo : Command
{
    public override string Signature => "demo:encryption";

    public override Task<int> Handle()
    {
        var expected = new DemoPayload(42, Date.UtcNow.AddMinutes(10));
        var token = Crypt.Encrypt(expected);
        var actual = Crypt.Decrypt<DemoPayload>(token);
        if (actual != expected || actual.ExpiresAt <= Date.UtcNow)
            throw new InvalidOperationException("Payload verification failed.");

        try
        {
            Crypt.Decrypt<DemoPayload>("not-a-valid-encrypted-payload");
            throw new InvalidOperationException("Invalid ciphertext was accepted.");
        }
        catch (DecryptException)
        {
            Line("Round-trip succeeded; invalid ciphertext rejected.");
        }
        return Task.FromResult(0);
    }
}
```

Run `dotblaze demo:encryption`. Expected exit code: `0`. This demonstrates encryption, not a password-reset implementation: use the [password broker](passwords.md) for single-use reset tokens. Encryption alone neither checks expiration nor prevents replay; those are application rules.
