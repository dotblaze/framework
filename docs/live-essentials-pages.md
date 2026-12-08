# Pages with Live Components

- [Page components in DotBlaze](#overview)
- [Build a routed page](#example)
- [Layouts and navigation](#layouts)
- [Authorization on updates](#authorization)
- [Related documentation](#related)

<a name="overview"></a>

## Page Components in DotBlaze

DotBlaze's documented application pattern is a normal route and controller that render a page view containing Live components. A component can fill the page's content area, but there is no Live-specific full-page route API, `[Layout]`, or `[Title]` attribute in the current implementation. Do not translate Livewire's full-page registration syntax directly into C#.

Keep the layout, document title, and route in the ordinary MVC/Blade layer. Keep interactive state and actions in the Live component. The [SampleApp home controller](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Http/Controllers/HomeController.cs) and [home page](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/resources/views/home/Index.blade.html) demonstrate this separation.

<a name="example"></a>

## Build a Routed Page

In a Blog-template application, create a small component:

```csharp
// app/Live/ClickCount.cs
using DotBlaze;

namespace Blog.LiveComponents;

public class ClickCount : LiveComponent
{
    public int Count { get; set; }
    public void Increment() => Count = checked(Count + 1);
}
```

```html
<!-- resources/views/live/click-count.blade.html -->
@model Blog.LiveComponents.ClickCount
<section>
    <p role="status">{{ Model.Count }} clicks</p>
    <button type="button" live:click="Increment">Add a click</button>
</section>
```

Add a controller using the application's existing `BaseController`:

```csharp
// app/Http/Controllers/CounterPageController.cs
using Microsoft.AspNetCore.Mvc;

namespace Blog.Controllers;

public class CounterPageController : BaseController
{
    public IActionResult Index() => View("counter-page");
}
```

Inside the existing route registration method, with `using Blog.Controllers;`:

```csharp
Route.Get<CounterPageController>("/counter", c => c.Index).Name("counter");
```

```html
<!-- resources/views/counter-page.blade.html -->
@extends('layouts.app')
@section('title', 'Counter')
@section('content')
    <h1>Counter</h1>
    <live:click-count />
@endsection
```

The template layout provides the title slot, content slot, and `{{ Live.Scripts() }}` in its head; `_ViewImports.blade.html` enables DotBlaze tag helpers. Visiting `/counter` performs the normal page request. The button then sends Live updates without rerunning the controller action.

<a name="layouts"></a>

## Layouts and Navigation

Pass initial component parameters in the page view with a component tag or `Live.Render<T>(new { ... })`. These values are assigned before `Mount()`. They are not automatically refreshed from controller data on later component requests. Use `Rendering()` for a fresh authorized query each render, or an explicit action for reloading.

Add `<a href="/counter" live:navigate>Counter</a>` to an existing navigation area to opt into same-origin page navigation. Both source and destination pages need the runtime. Page navigation replaces the page and destroys old components; it is different from a component action that only morphs one root.

Keep page-specific connection setup in the page or layout, not a component's rendered `<script>`: scripts inserted by a component update or lazy load are not a reliable initialization mechanism.

<a name="authorization"></a>

## Authorization on Updates

A protected page route can use the normal middleware chain:

```csharp
Route.Get<CounterPageController>("/counter", c => c.Index)
    .Name("counter")
    .Middleware("auth", "verified");
```

Use this registration instead of the public registration above. Live stores the page's persistent checks in its signed snapshot and replays them on updates to `/_live/update`. That protects access to the page, not arbitrary record arguments supplied to an action. Reauthorize mutations inside each action and never rely on a hidden button as an access control.

<a name="related"></a>

## Related Documentation

- [Creating and rendering components](live.md#creating-components)
- [Persistent middleware](live.md#persistent-middleware)
- [Page navigation](live.md#navigation)
- [Views](views.md) and [routing](routing.md)
