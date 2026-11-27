# Cookies

- [Reading and Writing](#reading-and-writing)
- [Queued Cookies](#queued-cookies)

<a name="reading-and-writing"></a>

## Reading and Writing

The `Cookie` facade uses the current HTTP request and response:

```csharp
var theme = Cookie.Get("theme", "light");
var present = Cookie.Has("theme");
Cookie.Put("theme", "dark");
Cookie.Forget("theme");
```

Without explicit options, response cookies use `HttpOnly`, `SameSite=Lax`, path `/`, and `Secure` on HTTPS. Pass ASP.NET Core's `CookieOptions` to control lifetime, path, domain, and other attributes:

```csharp
Cookie.Put("theme", "dark", new CookieOptions
{
    Path = "/",
    HttpOnly = true,
    Secure = true,
    SameSite = SameSiteMode.Lax,
    MaxAge = TimeSpan.FromDays(30),
});
```

These are ordinary cookies; use `Crypt` if their values need encryption. Match the original path and domain when deleting a cookie. Calls outside an HTTP request fail with a clear error.

<a name="queued-cookies"></a>

## Queued Cookies

```csharp
Cookie.Queue("theme", "dark");
Cookie.QueueForget("obsolete");
return View("settings");
```

Queued cookies are written just before the response headers start, including redirects. The last queued operation for the same name, path, and domain wins. Options are copied when queued. Queue cookies before writing the response body; a response that has already started cannot accept them.

`Get` and `Has` read the incoming request, so a new value is visible on the browser's next request.
