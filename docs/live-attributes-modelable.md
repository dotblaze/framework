# Modelable Properties

`[Modelable]` marks the single child property that participates in a parent's `live:model` binding. Use it to build a reusable input component while keeping parent and child as separate Live components.

- [Build a Child Input](#build-a-child-input)
- [Bind It in the Parent](#bind-it-in-the-parent)
- [Synchronization and Limits](#synchronization-and-limits)
- [Related Documentation](#related-documentation)

<a name="build-a-child-input"></a>
## Build a Child Input

```csharp
public class SearchInput : LiveComponent
{
    [Modelable] public string Value { get; set; } = "";
}
```

```html
<!-- resources/views/live/search-input.blade.html -->
@model SearchInput
<div>
    <label>Search <input type="search" live:model.live="Value" /></label>
</div>
```

The input's `.live` modifier sends edits while typing. Without it, child edits wait for the child's next request.

<a name="bind-it-in-the-parent"></a>
## Bind It in the Parent

The parent has an ordinary writable property:

```csharp
public class SearchPage : LiveComponent
{
    public string Search { get; set; } = "";
}
```

```html
@model SearchPage
<section>
    <live:search-input key="search-input" live:model="Search" />
    <p>Current search: {{ Model.Search }}</p>
</section>
```

The equivalent Blade helper call is:

```html
{{ await Live.Render<SearchInput>(key: "search-input", model: "Search") }}
```

This rendering must happen inside a Live parent. The binding reads the parent property to initialize the child's modelable property; it is not a string-valued initial parameter.

<a name="synchronization-and-limits"></a>
## Synchronization and Limits

- Exactly one public writable property per component may be modelable. More than one fails component metadata validation.
- It cannot also be locked, model-locked, or reactive.
- Parent changes are sent to the child through signed parent updates. Accepted child changes update the parent's local value and trigger a parent commit.
- These are ordinary component requests, including validation and update hooks, not a shared in-memory object or atomic transaction.
- Use compatible JSON-serializable types and validate the value where it is used. The parent path must be writable and any intermediate objects initialized.
- There is no documented multiple-model binding API or automatic forwarding of input modifiers from the component tag. Configure timing on the actual input inside the child.

For one-way parent input, prefer `[Reactive]`; for independent notifications, use events.

<a name="related-documentation"></a>
## Related Documentation

[Reactive and modelable properties](live.md#reactive-properties) · [Data binding](live.md#data-binding) · [Nesting](live.md#nesting-components) · [Reactive guide](live-attributes-reactive.md)
