# Nesting Components

Each nested component has its own signed state and update lifecycle. Stable keys preserve the right instance across parent renders.

- [Render children](#render-children)
- [Reactive and modelable properties](#reactive-and-modelable-properties)
- [Keys in lists](#keys-in-lists)

<a name="render-children"></a>

## Render children

A component's view can render other components. When the parent re-renders, children that are already on the page keep their state: the server sends a placeholder for them, and the browser leaves them alone. Children are matched by `key`, by default their position; give a key when the list can change order:

```html
@for (var i = 1; i <= Model.Counters; i++)
    {{ await Live.Render<Counter>(new { Step = i }, key: "counter-" + i) }}
@endfor
```

Ordinary parameters reach a child only when it is first rendered. Use a reactive property or dispatch an event for later parent changes.

<a name="reactive-and-modelable-properties"></a>

## Reactive and modelable properties

Mark child properties with `[Reactive]` to accept subsequent parent values:

```csharp
public class Results : LiveComponent
{
    [Reactive] public string Search { get; set; } = "";
}
```

```html
{{ await Live.Render<Results>(new { Search = Model.Search }, key: "results") }}
```

After the parent renders, a changed value triggers a child update. Parent-to-child updates are signed for that child; direct browser writes to `[Reactive]` properties are refused.

For a two-way input component, mark exactly one writable child property with `[Modelable]`:

```csharp
public class Picker : LiveComponent
{
    [Modelable] public string Value { get; set; } = "";
}
```

```html
<!-- Parent view: Selected is a writable parent property. -->
<live:picker key="picker" live:model="Selected" />
<!-- Equivalent C# rendering: -->
{{ await Live.Render<Picker>(key: "picker", model: "Selected") }}
<!-- Inside Picker's view: -->
<input live:model.live="Value" />
```

Parent changes update the child, and accepted child changes update and commit the parent. This uses normal component requests, validation, and hooks. A modelable property cannot also be locked or reactive.

<a name="keys-in-lists"></a>

## Keys in lists

Give repeated HTML elements stable, unique `live:key` values so reordering preserves the correct DOM node and widget state:

```html
@foreach (var item in Model.Items)
    <div live:key="item-{{ item.Id }}">{{ item.Name }}</div>
@endforeach
```

Keys should identify records, not their current indexes, and be unique within their owning component. Child component roots are matched by `live:id`; other elements use `live:key`, falling back to the HTML `id`. Continue passing `key` to `Live.Render` or `<live:...>` for nested components.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp child counters retain state after a parent update. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/nesting-dark.png">
  <img src="images/live/nesting.png" width="720" alt="SampleApp child counters retain state after a parent update">
</picture>
