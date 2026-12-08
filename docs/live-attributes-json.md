# JSON and Component State

**There is no `[Json]` Live attribute and no JSON-only action response mode.** Component state already travels as JSON in a signed snapshot. Blade separately supports `@json(...)` for emitting serialized data in a view.

- [Serializable State](#serializable-state)
- [Blade JSON Output](#blade-json-output)
- [Action Responses and Limits](#action-responses-and-limits)
- [Related Documentation](#related-documentation)

<a name="serializable-state"></a>
## Serializable State

```csharp
public sealed class SearchOptions
{
    public string Term { get; set; } = "";
    public bool PublishedOnly { get; set; } = true;
}

public class SearchBox : LiveComponent
{
    public SearchOptions Options { get; set; } = new();
}
```

```html
@model SearchBox
<div>
    <input live:model="Options.Term" />
    <label><input type="checkbox" live:model="Options.PublishedOnly" /> Published only</label>
    <button type="button" live:click="$refresh">Apply</button>
</div>
```

Public getter/setter properties are serialized automatically. Nested DTOs must be initialized; writable paths need public getters and setters. Models are a special case: the transport stores model identity and fetches the model again, rather than keeping a full model object in the browser.

<a name="blade-json-output"></a>
## Blade JSON Output

In a Blade page or component view:

```html
<script type="application/json" id="search-options">@json(Model.Options)</script>
```

A page script can read it without executing it:

```javascript
const options = JSON.parse(document.getElementById("search-options").textContent);
```

`@json` uses `System.Text.Json` serialization with its default escaping. It does not add reactivity, action routing, or snapshot signing. Use unique element IDs when multiple components are rendered. Re-read data after relevant updates; scripts inside component HTML do not rerun on morphs.

<a name="action-responses-and-limits"></a>
## Action Responses and Limits

An action's returned object is not exposed as a custom JSON response or promise value. Update a component property, dispatch an event payload, or build a normal HTTP API endpoint when the client needs a separate JSON contract. `SkipRender()` suppresses HTML, not the snapshot/effect response envelope.

Snapshots are readable, even when a property is `[Locked]`. Do not place secrets or entire sensitive records in public state. Keep DTOs small, JSON-serializable, and validated; avoid service objects, streams, and circular object graphs.

<a name="related-documentation"></a>
## Related Documentation

[Properties](live.md#properties) · [Data binding](live.md#data-binding) · [How requests work](live.md#how-it-works) · [Blade templates](blade.md)
