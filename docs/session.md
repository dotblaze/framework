# HTTP Session

- [Introduction](#introduction)
    - [Configuration](#configuration)
- [Interacting With the Session](#interacting-with-the-session)
    - [Retrieving Data](#retrieving-data)
    - [Storing Data](#storing-data)
    - [Deleting Data](#deleting-data)
    - [Regenerating the Session ID](#regenerating-the-session-id)
- [Flash Data](#flash-data)

<a name="introduction"></a>

## Introduction

The session keeps data about a visitor between requests, like Laravel's: a cart, a chosen language, the time a password was last confirmed. The visitor's browser holds only an encrypted session id in a cookie; the data itself is stored on the server.

<a name="configuration"></a>

### Configuration

`config/Session.cs`:

```csharp
public class SessionConfig : ConfigFile
{
    public override object Values() => new
    {
        store = "",
        lifetime = 120,
        cookie = ".dotblaze.session",
    };
}
```

| Key | |
|---|---|
| `store` | The [cache store](cache.md) that holds the data. Empty: the default store. Use a `redis` store when there are several servers, or when sessions must survive a restart (the `memory` store is emptied when the app stops). |
| `lifetime` | Minutes of inactivity after which the session expires. Each request that uses the session renews it. |
| `cookie` | The cookie name. |

The session is loaded the first time a request uses it, and saved before the response is sent. A request that never touches the session reads and writes nothing.

<a name="interacting-with-the-session"></a>

## Interacting With the Session

The `Session` facade works in controllers, views, middleware, and live components (it needs an HTTP request). Values are stored as JSON.

<a name="retrieving-data"></a>

### Retrieving Data

```csharp
var count = await Session.Get<int>("cart.count");
var theme = await Session.Get("theme", "light");     // with a fallback
if (await Session.Has("cart.count")) { ... }
var all = await Session.All();                       // every key, as JSON
```

<a name="storing-data"></a>

### Storing Data

```csharp
await Session.Put("cart.count", 3);
await Session.Put("cart", new Cart { Items = items });
await Session.Push("recent.posts", post.Id);         // add to a list
await Session.Increment("visits");
await Session.Decrement("credits", 5);
```

<a name="deleting-data"></a>

### Deleting Data

```csharp
await Session.Forget("cart");
await Session.Forget("cart", "theme");
var code = await Session.Pull<string>("login-code");   // read and remove
await Session.Flush();                                 // everything
```

<a name="regenerating-the-session-id"></a>

### Regenerating the Session ID

`Auth.Login` gives the visitor a new session id (keeping the data), which prevents session fixation, and `Auth.Logout` removes the data and starts a new session, like Laravel. To do it yourself:

```csharp
await Session.Regenerate();    // new id, same data
await Session.Invalidate();    // new id, no data
var id = await Session.Id();
```

<a name="flash-data"></a>

## Flash Data

Data for the next request only (a status message after a redirect, validation errors, old input) does not use the session: it is flash data, stored in an encrypted cookie with `.With(key, value)`, see [Responses](responses.md#redirecting-with-flashed-data).
