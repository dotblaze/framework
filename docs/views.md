# Views

> Use builders outside the admin panel: [Standalone components](components.md) (Actions, Forms, Infolists, Tables, Widgets and Schemas).

- [Introduction](#introduction)
- [Complete Example: Typed View](#complete-example)
- [Creating and Rendering Views](#creating-and-rendering-views)
    - [View Locations](#view-locations)
    - [Passing Data to Views](#passing-data-to-views)
- [Layouts](#layouts)
- [Partials](#partials)
- [View Helpers](#view-helpers)
    - [Generic Calls](#generic-calls)
- [Components](#components)
    - [Slots](#slots)
    - [Enabling Components](#enabling-components)

<a name="introduction"></a>

## Introduction

DotBlaze uses **[Blade templates](blade.md)** (`.blade.html`) throughout applications and packages. Write `{{ expression }}` for encoded output, `@if … @endif` and `@foreach … @endforeach` for control flow, and `@extends`, `@section`, and `@yield` for layouts. Expressions are C#.

Views compile with the application. `DotBlazePage<TModel>` provides route, form, validation, and authorization helpers.

<a name="creating-and-rendering-views"></a>

## Creating and Rendering Views

Return a view from a controller with `View()`:

```csharp
public class HomeController : BaseController
{
    public IActionResult Index() => View(model: Config.Get<string>("app.name"));
}
```

```html
{{-- resources/views/home/Index.blade.html --}}
@model string
@csharp
    ViewData["Title"] = "Home";
@endcsharp
<h1 class="text-3xl font-bold">Welcome to {{ Model }}</h1>
```

Views are compiled with your application. After changing one, rebuild (or use `dotnet watch`).

<a name="view-locations"></a>

### View Locations

Views live in `resources/views`. DotBlaze searches these locations, in order (`{1}` is the controller name without `Controller`, `{0}` the view name):

```
resources/views/{1}/{0}.blade.html       e.g. resources/views/post/Show.blade.html
resources/views/{0}.blade.html           e.g. resources/views/_Field.blade.html
resources/views/layouts/{0}.blade.html   e.g. resources/views/layouts/app.blade.html
```

`View()` without a name uses the action name, so `PostController.Show` renders `resources/views/post/Show.blade.html`. Pass a name to render another view of the same controller: `View("Login")`.

The `_ViewImports.blade.html` file at the root of `resources/views` applies to every view below it and makes the DotBlaze helpers available:

```html
{{-- resources/views/_ViewImports.blade.html --}}
@using DotBlazeApp
@using DotBlaze
@inherits DotBlaze.DotBlazePage<TModel>
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
```

<a name="passing-data-to-views"></a>

### Passing Data to Views

Pass a model to `View(...)` and declare its type with `@model`:

```csharp
public async Task<IActionResult> Show(Post post)
{
    await post.Load(p => p.User);
    return View(post);
}
```

```html
@model Post
<h1>{{ Model.Title }}</h1>
<p>by {{ Model.User?.Name }}</p>
```

For small extra values, use `ViewData`, as the views do for the page title. Blade HTML-encodes `{{ expression }}` output by default.

<a name="layouts"></a>

## Layouts

Choose a layout explicitly in each page:

```html
@extends('layouts.app')
@section('content')
    <h1>{{ Model.Title }}</h1>
@endsection
```

The layout lives at `resources/views/layouts/app.blade.html`. It renders the page's content with `@yield('content')`:

```html
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" />
    <title>{{ ViewData["Title"] }} · {{ Config.Get<string>("app.name") }}</title>
    <link rel="stylesheet" href="~/build/app.css" asp-append-version="true" />
    {{ Live.Scripts() }}
</head>
<body>
    <nav>
        @if (Auth.Check())
            <span>{{ Auth.User<User>()!.Name }}</span>
            <form method="post" action="{{ Route("logout") }}">
                @csrf
                <button type="submit">Log out</button>
            </form>
        @else
            <a href="{{ Route("login") }}">Log in</a>
        @endif
    </nav>
    <main>
        @yield("content")
    </main>
</body>
</html>
```

Use `@section('name') … @endsection` in a page and `@yield('name')` in its layout. The frontend setup is described in [frontend](frontend.md).

<a name="partials"></a>

## Partials

Use [`@include`](blade.md#including-subviews). A partial name without a folder is found in `resources/views`. For example, a `_Field` partial for form fields, with a tuple as its model:

```html
@include('_Field', ("Email", "Email", "email", (string?)null))
```

```html
{{-- resources/views/_Field.blade.html --}}
@model (string Name, string Label, string Type, string? Value)
<label class="block">
    <span class="text-sm font-medium">{{ Model.Label }}</span>
    <input type="{{ Model.Type }}" name="{{ Model.Name }}"
           value="{{ Model.Type == "password" ? "" : Old(Model.Name) ?? Model.Value }}" />
    @if (Error(Model.Name) is string error)
        <span class="text-sm text-red-600">{{ error }}</span>
    @endif
</label>
```

<a name="view-helpers"></a>

## View Helpers

`DotBlazePage<TModel>` adds these members to every view:

| Helper | Description |
|---|---|
| `{{ Route(name, values) }}` | URL of a [named route](routing.md#named-routes). |
| `RouteIs(patterns)` | `true` if the current route's name matches any pattern (`*` is a wildcard), for active menu links: `@class(("active", RouteIs("posts.*")))`. See [inspecting the current route](routing.md#inspecting-the-current-route). |
| `@csrf` | Hidden CSRF token input. Required in every POST form with an `action` attribute; see [CSRF protection](csrf.md). |
| `@method('PUT')` | Hidden `_method` input for [method spoofing](routing.md#form-method-spoofing). |
| `{{ Old(field, fallback) }}` | Flashed input after a failed validation, or the fallback. |
| `{{ Error(field) }}` | First error message for a field, or `null`. |
| `Errors(field)` | All error messages for a field. |
| `HasErrors()` | `true` if any validation error was flashed. |
| `await Can(ability, args)`, `await Cannot(...)` | [Gate](authorization.md#via-blade-templates) check for the current user: `@if (await Can("update", Model)) … @endif`. |

Field names in `Old`, `Error`, and `Errors` ignore case and underscores, so `Error("first_name")` finds an error for `FirstName`. Facades work in views as well, for example `Auth.Check()`, `Auth.User<User>()`, and `Config.Get<string>("app.name")`. Flash values set with `.With(...)` are read with `TempData["key"]` (see [flash data](responses.md#flash-data)).

<a name="generic-calls"></a>

### Generic Calls

Generic C# calls work directly inside Blade echoes:

```html
<title>{{ Config.Get<string>("app.name") }}</title>
<span>{{ Auth.User<User>()!.Name }}</span>
```

Use `@csharp … @endcsharp` for C# statements and local variables.

<a name="components"></a>

## Components

Components are Blade's `<x-...>` tags: reusable pieces of markup with attributes and slots. A component is a view in `resources/views/components`; `<x-alert>` renders `components/alert` (`alert.blade.html`), and `<x-forms.input>` renders `components/forms/input`. For example:

```html
<x-alert type="success" dismissible>{{ status }}</x-alert>
```

The component view's model is a `Component`, with the tag's `Attributes` and the content between the tags, its `Slot`. For example:

```html
@model Component
@csharp
    var colors = Model.Attributes.Get("type", "success") == "error" ? "bg-red-100 text-red-800" : "bg-green-100 text-green-800";
@endcsharp
<div attributes="{{ Model.Attributes.Except("type", "dismissible").Merge(new { @class = $"rounded p-3 {colors}", role = "alert" }) }}">
    <span>{{ Model.Slot }}</span>
    @if (Model.Attributes.Has("dismissible"))  <button type="button" aria-label="Close">&times;</button> @endif
</div>
```

`attributes="{{ expression }}"` writes the component's attributes on that element, like Blade's `{{ $attributes }}`. `Merge` adds defaults for attributes the tag did not give and combines `class` (`<x-alert class="mt-4">` keeps both). `Get(name, fallback)`, `Has`, `Only`, and `Except` pick attributes. Attribute values are strings; use Blade echoes for dynamic values (`<x-alert type="{{ level }}">`). An attribute without a value (`dismissible`) is present with a `null` value.

<a name="slots"></a>

### Slots

Besides the default slot, a component can take named slots:

```html
<x-card class="border-red-200">
    <x-slot:title>Delete account</x-slot:title>
    <p>Deleting your account also deletes your posts.</p>
</x-card>
```

```html
@model Component
<section attributes="{{ Model.Attributes.Merge(new { @class = "rounded border bg-white p-6" }) }}">
    @if (Model.HasSlot("title"))  <h2 class="text-lg font-semibold">{{ Model["title"] }}</h2> @endif
    {{ Model.Slot }}
</section>
```

`<x-slot name="title">` works too. `Model.SlotIsEmpty` tells whether the default slot has content.

<a name="enabling-components"></a>

### Enabling Components

Components are a tag helper; the application template enables it in `resources/views/_ViewImports.blade.html`:

```html
@addTagHelper *, DotBlaze
```

It also renders [live component tags](live.md#rendering-components) (`<live:counter />`). For conditional attributes use `<button disabled="{{ disabled }}">` or `<button @disabled(disabled)>`: `false` and `null` omit the attribute, while `true` emits it. Void elements must be self-closing (`<input ... />`).

For components with C# logic of their own, ASP.NET Core's view components (`<vc:name>`) and tag helpers are available as usual.

<a name="complete-example"></a>

## Complete Example: Typed View

In the [Blog template](examples.md#sample-conventions), add:

```csharp
// app/Http/Controllers/GuideController.cs
using DotBlaze;
using Microsoft.AspNetCore.Mvc;

namespace Blog.Controllers;

public class GuideController : BaseController
{
    public IActionResult Show() =>
        View(model: new[] { "Install the template", "Run migrations", "Build a feature" });
}
```

Add `Route.Get<Blog.Controllers.GuideController>("/guide", c => c.Show);` inside `Web.Map()`. Create:

```html
<!-- resources/views/guide/Show.blade.html -->
@model string[]
@extends('layouts.app')
@section('title', "Application guide")
@section('content')
    <h1>Application guide</h1>
    <ol>
        @foreach (var step in Model)
            <li>{{ step }}</li>
        @endforeach
    </ol>
@endsection
```

Run `dotnet build` and `dotblaze serve`; `/guide` shows the three steps inside the generated layout. The filename, controller name, action, and model type must agree. `_ViewImports.blade.html` supplies shared imports; each page chooses its layout with `@extends`. The [blog views](examples.md#blade-views) extend this to forms, validation, authorization, and flash messages.

