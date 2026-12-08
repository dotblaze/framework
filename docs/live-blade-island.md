# @island

**DotBlaze does not implement an `@island` Blade directive.** Do not add Livewire island syntax to a DotBlaze template.

- [Supported alternative](#supported-alternative)
- [How it differs](#how-it-differs)
- [Example page](#example-page)

<a name="supported-alternative"></a>

## Supported alternative

A component's view can render other components. When the parent re-renders, children that are already on the page keep their state: the server sends a placeholder for them, and the browser leaves them alone. Children are matched by `key`, by default their position; give a key when the list can change order:

```html
@for (var i = 1; i <= Model.Counters; i++)
{
    @(await Live.Render<Counter>(new { Step = i }, key: "counter-" + i))
}
```

Ordinary parameters reach a child only when it is first rendered. Use a reactive property or dispatch an event for later parent changes.

<a name="how-it-differs"></a>

## How it differs

A nested component owns independent state and actions. Its parent update normally retains that child instance. It is not a named partial render within one parent component, and parent parameters do not automatically become reactive. Use `[Reactive]` for parent-owned updates, or a listener event to refresh a child.

<a name="example-page"></a>

## Example page

```html
@extends('layouts.app')
@section('content')
    <live:counter key="first-counter" />
    <live:counter key="second-counter" />
@endsection
```

With the Counter component from the getting-started example, each button updates only its own component. Stable keys identify instances; do not use a new random key on every render.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp child counters retain state after a parent update. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/nesting-dark.png">
  <img src="images/live/nesting.png" width="720" alt="SampleApp child counters retain state after a parent update">
</picture>
