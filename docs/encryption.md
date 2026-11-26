# Encryption

- [Introduction](#introduction)
- [Configuration](#configuration)
- [Using the Encrypter](#using-the-encrypter)
    - [Encrypting a Value](#encrypting-a-value)
    - [Decrypting a Value](#decrypting-a-value)

<a name="introduction"></a>

## Introduction

The `Crypt` facade encrypts and decrypts values with authenticated encryption on top of ASP.NET Core Data Protection. Encrypted values cannot be read or modified without the key; a tampered payload is rejected on decryption. This is the counterpart of Laravel's `Crypt` facade, but payloads are not interchangeable with Laravel's.

<a name="configuration"></a>

## Configuration

There is no `APP_KEY`. Keys are created and rotated automatically by ASP.NET Core Data Protection. DotBlaze persists them to `storage/framework/keys` under the content root (change the folder with the `app.keys_path` config value) and uses `app.name` as the application name, so restarts do not log users out or make encrypted values undecryptable. The same key ring also protects the authentication cookie, CSRF tokens, and flash data.

> [!WARNING]
> When you run several servers, they must share the key folder, or you must configure another key store.

To use another key store, call the standard Data Protection API in a [service provider](providers.md):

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
