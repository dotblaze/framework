# Live Properties

- [State and serialization](#state)
- [Bind a working component](#example)
- [Binding timing and nested paths](#binding)
- [Protecting state](#security)
- [Related documentation](#related)

<a name="state"></a>

## State and Serialization

Properties with public getters **and public setters** become component state. DotBlaze serializes them into the page's signed JSON snapshot and restores them on the next update. State must be JSON-serializable. Get-only properties and properties with private setters are not snapshot state.

A signature provides integrity, not confidentiality. Do not put secrets, tokens, or server-only authorization decisions in public writable properties. A new component instance is created for each request; private fields do not persist automatically.

<a name="example"></a>

## Bind a Working Component

In a Blog-template application with `{{ Live.Scripts() }}` in the layout and the DotBlaze tag helper enabled, create:

```csharp
// app/Live/GreetingEditor.cs
using DotBlaze;

namespace Blog.LiveComponents;

public class GreetingEditor : LiveComponent
{
    public string Name { get; set; } = "Reader";
    public bool Friendly { get; set; } = true;
    public List<string> Topics { get; set; } = [];
    public string Greeting => Friendly ? $"Hello, {Name}!" : Name;
}
```

```html
<!-- resources/views/live/greeting-editor.blade.html -->
@model Blog.LiveComponents.GreetingEditor
<section>
    <label>Name <input live:model="Name" /></label>
    <label><input type="checkbox" live:model="Friendly" /> Friendly greeting</label>
    <label><input type="checkbox" value="news" live:model="Topics" /> News</label>
    <label><input type="checkbox" value="guides" live:model="Topics" /> Guides</label>
    <button type="button" live:click="$refresh">Preview</button>
    <p role="status">{{ Model.Greeting }}</p>
</section>
```

Render `<live:greeting-editor />` in a page's content section. Typing and checking boxes only changes local state until Preview sends it. `Greeting` is evaluated on the server when the view renders; it is not available as a serialized property to `live:text` or Alpine's `$live`.

<a name="binding"></a>

## Binding Timing and Nested Paths

| Syntax | When it sends an update |
|---|---|
| `live:model="Name"` | With the next action/commit |
| `live:model.live="Name"` | While typing, with a default 150 ms debounce |
| `live:model.live.debounce.300ms="Name"` | While typing, after a 300 ms pause |
| `live:model.blur="Name"` | On focus leaving the field |
| `live:model.change="Name"` | On change |

Inputs are converted to the C# property's type. Invalid numeric input produces a property validation error rather than a failed request. Boolean checkboxes use `true`/`false`; multiple checkboxes bound to a list or array use their `value` attributes. Multi-select controls also support list values.

Nested paths work with initialized DTOs, existing list/array indexes, and string-keyed dictionaries:

```csharp
public sealed class DraftData
{
    public string Title { get; set; } = "";
}

public DraftData Draft { get; set; } = new();
```

```html
<input live:model="Draft.Title" />
```

Add the DTO/property inside your component and the input inside its root. Intermediate objects cannot be null; DTO members need public getters and setters. A path such as `Items.0.Name` cannot append an item: the index must already exist. The general update hook receives the full path; property-specific hooks are named after the root, such as `UpdatedDraft`.

<a name="security"></a>

## Protecting State

```csharp
[Locked] public long PostId { get; set; }
```

Client writes to locked state are refused with `403`, including protected nested values inside a replacement object. Model references (and supported model collections) are automatically locked and serialized by key; they are fetched again on later requests. Locking an identity does not authorize access to its record. Recheck the user's permission in actions and when querying protected data.

Use a private setter for render-only query results and fill them in `Rendering()`. Use `Computed(() => ...)` for request-local memoization, not a made-up `[Computed]` attribute. `[Url]`, `[Reactive]`, and `[Modelable]` add specific synchronization behavior; they do not make ordinary public state trusted.

<a name="related"></a>

## Related Documentation

- [Properties and model restoration](live.md#properties)
- [Nested data binding](live.md#data-binding)
- [Computed values](live.md#computed-values)
- [Reactive children](live.md#reactive-properties)

## SampleApp screenshot

SampleApp search with no matching records. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/empty-search-dark.png">
  <img src="images/live/empty-search.png" width="720" alt="SampleApp search with no matching records">
</picture>
