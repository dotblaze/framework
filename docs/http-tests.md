# HTTP Tests

- [Introduction](#introduction)
- [Making Requests](#making-requests)
    - [Submitting Forms and CSRF Tokens](#submitting-forms)
    - [Spoofing PUT and DELETE](#spoofing-put-and-delete)
    - [JSON Requests](#json-requests)
- [Response Assertions](#response-assertions)
    - [Redirects](#redirects)
    - [Validation Errors and Old Input](#validation-errors-and-old-input)
- [Authentication](#authentication)
- [Fakes and HTTP Tests](#fakes-and-http-tests)
- [Not Yet Available](#not-yet-available)

<a name="introduction"></a>

## Introduction

HTTP tests send real requests to your application, running in memory through `WebApplicationFactory`, and check the responses. Every route, middleware, controller, validation rule, and view runs exactly as in production. Set up the `BlogApp` fixture from [Testing: Getting Started](testing.md#the-application-fixture) first.

<a name="making-requests"></a>

## Making Requests

`app.Browser()` returns an `HttpClient` for the in-memory app. It keeps cookies (so a session or login carries over between requests) and does not follow redirects:

```csharp
[Fact]
public async Task Guests_are_redirected_to_login()
{
    var response = await app.Browser().GetAsync("/posts/create");

    Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    Assert.Equal("/login", response.Location());
}
```

Each call to `Browser()` is a new visitor with an empty cookie jar.

<a name="submitting-forms"></a>

### Submitting Forms and CSRF Tokens

DotBlaze validates an anti-forgery (CSRF) token on every `POST`, `PUT`, `PATCH`, and `DELETE`, so a bare `PostAsync` gets `419`:

```csharp
var response = await app.Browser().PostAsync("/register", new FormUrlEncodedContent(fields));
Assert.Equal((HttpStatusCode)419, response.StatusCode);   // 419 | Page Expired
```

Submit forms like a browser does instead: load the page with the form, take the token from its hidden `__RequestVerificationToken` field, and post it with the fields. This extension method does that, and also sends the form page as `Referer` so `Back()` redirects work:

```csharp
using System.Text.RegularExpressions;

public static class BrowserExtensions
{
    /// <summary>GET the page with the form (for its CSRF token and as Referer), then POST the fields.</summary>
    public static async Task<HttpResponseMessage> Submit(this HttpClient client, string formPage, string action, Dictionary<string, string> fields, bool json = false)
    {
        var html = await client.GetStringAsync(formPage);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), $"No CSRF token on {formPage}");

        var request = new HttpRequestMessage(HttpMethod.Post, action)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token }),
        };
        request.Headers.Referrer = new Uri(client.BaseAddress!, formPage);
        if (json) request.Headers.Accept.ParseAdd("application/json");
        return await client.SendAsync(request);
    }

    public static string Location(this HttpResponseMessage response) => response.Headers.Location!.OriginalString;
}
```

```csharp
var browser = app.Browser();
var created = await browser.Submit("/posts/create", "/posts", new() { ["Title"] = "Hello DotBlaze", ["Body"] = "First post." });

Assert.Matches(@"^/posts/\d+$", created.Location());
```

The anti-forgery token is tied to the client's cookies, so get the token and submit with the same client.

<a name="spoofing-put-and-delete"></a>

### Spoofing PUT and DELETE

HTML forms can only `POST`; a `_method` field overrides the method, and it works the same way in tests:

```csharp
var updated = await owner.Submit(postUrl + "/edit", postUrl, new() { ["_method"] = "PUT", ["Title"] = "Hello again", ["Body"] = "Edited." });
var deleted = await owner.Submit(postUrl, postUrl, new() { ["_method"] = "DELETE" });
```

<a name="json-requests"></a>

### JSON Requests

When the request accepts JSON, validation failures return `422 Unprocessable Entity` with an `errors` object instead of a redirect:

```csharp
var response = await app.Browser().Submit("/register", "/register", new() { ["Email"] = "x" }, json: true);

Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
Assert.Contains("\"errors\"", await response.Content.ReadAsStringAsync());
```

<a name="response-assertions"></a>

## Response Assertions

Use the normal `HttpResponseMessage` API with xUnit's assertions:

```csharp
Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(postUrl + "/edit")).StatusCode);
Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(postUrl)).StatusCode);

var html = await owner.GetStringAsync(postUrl);
Assert.Contains("Hello DotBlaze", html);
```

`GetStringAsync` throws when the status is not successful, which makes failures obvious.

<a name="redirects"></a>

### Redirects

Because `Browser()` does not follow redirects, a redirect is a `302` response whose `Location` header you can check. Follow it yourself to see the next page, including flashed messages:

```csharp
var created = await owner.Submit("/posts/create", "/posts", new() { ["Title"] = "Hello DotBlaze", ["Body"] = "First post." });
var show = await owner.GetStringAsync(created.Location());

Assert.Contains("Post created.", show);
```

<a name="validation-errors-and-old-input"></a>

### Validation Errors and Old Input

A failed form validation redirects back to the form, with the errors and old input flashed for one request:

```csharp
var browser = app.Browser();
var response = await browser.Submit("/register", "/register", new()
{
    ["Name"] = "Ali", ["Email"] = "not-an-email", ["Password"] = "short", ["PasswordConfirmation"] = "other",
});
Assert.Equal("/register", response.Location());

var html = await browser.GetStringAsync("/register");
Assert.Contains("value=\"Ali\"", html);
Assert.DoesNotContain("value=\"short\"", html);   // passwords are never flashed
Assert.Contains("The passwords do not match.", html);
```

<a name="authentication"></a>

## Authentication

There is no `ActingAs` helper yet. Log in the way a user does, by submitting the register or login form with the client you then keep using; the authentication cookie stays in that client:

```csharp
var owner = app.Browser();
var registered = await owner.Submit("/register", "/register", new()
{
    ["Name"] = "Ali",
    ["Email"] = "owner@example.com",
    ["Password"] = "password123",
    ["PasswordConfirmation"] = "password123",
});
Assert.Equal("/posts", registered.Location());

Assert.Contains("No posts yet", await owner.GetStringAsync("/posts"));
```

The fixture's database lives for the whole test class, so use a different email address in every test.

<a name="fakes-and-http-tests"></a>

## Fakes and HTTP Tests

> [!WARNING]
> Facade fakes set in a test method (`Queue.Fake()`, `Event.Fake()`, `Http.Fake()`, ...) do **not** apply to requests served by `WebApplicationFactory` today. Fakes are stored per async flow, and the in-memory server handles each request on its own flow. The request sees the real queue, events, and HTTP client.

In HTTP tests, check the effects instead: with the `sync` queue driver jobs have already run when the response arrives, and the database can be inspected as shown in [Database Testing](database-testing.md). Use fakes for code you call directly inside `ServiceScope.Run`, see [Fakes](mocking.md).

<a name="not-yet-available"></a>

## Not Yet Available

Laravel's fluent testing API (`$this->get('/')->assertOk()`, `$this->post(...)->assertRedirect(...)`, `actingAs`, `assertSessionHasErrors`) is planned for a `DotBlaze.Testing` package but not built yet.
