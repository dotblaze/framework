---
name: live-development
description: Build and change Live components, DotBlaze's version of Livewire. Use it for classes that extend LiveComponent, live:* attributes in Blade views, and interactive pages without their own JavaScript.
---

# Live components

Create one with `dotblaze make:live <Name>`: a class in `app/Live` and a view in `resources/views/live`.

```csharp
public class Counter : LiveComponent
{
    public int Count { get; set; }
    public void Increment() => Count++;
}
```

```html
@model Blog.LiveComponents.Counter
<section>
    <p>Count: {{ Model.Count }}</p>
    <button type="button" live:click="Increment">Add one</button>
</section>
```

Show it with `<live:counter />`. The layout must have `{{ Live.Scripts() }}`.

## Rules

- A view has exactly one root element.
- The browser can change every public property and call every public method. Put `[Locked]` on ids, and authorize in each action, not only when the component is shown.
- Keep public properties small: they travel with each request. Keep the id of a record and load the record in a computed property.
- Give the elements of a loop a `live:key`.
- Use `live:model.live` only when each change must reach the server.

## Test

```csharp
var counter = await app.Client().Live("/", "counter");
await counter.Call("Increment");
counter.AssertSet("Count", 1);
```

Look up everything else with `search-docs`, for example `["live validation", "live file uploads", "live events"]`.
