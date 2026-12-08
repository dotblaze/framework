# Validation

Validate on the server before saving. Browser constraints improve feedback but are not a trust boundary.

- [Usage](#usage)
- [Inline rules](#inline-rules)
- [Real-time validation](#real-time-validation)

<a name="usage"></a>

## Usage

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

Pass the rules to `Validate` when they belong to one action, so you need no `Rules` override:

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

    public async Task Publish()
    {
        await Validate(r => r.Field(x => x.Body).MinimumLength(100));
        ...
    }
}
```

The inline rules replace `Rules` for that call; they are not added to it. Otherwise `Validate(rules)` behaves like `Validate()`: it clears the error bag, and on failure it shows the errors and stops the action.

<a name="real-time-validation"></a>

## Real-time validation

Validate one field when it changes with an `Updated{Property}` hook and `ValidateOnly`:

```csharp
public Task UpdatedTitle() => ValidateOnly(nameof(Title));

// Or with inline rules; only the Title rules among them are checked.
public Task UpdatedBody() => ValidateOnly(nameof(Body), r => r.Field(x => x.Body).NotEmpty());
```

`ValidateOnly` replaces the errors of that property and keeps the other fields' errors.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp PostForm showing server validation errors. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/validation-dark.png">
  <img src="images/live/validation.png" width="720" alt="SampleApp PostForm showing server validation errors">
</picture>
