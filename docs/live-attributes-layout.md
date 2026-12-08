# Component Layouts

**DotBlaze has no `[Layout]` attribute for Live components.** Put the component inside an ordinary page view, and let that page select its Blade or Razor layout. A component's `View` override selects its fragment, not a full-page layout.

- [Wrap a Component in a Page](#wrap-a-component-in-a-page)
- [Select a Component View](#select-a-component-view)
- [Behavior and Limits](#behavior-and-limits)
- [Related Documentation](#related-documentation)

<a name="wrap-a-component-in-a-page"></a>
## Wrap a Component in a Page

A Blade layout can provide the document shell:

```html
<!-- resources/views/layouts/app.blade.html -->
<!doctype html>
<html lang="en">
<head>
    <title>@yield('title', 'My App')</title>
    {{ Live.Scripts() }}
</head>
<body>
    <main>@yield('content')</main>
</body>
</html>
```

An ordinary page extends it and renders your component:

```html
<!-- resources/views/counter.blade.html -->
@extends('layouts.app')
@section('title', 'Counter')
@section('content')
    <live:counter />
@endsection
```

Serve this page through your normal route/controller view response. Enable the DotBlaze tag helpers in `_ViewImports.cshtml`, or use `{{ await Live.Render<Counter>() }}` instead of the tag.

<a name="select-a-component-view"></a>
## Select a Component View

```csharp
public class Counter : LiveComponent
{
    public override string View => "live/shared-counter";
    public int Count { get; set; }
    public void Increment() => Count++;
}
```

```html
<!-- resources/views/live/shared-counter.blade.html -->
@model Counter
<section>
    <p>{{ Model.Count }}</p>
    <button type="button" live:click="Increment">Add one</button>
</section>
```

<a name="behavior-and-limits"></a>
## Behavior and Limits

Only the component fragment is sent on component updates. Keep one root element and do not render another document shell from the component view. Blade views without `@extends` have no layout, even when `_ViewStart` sets one; Razor fragment views should likewise avoid inheriting a page layout.

Changing a component's fragment does not update the surrounding page's title or layout. Full-page navigation fetches a new document and updates its head/body. There is no Live-specific full-page route/layout attribute contract to configure.

<a name="related-documentation"></a>
## Related Documentation

[Creating components](live.md#creating-components) · [Rendering components](live.md#rendering-components) · [Navigation](live.md#navigation) · [Blade layouts](blade.md#layouts-using-template-inheritance)
