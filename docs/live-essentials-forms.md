# Forms

Build forms with writable component properties, server validation, and a submit action. Include `Live.Scripts()` once in the page layout.

- [Bind form state](#bind-form-state)
- [Validate and submit](#validate-and-submit)
- [Inline rules](#inline-rules)
- [Validate on blur](#validate-on-blur)
- [Progressive enhancement](#progressive-enhancement)

<a name="bind-form-state"></a>

## Bind form state

`live:model` binds an input to a property. The input's value is set from the state after every render.

```html
<input type="text" live:model="Title" />                      <!-- sent with the next action -->
<input type="search" live:model.live="Search" />              <!-- sent while typing (150 ms debounce) -->
<input type="search" live:model.live.debounce.300ms="Search" />
<input type="text" live:model.blur="Title" />                 <!-- sent when the field loses focus -->
<select live:model.change="Sort">...</select>                 <!-- sent on change -->
<input type="checkbox" live:model="Published" />              <!-- bool -->
```

Like Livewire 3, plain `live:model` is deferred: the value is kept in the browser and sent with the next action, so typing costs no requests. Numbers typed into inputs arrive as strings and are converted to the property type; a value that cannot be converted adds a validation error to that property instead of failing the request.

Property paths can address initialized DTOs, lists/arrays, and dictionaries with string keys:

```html
<input live:model="Form.Title" />
<input live:model="Items.0.Name" />
<input live:model="Preferences.Theme" />
```

DTO properties need public getters and setters. List indexes must exist; intermediate objects cannot be null. Nested `[Locked]` properties and model references remain protected, including when an entire containing object is replaced. The general `Updating`/`Updated` hooks receive the full path; the property's `UpdatingForm`/`UpdatedForm` hooks receive the updated root value if they take a parameter.

Several checkboxes can bind to a list or array; their `value` attributes become the selected values. A checkbox bound to a boolean continues to use `true`/`false`:

```csharp
public List<string> Roles { get; set; } = [];
```

```html
<input type="checkbox" value="editor" live:model="Roles" /> Editor
<input type="checkbox" value="author" live:model="Roles" /> Author
```

<a name="validate-and-submit"></a>

## Validate and submit

Derive from `LiveComponent<TSelf>` to get FluentValidation rules, written like a [form request](validation.md#creating-form-requests):

```csharp
public class PostForm : LiveComponent<PostForm>
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";

    public override void Rules(RuleSet<PostForm> r)
    {
        r.Field(x => x.Title).NotEmpty().MaximumLength(255);
        r.Field(x => x.Body).NotEmpty();
    }

    public async Task Save()
    {
        await Validate();   // invalid → errors are shown and Save stops here
        ...
    }
}
```

`Validate()` stops the action with the errors when the data is invalid; the component is rendered with them. In the view:

```html
<input type="text" live:model.blur="Title" />
@if (Model.Error("Title") is string error)  <span class="text-red-600">{{ error }}</span> @endif
```

`Error(field)`, `HasError(field)`, `HasErrors()`, `Errors`, `AddError(field, message)`, and `ResetErrors(fields...)` manage the error bag, which is kept between requests.

<a name="inline-rules"></a>

## Inline rules

Instead of overriding `Rules`, pass the rules to `Validate` in the action that needs them:

```csharp
public class PostForm : LiveComponent<PostForm>
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";

    public async Task Save()
    {
        await Validate(r =>
        {
            r.Field(x => x.Title).NotEmpty().MaximumLength(255);
            r.Field(x => x.Body).NotEmpty();
        });
        ...
    }
}
```

Inline rules replace `Rules` for that call, so different actions can check different rules. Errors are handled the same way as with `Validate()`.

<a name="validate-on-blur"></a>

## Validate on blur

Validate one field when it changes with an `Updated{Property}` hook and `ValidateOnly`:

```csharp
public Task UpdatedTitle() => ValidateOnly(nameof(Title));

// With inline rules instead of Rules:
public Task UpdatedBody() => ValidateOnly(nameof(Body), r => r.Field(x => x.Body).NotEmpty());
```

<a name="progressive-enhancement"></a>

## Progressive enhancement

A live form can also be an ordinary form: give the inputs `name` attributes, an `action`, and `@csrf`. With JavaScript, `live:submit` takes over; without it, the browser posts to your controller. The sample's `post-form.blade.html` does this, showing `Model.Error(...) ?? Error(...)` so both the component's errors and [flashed validation errors](validation.md) appear.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp PostForm with server-bound fields. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/form-dark.png">
  <img src="images/live/form.png" width="720" alt="SampleApp PostForm with server-bound fields">
</picture>
