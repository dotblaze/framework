# Rate Limiting

- [Introduction](#introduction)
    - [Cache Configuration](#cache-configuration)
- [Basic Usage](#basic-usage)
    - [Manually Incrementing Attempts](#manually-incrementing-attempts)
    - [Clearing Attempts](#clearing-attempts)
- [Throttling Logins](#throttling-logins)

<a name="introduction"></a>

## Introduction

The `RateLimiter` facade is Laravel's rate limiter: it counts attempts per key within a time window. Only the attempts you record are counted, which is what a login form needs (count failures, clear them on success). For limiting every request to an endpoint, ASP.NET Core's rate limiting middleware can still be added in a provider.

<a name="cache-configuration"></a>

### Cache Configuration

Attempts are stored in `IDistributedCache`, which DotBlaze registers as an in-memory cache. Each server therefore counts on its own; register a shared `IDistributedCache` (for example Redis) in a provider's `Register` to share the counts. A `Cache` facade and the Redis driver are planned for Phase 10.

<a name="basic-usage"></a>

## Basic Usage

`Attempt` runs the callback unless the limit is reached, and counts it:

```csharp
var sent = await RateLimiter.Attempt($"send-message:{user.Id}", maxAttempts: 5, async () =>
{
    await SendMessage();
}, decaySeconds: 60);

if (!sent) return Back().With("status", "Too many messages sent!");
```

<a name="manually-incrementing-attempts"></a>

### Manually Incrementing Attempts

```csharp
if (await RateLimiter.TooManyAttempts("send-message:" + user.Id, 5))
{
    var seconds = await RateLimiter.AvailableIn("send-message:" + user.Id);
    return Back().With("status", $"You may try again in {seconds} seconds.");
}

await RateLimiter.Hit("send-message:" + user.Id, decaySeconds: 60);
```

The window starts at the first hit and lasts `decaySeconds` (default 60). `Attempts(key)` and `RemainingAttempts(key, max)` return the counts.

<a name="clearing-attempts"></a>

### Clearing Attempts

```csharp
await RateLimiter.Clear("send-message:" + user.Id);
```

<a name="throttling-logins"></a>

## Throttling Logins

The `AuthController` from `dotblaze make:auth` allows five failed logins per email and IP address, then locks the form for the rest of the minute:

```csharp
public async Task<IActionResult> Login(LoginRequest request)
{
    var key = $"login:{request.Email.ToLowerInvariant()}|{HttpContext.Connection.RemoteIpAddress}";
    if (await RateLimiter.TooManyAttempts(key, MaxAttempts))
    {
        var seconds = await RateLimiter.AvailableIn(key);
        return Back().WithErrors(new { Email = $"Too many login attempts. Please try again in {seconds} seconds." }).WithInput();
    }

    if (await Auth.Attempt(new { request.Email, request.Password }, request.Remember))
    {
        await RateLimiter.Clear(key);
        return Intended(Home);
    }

    await RateLimiter.Hit(key);
    return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
}
```

> [!NOTE]
> Reading and updating a count are two cache operations, so under heavy concurrent load a few extra attempts can get through.
