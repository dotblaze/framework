# Cache

- [Introduction](#introduction)
- [Complete Example: Cache Miss, Hit, and Invalidation](#complete-example)
- [Configuration](#configuration)
    - [Drivers](#drivers)
    - [Cache Failover](#cache-failover)
- [Cache Usage](#cache-usage)
    - [Retrieving Items](#retrieving-items-from-the-cache)
    - [Storing Items](#storing-items-in-the-cache)
    - [Retrieve and Store](#retrieve-store)
    - [Incrementing and Decrementing](#incrementing-decrementing-values)
    - [Extending an Item's Lifetime](#extending-an-items-lifetime)
    - [Removing Items](#removing-items-from-the-cache)
    - [Accessing Multiple Stores](#accessing-multiple-cache-stores)
- [Cache Tags](#cache-tags)
- [Atomic Locks](#atomic-locks)
- [Testing](#testing)
- [Custom Drivers](#custom-drivers)

<a name="complete-example"></a>

## Complete Example: Cache Miss, Hit, and Invalidation

Create this command in the [Blog template](examples.md#sample-conventions):

```csharp
// app/Commands/CacheDemo.cs
using DotBlaze;

namespace Blog.Commands;

public class CacheDemo : Command
{
    public override string Signature => "demo:cache";
    public override async Task<int> Handle()
    {
        Cache.Fake();
        var calls = 0;
        Task<int> Calculate() => Task.FromResult(++calls);
        var first = await Cache.Remember("demo:count", TimeSpan.FromMinutes(1), Calculate);
        var second = await Cache.Remember("demo:count", TimeSpan.FromMinutes(1), Calculate);
        await Cache.Forget("demo:count");
        var third = await Cache.Remember("demo:count", TimeSpan.FromMinutes(1), Calculate);
        if (first != 1 || second != 1 || third != 2 || calls != 2)
            throw new InvalidOperationException("Unexpected cache behavior.");
        Line("miss=1; hit=1; after invalidation=2");
        return 0;
    }
}
```

Run `dotblaze demo:cache`. Expected output is the line above; no shared cache is changed. Use the same invalidation key after successful writes in real application code. Include the tenant/user identity in a key when the cached data is private. `Remember` caches a result; it does not make arbitrary callback side effects exactly-once.

<a name="introduction"></a>

## Introduction

The `Cache` facade is Laravel's cache: store the result of slow work (queries, API calls) for a while and read it back fast. Values are stored as JSON, so anything System.Text.Json can serialize works.

```csharp
var count = await Cache.Remember("posts.count", TimeSpan.FromMinutes(5), () => Post.Query().Count());
```

<a name="configuration"></a>

## Configuration

`config/Cache.cs`:

```csharp
public class CacheConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "memory",
        prefix = "cache:",
        stores = new
        {
            memory = new { driver = "memory" },
            redis = new { driver = "redis", connection = "cache" },
        },
    };
}
```

| Key | Description |
|---|---|
| `default` | The store used by the facade. Defaults to `memory`. |
| `prefix` | Prepended to every key (also `stores.*.prefix` per store). |
| `stores.*.driver` | `memory`, `database`, `redis`, or [`failover`](#cache-failover). |
| `stores.*.stores` | For `failover`: the stores to try, in order. |
| `stores.*.connection` | For `redis`: the [Redis connection](redis.md#configuration). |
| `limiter` | The store the [rate limiter](rate-limiting.md) uses. Defaults to `default`. |

<a name="drivers"></a>

### Drivers

| Driver | |
|---|---|
| `memory` | In the process. Fast, but each server (and each `queue:work` process) has its own, and it is empty after a restart. |
| `database` | The `cache` and `cache_locks` tables of a database connection. Shared by every server without extra infrastructure; slower than Redis. |
| `redis` | Shared by every server. Needs the `DotBlaze.Redis` package, see [Redis](redis.md). |

With more than one server, use `redis` or `database`, so that `Cache.Forget`, counters, and locks mean the same thing everywhere.

The `database` store's tables come with the application template (the `create_cache_table` migration). Its options are `connection` (default: the default connection), `table` (`cache`), and `lock_table` (`cache_locks`). In `stores` of `config/Cache.cs`:

```csharp
database = new { driver = "database", table = "cache", lock_table = "cache_locks" },
```

<a name="cache-failover"></a>

### Cache Failover

A `failover` store uses the first of its stores that works, so that the application keeps running when Redis is down:

```csharp
@default = "failover",
stores = new
{
    failover = new { driver = "failover", stores = new[] { "redis", "database" } },
    redis = new { driver = "redis", connection = "cache" },
    database = new { driver = "database" },
},
```

When a store throws an exception, the next one is used, the error is logged, and a `CacheFailedOver` event is dispatched (once until the store works again). The failing store is then left alone for five seconds, so that requests do not all wait for it.

The stores do not copy each other's items: after a switch the cache starts empty, counters start again, and a lock held in one store is not seen in the other. `Flush` empties every store that can be reached.

<a name="cache-usage"></a>

## Cache Usage

<a name="retrieving-items-from-the-cache"></a>

### Retrieving Items

```csharp
var name = await Cache.Get<string>("user:1:name");               // null when missing
var theme = await Cache.Get("user:1:theme", "light");            // with a fallback
var stats = await Cache.Get<DashboardStats>("dashboard");        // any JSON-serializable type

if (await Cache.Has("dashboard")) { ... }
if (await Cache.Missing("dashboard")) { ... }
```

<a name="storing-items-in-the-cache"></a>

### Storing Items

```csharp
await Cache.Put("dashboard", stats, TimeSpan.FromMinutes(10));
await Cache.Put("settings", settings);            // no ttl: forever
await Cache.Forever("settings", settings);

var added = await Cache.Add("welcome-sent:1", true, TimeSpan.FromDays(1));   // only if missing (atomic)
```

<a name="retrieve-store"></a>

### Retrieve and Store

`Remember` returns the cached value, or runs the callback, stores its result, and returns it:

```csharp
var users = await Cache.Remember("users.active", TimeSpan.FromMinutes(5), async () =>
    (await User.Where(u => u.Active).Get()).ToList());

var config = await Cache.RememberForever("remote-config", () => FetchRemoteConfig());
```

`Pull` reads a value and deletes it:

```csharp
var code = await Cache.Pull<string>("login-code:1");
```

<a name="incrementing-decrementing-values"></a>

### Incrementing and Decrementing

Counters are atomic on every driver. A missing key counts as `0`, and the key's expiry is kept:

```csharp
await Cache.Increment("visits");
await Cache.Increment("visits", 5);
await Cache.Decrement("stock:42");
var visits = await Cache.Get<long>("visits");
```

<a name="extending-an-items-lifetime"></a>

### Extending an Item's Lifetime

`Touch` gives an existing item a new lifetime, counted from now, without reading or rewriting its value. It returns `false` if the item does not exist:

```csharp
await Cache.Touch("dashboard", TimeSpan.FromMinutes(10));
await Cache.Touch("dashboard");   // keep it forever
```

<a name="removing-items-from-the-cache"></a>

### Removing Items

```csharp
await Cache.Forget("dashboard");
await Cache.Flush();   // every key of the store's prefix
```

`dotblaze cache:clear [store]` flushes a store from the command line. On `redis` with an empty prefix, `Flush` empties the whole Redis database, like Laravel; keep a prefix when the database is shared.

<a name="accessing-multiple-cache-stores"></a>

### Accessing Multiple Stores

```csharp
var value = await Cache.Store("redis").Get<string>("key");
await Cache.Store("memory").Put("key", "value", TimeSpan.FromSeconds(30));
```

<a name="cache-tags"></a>

## Cache Tags

Tags remove related items together, without knowing their keys. They work with every store:

```csharp
await Cache.Tags("posts", "users").Put("posts:by:1", posts, TimeSpan.FromMinutes(10));
var stats = await Cache.Tags("posts").Remember("post-stats", TimeSpan.FromMinutes(10), () => PostStats());

var posts = await Cache.Tags("posts", "users").Get<List<PostDto>>("posts:by:1");

await Cache.Tags("posts").Flush();   // removes both items
```

`Tags` returns a `TaggedCache` with the methods above, except `Lock`. For another store, use `Cache.Store("redis").Tags(...)`.

- Read an item with the same tags it was stored with. Their order does not matter, unlike in Laravel. `Cache.Get("posts:by:1")` and `Cache.Tags("posts").Get(...)` do not find the item above.
- `Flush` removes the items that have **at least one** of the given tags.
- If a tag is flushed while `Remember` computes a value, the value is returned but not kept, so data from before the flush does not come back.
- Each operation first reads one small key per tag (`tag:{name}:id`).

> [!NOTE]
> `Flush` makes the items unreachable; the store frees their space when they expire. Give tagged items a ttl: a tagged `Forever` item keeps its space until the whole store is flushed. The `database` store deletes an expired row only when its key is read, so with tags, delete expired rows on a [schedule](scheduling.md): `DB.Table("cache").Where("expiration", "<=", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).Delete()`.

<a name="atomic-locks"></a>

## Atomic Locks

A lock makes sure only one process does something at a time, across servers when the store is `redis`:

```csharp
var ran = await Cache.Lock("reports:daily", TimeSpan.FromMinutes(5)).Get(async () =>
{
    await BuildDailyReport();
});   // false if another process holds the lock

await Cache.Lock("invoice:42", TimeSpan.FromSeconds(30)).Block(TimeSpan.FromSeconds(10), async () =>
{
    await ChargeInvoice(42);
});   // waits up to 10 seconds, otherwise TimeoutException
```

Without a callback, `Get()` returns whether you got the lock and `Release()` frees it. The lock expires after its ttl even if it is never released. Only the owner can release it; to release it in another process, pass the owner along:

```csharp
var lockHandle = Cache.Lock("import", TimeSpan.FromMinutes(10));
if (await lockHandle.Get())
    await new ImportJob { LockOwner = lockHandle.Owner }.Dispatch();

// in the job
await Cache.Lock("import", TimeSpan.FromMinutes(10), LockOwner).Release();
```

<a name="testing"></a>

## Testing

`Cache.Fake()` gives the current test flow an empty in-memory cache (every store name maps to it), so tests do not see each other's values:

```csharp
var cache = Cache.Fake();
await service.RefreshDashboard();
Assert.NotNull(await cache.Get<DashboardStats>("dashboard"));
```

See [Fakes](mocking.md) for where fakes apply.

<a name="custom-drivers"></a>

## Custom Drivers

Implement `ICacheStore` (get, put, add, increment, forget, flush, and locks; `Touch` has a default that reads and rewrites the value) and an `ICacheConnector` that creates it from the store's config section, then register the connector under the driver name:

```csharp
services.AddKeyedSingleton<ICacheConnector, DynamoCacheConnector>("dynamodb");
```
