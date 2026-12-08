# Live Components

- [What a component owns](#overview)
- [Create a working counter](#counter)
- [Render and configure instances](#rendering)
- [Names and boundaries](#boundaries)
- [Related documentation](#related)

<a name="overview"></a>

## What a Component Owns

A Live component combines a C# class with a Blade or Razor view. Public writable properties hold state; public methods handle browser actions. Updates travel over HTTP and patch the component's DOM rather than reloading the page. Each component has its own signed snapshot. The signature prevents tampering with the snapshot; it does not make public state secret or make user-submitted changes trustworthy.

Live is included in `DotBlaze`. In the application's layout, include `@Live.Scripts()` in Razor, or `{{ Live.Scripts() }}` in Blade, once inside `<head>`. This loads the runtime, Alpine, and the CSRF metadata. The application template already does this. Do not load a second Alpine copy.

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

The template's `_ViewImports.cshtml` enables component tags with `@addTagHelper *, DotBlaze`.

```html
<live:counter step="2" key="first" />
<live:counter step="5" key="second" />
```

Tag attributes are strings converted to property types. A hyphenated attribute such as `step-size` maps to `StepSize`. `key`, `lazy`, and `live:model` are rendering options rather than ordinary property parameters. Values are assigned before `Mount()`.

Use the facade for object parameters or dynamic selection. In a Razor view:

```html
@(await Live.Render<Blog.LiveComponents.Counter>(new { Count = 10, Step = 2 }, key: "counter"))
@(await Live.Render("counter", new { Step = 3 }))
```

In Blade, the equivalent generic expression is `{{ await Live.Render<Blog.LiveComponents.Counter>() }}`. Do not create both a Blade and a Razor view for the same example; choose one view format.

<a name="boundaries"></a>

## Names and Boundaries

`Counter` is named `counter`; `PostSearch` is named `post-search`. Its default view is `live/{name}`. Override `public override string View => "another/view";` when needed. `[LiveName("package::counter")]` provides an explicit package-qualified identity; duplicate identities fail registration. Open generic components are not registered.

Use a namespace such as `Blog.LiveComponents`, not `Blog.Live`, which would hide the `Live` facade. Keep helper methods private: public methods on your component can be invoked by clients even without a visible button. `Count` in this demo is intentionally browser-editable; `[Locked]` protects `Step` from client writes, not from disclosure.

The [SampleApp counter class](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Live/Counter.cs) and [view](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/resources/views/live/counter.blade.html) show the same pattern with increment/decrement controls.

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
