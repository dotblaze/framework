# Live Components

- [What a component owns](#overview)
- [Create a working counter](#counter)
- [Render and configure instances](#rendering)
- [Names and boundaries](#boundaries)
- [Choose a view with `Render()`](#render)
- [Single file components](#single-file)
- [Related documentation](#related)

<a name="overview"></a>

## What a Component Owns

A Live component combines a C# class with a Blade view. Public writable properties hold state; public methods handle browser actions. Updates travel over HTTP and patch the component's DOM rather than reloading the page. Each component has its own signed snapshot. The signature prevents tampering with the snapshot; it does not make public state secret or make user-submitted changes trustworthy.

Live is included in `DotBlaze`. In the application's layout, include `{{ Live.Scripts() }}`, once inside `<head>`. This loads the runtime, Alpine, and the CSRF metadata. The application template already does this. Do not load a second Alpine copy.

<a name="counter"></a>

## Create a Working Counter

In the [Blog template](examples.md#sample-conventions), run:

```shell
dotblaze make:live Counter
```

The generator creates `app/Live/Counter.cs` and `resources/views/live/counter.blade.html`, and imports the component namespace for views. Replace their contents with:

```csharp
using DotBlaze;

namespace Blog.LiveComponents;

public class Counter : LiveComponent
{
    public int Count { get; set; }
    [Locked] public int Step { get; set; } = 1;

    public void Increment() => Count = checked(Count + Step);
    public void Reset() => Count = 0;
}
```

```html
@model Blog.LiveComponents.Counter
<section>
    <p role="status">Count: {{ Model.Count }}</p>
    <button type="button" live:click="Increment">Add {{ Model.Step }}</button>
    <button type="button" live:click="Reset">Reset</button>
    <span live:loading>Updating…</span>
</section>
```

Add `<live:counter />` inside the home page's content section. Build and serve the application. Clicking Add updates only this component; Reset returns the count to zero. The component view must have exactly one root element: the runtime adds its identity and snapshot attributes there.

<a name="rendering"></a>

## Render and Configure Instances

The template's `_ViewImports.blade.html` enables component tags with `@addTagHelper *, DotBlaze`.

```html
<live:counter step="2" key="first" />
<live:counter step="5" key="second" />
```

Tag attributes are strings converted to property types. A hyphenated attribute such as `step-size` maps to `StepSize`. `key`, `lazy`, and `live:model` are rendering options rather than ordinary property parameters. Values are assigned before `Mount()`.

Use the facade for object parameters or dynamic selection. In a Blade view:

```html
{{ await Live.Render<Blog.LiveComponents.Counter>(new { Count = 10, Step = 2 }, key: "counter") }}
{{ await Live.Render("counter", new { Step = 3 }) }}
```

In Blade, the equivalent generic expression is `{{ await Live.Render<Blog.LiveComponents.Counter>() }}`. Do not create both a Blade and a Blade view for the same example; choose one view format.

<a name="boundaries"></a>

## Names and Boundaries

`Counter` is named `counter`; `PostSearch` is named `post-search`. Its default view is `live/{name}`. Override `public override string View => "another/view";`, or [`Render()`](#render), when needed. `[LiveName("package::counter")]` provides an explicit package-qualified identity; duplicate identities fail registration. Open generic components are not registered.

Use a namespace such as `Blog.LiveComponents`, not `Blog.Live`, which would hide the `Live` facade. Keep helper methods private: public methods on your component can be invoked by clients even without a visible button. `Count` in this demo is intentionally browser-editable; `[Locked]` protects `Step` from client writes, not from disclosure.

The [SampleApp counter class](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Live/Counter.cs) and [view](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/resources/views/live/counter.blade.html) show the same pattern with increment/decrement controls.

<a name="render"></a>

## Choose a View with `Render()`

`Render()` decides what a component renders. By default it renders the view named by `View`. Override it to return another view file, or an inline template so a small component fits in one class:

```csharp
public class Counter : LiveComponent
{
    public int Count { get; set; }
    public void Increment() => Count++;

    public override LiveView Render() => Html("""
        <div>
            <span>{{ Count }}</span>
            <button type="button" live:click="Increment">+</button>
        </div>
        """);
}
```

`ViewFile("live.counter")` names a view file in Blade's dot notation, like `@include` and `@extends`: `live.counter` is `live/counter`, `package::live.counter` is `package::live/counter`, and paths such as `/Views/Panel/Live.blade.html` are used as they are.

An inline template is rendered with the [`BladeTemplate` sandbox](blade.md#rendering-templates-from-strings), with the component as its data: write `{{ Count }}` without `Model.`, and use `{!! !!}`, `@if`, `@foreach` with `Loop`, and filters. `live:*` attributes are plain markup, so they work as usual, and `Styles` and the one-root-element rule apply. The sandbox cannot call methods, render child components (`<live:child />`, `Live.Render`), or use Razor helpers such as `@error` or `Route(...)`; for those, use a view file or a single file component. `make:live Counter --inline` creates a class with an inline template.

<a name="single-file"></a>

## Single File Components

A single file component keeps the class and its view in one `.blade.html` file. Run `dotblaze make:live Counter --sfc`, or write `resources/views/live/counter.blade.html`:

```html
@using Blog.Models

@code {
    public int Count { get; set; }
    [Locked] public int Step { get; set; } = 1;

    public void Increment() => Count = checked(Count + Step);
}

<section>
    <p role="status">Count: {{ Model.Count }}</p>
    <button type="button" live:click="Increment">Add {{ Model.Step }}</button>
</section>
```

Render it like any other component: `<live:counter step="2" />`. When the application builds, the `@code` block becomes the class `Blog.LiveComponents.Counter` (the project's root namespace, then `LiveComponents`, then the file name in PascalCase), and the rest of the file becomes its view, with the full Blade and Razor syntax of any other view. Use `Model.` in the markup, as in a view file.

- The file must be directly in `resources/views/live/`, with a kebab-case name such as `user-card.blade.html` (class `UserCard`, component `user-card`). Anywhere else, `@code` fails the build with `BLADE003`.
- `@code { ... }` must come before any markup. Only `@using` lines, an `@inherits` line, and Blade comments may precede it. A view whose markup starts first is an ordinary view.
- `@using` lines apply to both the class and the view. `@inherits` names the component's base class, for example `@inherits LiveComponent<Counter>` for [validation rules](live-essentials-forms.md); it does not change the view's base class.
- The class is `partial`. Do not also create a non-partial `app/Live/Counter.cs`; two classes with the same name do not compile.
- C# errors in the `@code` block are reported at their line in the `.blade.html` file.

<a name="related"></a>

## Related Documentation

- [Installation and runtime variants](live.md#installation)
- [Properties and locked state](live.md#properties)
- [Action security](live.md#action-security)
- [Nesting and keys](live.md#nesting-components)

## SampleApp screenshot

SampleApp counter after Increment. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/counter-dark.png">
  <img src="images/live/counter.png" width="688" alt="SampleApp counter after Increment">
</picture>
