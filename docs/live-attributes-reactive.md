# Reactive Properties

`[Reactive]` is a supported property attribute for one-way parent-to-child updates. Ordinary child parameters initialize state once; reactive parameters also accept subsequent values passed when the parent renders again.

- [Declare a Reactive Input](#declare-a-reactive-input)
- [Update Flow](#update-flow)
- [Limits](#limits)
- [Related Documentation](#related-documentation)

<a name="declare-a-reactive-input"></a>
## Declare a Reactive Input

```csharp
public class SearchSummary : LiveComponent
{
    [Reactive] public string Search { get; set; } = "";
}
```

```html
<!-- resources/views/live/search-summary.blade.html -->
@model SearchSummary
<p>Searching for: {{ Model.Search }}</p>
```

The parent component has a writable `Search` property and passes it explicitly:

```html
<section>
    <input type="search" live:model.live="Search" />
    {{ await Live.Render<SearchSummary>(new { Search = Model.Search }, key: "summary") }}
</section>
```

Use `@(await Live.Render<...>(...))` for the equivalent expression in a Razor `.cshtml` view.

<a name="update-flow"></a>
## Update Flow

The parent keeps the existing child's identity and renders a child placeholder containing signed changed-property information. The browser preserves the child's DOM, compares incoming values, and queues a child update when needed. The server verifies that the signed parent update belongs to this child before applying it through the normal property-update hooks.

Only reactive values explicitly passed by the parent participate. A parent's local, deferred input change does not immediately rerender the child: the parent must commit first. A stable key identifies the same child across renders.

<a name="limits"></a>
## Limits

Direct browser writes to a reactive property are refused, including through `live:model`. Use a separate child-owned editable property or `[Modelable]` for two-way binding. A reactive property cannot be URL-bound or modelable.

Reactive is not a C# immutable type: application code can still assign the property. It is also not a shared object graph, a synchronous cross-component transaction, or a general dependency tracker. Pass compact serializable values; large collections increase transport costs. Changing the child's key deliberately creates a new component rather than preserving its previous state.

Snapshot integrity and parent tokens do not replace authorization. A parent value may originate from user input; authorize any server data access that uses it.

<a name="related-documentation"></a>
## Related Documentation

[Reactive properties](live.md#reactive-properties) · [Nesting](live.md#nesting-components) · [Keys](live.md#keys) · [Modelable guide](live-attributes-modelable.md)
