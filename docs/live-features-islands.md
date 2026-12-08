# Islands

**Named partial-render islands and `@island` are not implemented in DotBlaze.** Nested Live components provide independent component updates, not named regions inside a single component.

- [Use independent child components](#use-independent-child-components)
- [Share state deliberately](#share-state-deliberately)
- [Limits](#limits)

<a name="use-independent-child-components"></a>

## Use independent child components

A component's view can render other components. When the parent re-renders, children that are already on the page keep their state: the server sends a placeholder for them, and the browser leaves them alone. Children are matched by `key`, by default their position; give a key when the list can change order:

```html
@for (var i = 1; i <= Model.Counters; i++)
{
    @(await Live.Render<Counter>(new { Step = i }, key: "counter-" + i))
}
```

Ordinary parameters reach a child only when it is first rendered. Use a reactive property or dispatch an event for later parent changes.

<a name="share-state-deliberately"></a>

## Share state deliberately

Mark child properties with `[Reactive]` to accept subsequent parent values:

```csharp
public class Results : LiveComponent
{
    [Reactive] public string Search { get; set; } = "";
}
```

```html
@(await Live.Render<Results>(new { Search = Model.Search }, key: "results"))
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
@(await Live.Render<Picker>(key: "picker", model: "Selected"))
<!-- Inside Picker's view: -->
<input live:model.live="Value" />
```

Parent changes update the child, and accepted child changes update and commit the parent. This uses normal component requests, validation, and hooks. A modelable property cannot also be locked or reactive.

<a name="limits"></a>

## Limits

An action normally renders its owning component root. Splitting a region into a child gives it separate state and lifecycle. It does not add an island API to the parent or make parent parameters reactive by default. Use `SkipRender()` only when the action should send no HTML; it cannot select one region to render.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp child counters retain state after a parent update. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/nesting-dark.png">
  <img src="images/live/nesting.png" width="720" alt="SampleApp child counters retain state after a parent update">
</picture>
