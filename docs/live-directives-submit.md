# live:submit

Handle a form submission with server-side validation without a full page reload. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Complete form binding](#complete-form-binding)
- [Without JavaScript](#without-javascript)

<a name="usage-and-behavior"></a>

## Usage and behavior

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

<a name="complete-form-binding"></a>

## Complete form binding

```html
@model PostForm
<form live:submit="Save">
    <label for="title">Title</label>
    <input id="title" name="Title" live:model="Title" />
    <label for="body">Body</label>
    <textarea id="body" name="Body" live:model="Body"></textarea>
    @if (Model.Error("Title") is string error)  <p role="alert">{{ error }}</p> @endif
    <button type="submit">Save</button>
    <span live:loading live:target="Save">Saving…</span>
</form>
```

`live:submit` always prevents normal submission and disables the submitting form’s buttons until the response. `Save` must call `Validate()` before persistence and authorize access. The C# snippet above omits persistence deliberately; add your application operation after successful validation.

<a name="without-javascript"></a>

## Without JavaScript

A live form can also be an ordinary form: give the inputs `name` attributes, an `action`, and `@csrf`. With JavaScript, `live:submit` takes over; without it, the browser posts to your controller. The sample's `post-form.blade.html` does this, showing `Model.Error(...) ?? Error(...)` so both the component's errors and [flashed validation errors](validation.md) appear.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp PostForm with server-bound fields. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/form-dark.png">
  <img src="images/live/form.png" width="720" alt="SampleApp PostForm with server-bound fields">
</picture>
