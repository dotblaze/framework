# Validation

- [Introduction](#introduction)
- [Complete Example: Request, Form, and Assertions](#complete-example)
- [Standalone Validation](#standalone-validation)
- [Validation Quickstart](#validation-quickstart)
    - [Defining the Routes](#quickstart-defining-the-routes)
    - [Writing the Form Request](#quickstart-writing-the-form-request)
    - [Writing the Controller](#quickstart-writing-the-controller)
    - [Displaying the Validation Errors](#displaying-the-validation-errors)
    - [Repopulating Forms](#repopulating-forms)
- [Form Request Validation](#form-request-validation)
    - [Creating Form Requests](#creating-form-requests)
    - [Authorizing Form Requests](#authorizing-form-requests)
    - [Customizing the Error Messages](#customizing-the-error-messages)
    - [Validation Error Response Format](#validation-error-response-format)
- [Inline Validation](#inline-validation)
- [Manually Adding Errors](#manually-adding-errors)
- [Available Validation Rules](#available-validation-rules)
- [Validating Files](#validating-files)
- [Validating Passwords](#validating-passwords)
- [Unique and Exists](#unique-and-exists)
- [Localization](#localization)

To show the errors while the user types, see [Precognition](precognition.md).

<a name="complete-example"></a>

## Complete Example: Request, Form, and Assertions

The [complete blog](examples.md#validation-and-authorization) supplies `PostRequest`, its action, and the Blade form that displays errors and old input. Its [HTTP test](examples.md#automated-http-tests) proves invalid JSON is rejected before a row is saved.

For validation outside HTTP, create this self-contained command:

```csharp
// app/Commands/ValidationDemo.cs
using DotBlaze;
using FluentValidation;

namespace Blog.Commands;

public record SubscriberInput(string Email);

public class ValidationDemo : Command
{
    public override string Signature => "demo:validation";
    public override async Task<int> Handle()
    {
        var rules = Validator.Make<SubscriberInput>(rule =>
            rule.Field(input => input.Email).NotEmpty().EmailAddress());
        var valid = await rules.ValidateAsync(new SubscriberInput("ada@example.test"));
        var invalid = await rules.ValidateAsync(new SubscriberInput("not-an-email"));
        if (!valid.IsValid || invalid.IsValid)
            throw new InvalidOperationException("Unexpected validation result.");
        Line("Valid address accepted; invalid address rejected.");
        return 0;
    }
}
```

Run `dotblaze demo:validation`. This returns validation results; it does not produce redirects or 422 responses by itself. Those HTTP behaviors belong to the form-request filter.

<a name="introduction"></a>

## Introduction

DotBlaze validates incoming data with form requests, like Laravel's `FormRequest`. The rules themselves are written with [FluentValidation](https://docs.fluentvalidation.net), so instead of strings such as `'required|email'` you write `r.Field(x => x.Email).NotEmpty().EmailAddress()` and the compiler checks the property names.

For small forms, you can also [validate inline](#inline-validation) in the controller with `RuleSet<T>`, without a form request class.

<a name="standalone-validation"></a>

## Standalone Validation

Use `Validator` in a service, job, command, or controller:

```csharp
using FluentValidation;

var result = await Validator.Validate(input, rules =>
{
    rules.Field(x => x.Email).NotEmpty().EmailAddress();
});
if (!result.IsValid)
    foreach (var error in result.Errors)
        Log.Warning("{Field}: {Message}", error.PropertyName, error.ErrorMessage);
```

`Validator.Make<T>(configure)` returns a reusable `RuleSet<T>`. `Validator.ValidateOrThrow(input, configure)` throws FluentValidation's `ValidationException` when validation fails. Both validation methods await async rules and accept a cancellation token. They return validation results or throw; automatic HTTP redirects and 422 responses remain the responsibility of `FormRequest<T>`.

<a name="validation-quickstart"></a>

## Validation Quickstart

This walk-through follows the post form of the sample blog.

<a name="quickstart-defining-the-routes"></a>

### Defining the Routes

```csharp
Route.Middleware("auth").Group(() =>
{
    Route.Resource<PostController>("/posts", parameter: "post");
});
```

<a name="quickstart-writing-the-form-request"></a>

### Writing the Form Request

```csharp
using FluentValidation;

namespace SampleApp.Requests;

public class PostRequest : FormRequest<PostRequest>
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";

    public override void Rules(RuleSet<PostRequest> r)
    {
        r.Field(x => x.Title).NotEmpty().MaximumLength(255);
        r.Field(x => x.Body).NotEmpty();
    }
}
```

<a name="quickstart-writing-the-controller"></a>

### Writing the Controller

Take the form request as an action parameter. DotBlaze validates it before the action runs, so inside the action the data is valid:

```csharp
public async Task<IActionResult> Store(PostRequest request)
{
    var post = new Post { UserId = (long)Auth.Id()! };
    await post.Update(new { request.Title, request.Body });
    return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post created.");
}
```

When validation fails, the action is not called. Instead:

- A normal browser request is redirected back to the previous page (the `Referer`, or `/`) with the errors and the old input flashed.
- A request that [wants JSON](requests.md#content-negotiation) gets a `422 Unprocessable Entity` response (see [format](#validation-error-response-format)).

<a name="displaying-the-validation-errors"></a>

### Displaying the Validation Errors

Views read the flashed errors with helpers from `DotBlazePage`:

```html
<input type="text" name="Title" value="{{ Old("Title", Model.Title) }}" />
@if (Error("Title") is string error)
    <span class="text-sm text-red-600">{{ error }}</span>
@endif
```

| Helper | Returns |
|---|---|
| `Error(field)` | The first message for the field, or `null`. |
| `Errors(field)` | All messages for the field (an empty list when there are none). |
| `HasErrors()` | `true` when any error was flashed. |

```html
@if (HasErrors())
    <div class="text-red-600">Please fix the errors below.</div>
@endif

@foreach (var message in Errors("Password"))
    <p>{{ message }}</p>
@endforeach
```

Errors are keyed by property name. Lookups ignore case and underscores, so `Error("title")` and `Error("Title")` are the same.

<a name="repopulating-forms"></a>

### Repopulating Forms

`Old(field, fallback)` returns the value the user submitted, or the fallback when there is none:

```html
<textarea name="Body">{{ Old("Body") ?? Model.Body }}</textarea>
```

Like Laravel, DotBlaze never flashes passwords: any field whose name contains `password` (for example `Password` and `PasswordConfirmation`), the CSRF token, and `_method` are left out of the old input.

Errors and old input are flash data: they are removed at the end of the request that reads them. See [how long flash data lives](responses.md#how-long-flash-data-lives).

<a name="form-request-validation"></a>

## Form Request Validation

<a name="creating-form-requests"></a>

### Creating Form Requests

A form request is a class that derives from `FormRequest<TSelf>`, passing its own type, and implements `Rules`. It is filled from the form fields and query string, or from the body of a JSON request (`Content-Type: application/json`, property names in any casing), so the same request class serves forms and API clients. The sample app keeps them in `app/Http/Requests`:

```csharp
public class RegisterRequest : FormRequest<RegisterRequest>
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string PasswordConfirmation { get; set; } = "";

    public override void Rules(RuleSet<RegisterRequest> r)
    {
        r.Field(x => x.Name).NotEmpty().MaximumLength(255);
        r.Field(x => x.Email).NotEmpty().EmailAddress().MaximumLength(255)
            .MustAsync(async (email, _) => !await User.Where(u => u.Email == email).Exists())
            .WithMessage("This email is already registered.");
        r.Field(x => x.Password).NotEmpty().MinimumLength(8);
        r.Field(x => x.PasswordConfirmation).Equal(x => x.Password).WithMessage("The passwords do not match.");
    }
}
```

`RuleSet<T>` is a FluentValidation `AbstractValidator<T>`; `Field(...)` is its `RuleFor(...)`. Add `using FluentValidation;` to get the rule methods. Asynchronous rules such as `MustAsync` are supported, which is how the example checks for a duplicate email in the database.

The properties are filled by MVC model binding from the form, query string, and route values. Form field names must match the property names (case-insensitive): name the confirmation field `PasswordConfirmation`, not `password_confirmation`.

<a name="authorizing-form-requests"></a>

### Authorizing Form Requests

Override `Authorize()` to decide whether the current user may make the request at all. Returning `false` stops the request with an empty `403 Forbidden` response before validation runs:

```csharp
public override bool Authorize() => Auth.Check();
```

`Authorize()` is synchronous and has no access to route models; for ownership checks against a bound model, check in the action as the sample's `PostController` does.

<a name="customizing-the-error-messages"></a>

### Customizing the Error Messages

Use FluentValidation's `WithMessage` and `WithName`:

```csharp
r.Field(x => x.Title).NotEmpty().WithMessage("Every post needs a title.");
r.Field(x => x.Body).NotEmpty().WithName("Content");   // "'Content' must not be empty."
```

<a name="validation-error-response-format"></a>

### Validation Error Response Format

For JSON requests, a failed validation returns `422` with the first message and every message per property:

```json
{
  "message": "'Email' is not a valid email address.",
  "errors": {
    "Email": ["'Email' is not a valid email address."],
    "Password": ["'Password' must not be empty."]
  }
}
```

Property names in `errors` are kept as declared (PascalCase).

<a name="inline-validation"></a>

## Inline Validation

`RuleSet<T>` can validate an ordinary input object; it does not need to inherit from `FormRequest<T>`. For example:

```csharp
public class PostInput
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
}
```

In a controller deriving from `BaseController`, add `using FluentValidation;` and `using Microsoft.AspNetCore.Mvc;`, then define and run the rules inside the action. This example uses the authenticated route from the [quickstart](#quickstart-defining-the-routes):

```csharp
public async Task<IActionResult> Store([FromForm] PostInput input)
{
    var rules = new RuleSet<PostInput>();
    rules.Field(x => x.Title).NotEmpty().MaximumLength(255);
    rules.Field(x => x.Body).NotEmpty();

    var result = await rules.ValidateAsync(input);
    if (!result.IsValid)
    {
        var errors = result.Errors.GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

        if (Request.WantsJson())
            return UnprocessableEntity(new { message = errors.First().Value[0], errors });

        return Back().WithErrors(errors).WithInput();
    }

    var post = new Post { UserId = (long)Auth.Id()! };
    await post.Update(new { input.Title, input.Body });
    return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post created.");
}
```

Inline validation does not automatically stop the action or produce an error response: check `IsValid` and return before saving. The example returns the same `422` error format for requests that [want JSON](requests.md#content-negotiation), or redirects back with errors and old input for the existing `Error(...)` and `Old(...)` view helpers. `ValidateAsync` also supports asynchronous rules such as `MustAsync`.

This action binds form fields with `[FromForm]`. For a JSON-only action, use `[FromBody] PostInput input` and have clients send `Accept: application/json` for JSON errors. Ordinary input objects use MVC model binding; the automatic form-or-JSON binding described above is provided by `FormRequest<T>`.

In a [Live component](live-features-validation.md#inline-rules) deriving from `LiveComponent<TSelf>`, pass the rules to `Validate` instead; it fills the component's error bag and stops the action on failure:

```csharp
await Validate(r => r.Field(x => x.Title).NotEmpty().MaximumLength(255));
```

<a name="manually-adding-errors"></a>

## Manually Adding Errors

Some checks only make sense in the action, such as a failed login. Redirect back with `WithErrors` and `WithInput`, and the view helpers show them like any other validation error:

```csharp
public async Task<IActionResult> Login(LoginRequest request)
{
    if (await Auth.Attempt(new { request.Email, request.Password }, request.Remember))
        return Intended("/posts");

    return Back().WithErrors(new { Email = "These credentials do not match our records." }).WithInput();
}
```

<a name="available-validation-rules"></a>

## Available Validation Rules

Every FluentValidation validator is available, for example:

| Laravel | DotBlaze (FluentValidation) |
|---|---|
| `required` | `.NotEmpty()` |
| `email` | `.EmailAddress()` |
| `min:8` (string) | `.MinimumLength(8)` |
| `max:255` (string) | `.MaximumLength(255)` |
| `between:1,10` | `.InclusiveBetween(1, 10)` |
| `in:draft,published` | `.Must(v => new[] { "draft", "published" }.Contains(v))` |
| `regex:/^\d+$/` | `.Matches(@"^\d+$")` |
| `same:password` | `.Equal(x => x.Password)` |
| `unique:users,email` | [`.Unique((User u) => u.Email)`](#unique-and-exists) |
| `exists:categories,id` | [`.Exists((Category c) => c.Id)`](#unique-and-exists) |
| `image`, `mimes:jpg,pdf`, `max:2048` (file) | [`.Image()`, `.Mimes("jpg", "pdf")`, `.MaxKilobytes(2048)`](#validating-files) |
| `Password::min(12)->mixedCase()` | [`.MinimumLength(12).MixedCase()`](#validating-passwords) |

Refer to the [FluentValidation documentation](https://docs.fluentvalidation.net/en/latest/built-in-validators.html) for the full list, conditions (`When`), and custom validators.

<a name="validating-files"></a>

## Validating Files

These rules work on an `IFormFile` property of a form request, and on a [`LiveFile`](live.md) in a live component:

```csharp
public class AvatarRequest : FormRequest<AvatarRequest>
{
    public IFormFile? Avatar { get; set; }

    public override void Rules(RuleSet<AvatarRequest> r) =>
        r.Field(x => x.Avatar).NotNull().Image().MaxKilobytes(2048).Dimensions(minWidth: 200, minHeight: 200);
}
```

| Rule | Description |
|---|---|
| `Image()` | JPEG, PNG, GIF, BMP, or WebP. SVG is refused, because it can contain scripts. |
| `Mimes("jpg", "pdf", ...)` | One of these types. |
| `Extensions("csv", ...)` | The file's name has one of these extensions. The contents are not checked. |
| `MaxKilobytes(n)`, `MinKilobytes(n)` | Size limits, in units of 1024 bytes. |
| `Dimensions(...)` | Image size in pixels: `width`, `height`, `minWidth`, `minHeight`, `maxWidth`, `maxHeight`, and `ratio` (width divided by height). |

- `Image` and `Mimes` check both the extension and the first bytes, so `virus.exe` renamed to `photo.png` is refused. They do not check that the rest of the file is intact or harmless.
- `Mimes` knows common image, document, audio, video, and archive types. Text formats such as csv have no recognizable first bytes: `Mimes("csv")` throws, use `Extensions`.
- A missing file passes; add `NotNull()` to require one. For a list of files, use `r.RuleForEach(x => x.Photos).Image()`.
- Kestrel refuses request bodies over about 28 MB before validation runs.

<a name="validating-passwords"></a>

## Validating Passwords

```csharp
r.Field(x => x.Password).NotEmpty().MinimumLength(12).Letters().MixedCase().Numbers().Symbols().Uncompromised();
```

`Uncompromised()` refuses passwords that appear in known data leaks, using [haveibeenpwned.com](https://haveibeenpwned.com/Passwords). Only the first five characters of the password's SHA-1 hash are sent. If the service cannot be reached within 5 seconds, the password is accepted. `Uncompromised(3)` allows up to three appearances. In tests, fake the request with [`Http.Fake`](http-client.md#faking-responses).

<a name="unique-and-exists"></a>

## Unique and Exists

Name the model in the lambda:

```csharp
r.Field(x => x.Email).Unique((User u) => u.Email);
r.Field(x => x.Email).Unique((User u) => u.Email, ignore: Auth.Id());                       // editing your own profile
r.Field(x => x.CategoryId).Exists((Category c) => c.Id, where: q => q.Where(c => c.IsActive));
```

- `ignore` is the key of the record being updated. Take it from a record you have authorized, not from the form.
- `Unique` also counts [soft-deleted](models.md#soft-deleting) rows, as a unique index does; `Exists` does not. Other global scopes of the model apply to both.
- `null` passes both rules.
- Two requests at the same time can both pass `Unique`, so keep a unique index on the column.

<a name="localization"></a>

## Localization

FluentValidation's built-in messages follow the current culture: `app.locale` in `config/App.cs` by default, or what [`Lang.SetLocale`](localization.md#changing-the-locale-per-request) chose for the request:

```csharp
public override object Values() => new
{
    name = "DotBlazeApp",
    locale = "id",
};
```

Messages set with `WithMessage` are used as written; translate them with `__`, see [Localization](localization.md#validation-messages).
