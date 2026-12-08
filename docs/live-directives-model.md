# live:model

Bind native form controls to writable component properties. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)

<a name="usage-and-behavior"></a>

## Usage and behavior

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

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp PostForm with server-bound fields. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/form-dark.png">
  <img src="images/live/form.png" width="720" alt="SampleApp PostForm with server-bound fields">
</picture>
