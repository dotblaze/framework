# Helpers

- [Introduction](#introduction)
- [Available Methods](#available-methods)
- [Strings](#strings)
    - [Fluent Strings](#fluent-strings)
- [Arrays](#arrays)
- [Miscellaneous](#miscellaneous)

<a name="introduction"></a>

## Introduction

DotBlaze includes a small set of static helpers modelled on Laravel's `Str` and `Arr` classes. They are plain utilities: no state, no dependency injection, and no fake, so they work anywhere, including outside a request.

The helpers live in the `DotBlaze.Support` namespace, which the template imports globally. The `Collect`, `Abort`, `Report`, and `Rescue` functions come from `DotBlaze.Support.Functions`, imported with `using static`, so they can be called like global functions.

<a name="available-methods"></a>

## Available Methods

**Strings:** [Str.Slug](#method-str-slug), [Str.Limit](#method-str-limit), [Str.Random](#method-str-random), [Str.Uuid](#method-str-uuid), [Str.OrderedUuid](#method-str-ordered-uuid), [Str.Ulid](#method-str-ulid), [Str.Of](#fluent-strings)

**Arrays:** [Arr.Get](#method-arr-get), [Arr.Set](#method-arr-set), [Arr.Only](#method-arr-only), [Arr.Dot](#method-arr-dot), [Arr.Undot](#method-arr-undot), [Arr.Wrap](#method-arr-wrap)

**Miscellaneous:** [Abort](#method-abort), [Collect](#method-collect), [Report](#method-report), [Rescue](#method-rescue), [Url.Route](#method-url-route), [Request.WantsJson](#method-request-wants-json), [Request.File](#method-request-file)

<a name="strings"></a>

## Strings

<a name="method-str-slug"></a>

#### `Str.Slug()`

Generates a URL-friendly "slug" from a string. Accents are removed, letters are lowercased, and every run of other characters becomes the separator:

```csharp
Str.Slug("Hello World!");           // "hello-world"
Str.Slug("  Café  Crème  ");       // "cafe-creme"
Str.Slug("C# & .NET 10");          // "c-net-10"
Str.Slug("Hello World", '_');       // "hello_world"
```

<a name="method-str-limit"></a>

#### `Str.Limit()`

Truncates a string to the given length and appends an ending (default `...`) when it was cut:

```csharp
Str.Limit("Hello world", 5);        // "Hello..."
Str.Limit("Hello", 10);             // "Hello"
Str.Limit("Hello world", 5, " >");  // "Hello >"
```

<a name="method-str-random"></a>

#### `Str.Random()`

Generates a cryptographically secure random string of letters and digits. The default length is 16:

```csharp
var token = Str.Random(32);
```

<a name="method-str-uuid"></a>

#### `Str.Uuid()`

Generates a random (version 4) UUID string:

```csharp
var id = Str.Uuid();   // "e3c2b7a0-..."
```

`Str.IsUuid(value)` checks the format.

<a name="method-str-ordered-uuid"></a>

#### `Str.OrderedUuid()`

Generates a time-ordered (version 7) UUID, so ids created later sort after earlier ones; database indexes like that better than random UUIDs:

```csharp
var id = Str.OrderedUuid();   // "019a7c3e-..."
```

<a name="method-str-ulid"></a>

#### `Str.Ulid()`

Generates a [ULID](https://github.com/ulid/spec): 26 characters, time-ordered (milliseconds) with 80 random bits, and shorter than a UUID. Ids created in the same millisecond by one process keep increasing. `Str.IsUlid(value)` checks the format:

```csharp
var id = Str.Ulid();   // "01JDZ3W6N8Q4XK7Y2R5T9V0BCE"
```

<a name="fluent-strings"></a>

### Fluent Strings

`Str.Of` wraps a string in a `Stringable`, so you can chain operations, like Laravel's `Str::of()`:

```csharp
var slug = Str.Of("  New Title ").Trim().Lower().Replace(" ", "-").ToString();   // "new-title"
```

A `Stringable` supports `Trim()`, `Lower()`, `Upper()`, `Replace(search, replace)`, `Slug(separator)`, and `Limit(limit, end)`. Call `ToString()` or assign it to a `string` (there is an implicit conversion) to get the result.

<a name="arrays"></a>

## Arrays

The `Arr` methods work on nested dictionaries (`IDictionary<string, object?>`), the closest .NET equivalent of PHP's associative arrays, using dot notation for nested keys.

```csharp
var data = new Dictionary<string, object?>
{
    ["user"] = new Dictionary<string, object?>
    {
        ["name"] = "Ali",
        ["address"] = new Dictionary<string, object?> { ["city"] = "Bandung" },
    },
    ["active"] = true,
};
```

<a name="method-arr-get"></a>

#### `Arr.Get()`

Retrieves a value from a nested dictionary using dot notation. It returns the fallback when a key is missing or the value is not of type `T`:

```csharp
Arr.Get(data, "user.address.city", "-");    // "Bandung"
Arr.Get(data, "user.address.zip", "-");     // "-"
Arr.Get<string>(data, "user.name");         // "Ali"
```

<a name="method-arr-set"></a>

#### `Arr.Set()`

Sets a value using dot notation, creating nested dictionaries as needed:

```csharp
Arr.Set(data, "user.address.city", "Jakarta");
```

<a name="method-arr-only"></a>

#### `Arr.Only()`

Returns a new dictionary with only the given top-level keys. Missing keys are skipped:

```csharp
var subset = Arr.Only(input, "name", "email");
```

<a name="method-arr-dot"></a>

#### `Arr.Dot()`

Flattens a nested dictionary into a single level, with dot-notation keys:

```csharp
var flat = Arr.Dot(data);
// ["user.name"] = "Ali", ["user.address.city"] = "Bandung", ["active"] = true
```

<a name="method-arr-undot"></a>

#### `Arr.Undot()`

The reverse of `Arr.Dot`: expands dot-notation keys into nested dictionaries:

```csharp
var nested = Arr.Undot(flat);
Arr.Get<string>(nested, "user.address.city");   // "Bandung"
```

<a name="method-arr-wrap"></a>

#### `Arr.Wrap()`

Wraps a value in a `List<object?>`. `null` becomes an empty list, a sequence becomes a list of its items, and a string or any other value becomes a one-item list:

```csharp
Arr.Wrap(null);              // []
Arr.Wrap("abc");             // ["abc"]
Arr.Wrap(new[] { 1, 2 });    // [1, 2]
Arr.Wrap(5);                 // [5]
```

<a name="miscellaneous"></a>

## Miscellaneous

<a name="method-abort"></a>

#### `Abort()`

Stops the request with an HTTP error, which is rendered by the [exception handler](errors.md#http-exceptions). `AbortIf` and `AbortUnless` take a condition first:

```csharp
Abort(404);
Abort(403, "You may not edit this post.");
AbortIf(!post.Published, 404);
AbortUnless(user.IsAdmin, 403);
```

<a name="method-collect"></a>

#### `Collect()`

Creates a [collection](collections.md) from any sequence, like Laravel's `collect()` helper:

```csharp
var names = Collect(users).Where(u => u.Active).Pluck(u => u.Name);
```

<a name="method-report"></a>

#### `Report()`

Reports an exception through the [exception handler](errors.md#the-report-helper) (log, report callbacks) and carries on:

```csharp
catch (PaymentException e)
{
    await Report(e);
}
```

<a name="method-rescue"></a>

#### `Rescue()`

Runs a callback and returns a fallback value if it throws. The exception is reported unless `report: false` is given:

```csharp
var rate = await Rescue(() => ExchangeRates.Fetch("EUR"), fallback: 1.0m);
```

<a name="method-url-route"></a>

#### `Url.Route()`

An extension method on MVC's `IUrlHelper` that generates the URL of a named route, like Laravel's `route()` helper. It throws if the route does not exist or a parameter is missing:

```csharp
var url = Url.Route("posts.show", new { post = 1 });   // "/posts/1"
```

In controllers, `RedirectRoute("posts.show", new { post = post.Id })` redirects to a named route, and in views `@Route("posts.index")` prints its URL. See [Routing](routing.md).

<a name="method-request-wants-json"></a>

#### `Request.WantsJson()`

An extension method on `HttpRequest` that returns `true` when the client asks for JSON (an `Accept: application/json` header, or `X-Requested-With: XMLHttpRequest`):

```csharp
if (Request.WantsJson()) return Json(post);
```

<a name="method-request-file"></a>

#### `Request.File()`

An extension method on `HttpRequest` that returns an uploaded file from the form, or `null`:

```csharp
var avatar = Request.File("avatar");
```

See [File Storage](filesystem.md) for storing uploads.
