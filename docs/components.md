# Standalone components

Use Actions, Forms, Infolists, Tables, Widgets and Schemas inside an ordinary `LiveComponent` or `LiveComponent<T>`, outside the admin panel.

## Installation and layout

Reference `DotBlaze.Panel`: it currently ships the shared renderer and component assets as well as the admin integration. You do **not** need a `PanelProvider`, `Resource`, admin route or panel layout. The lower-level definition packages do not ship these renderers by themselves.

```sh
dotnet add package DotBlaze.Panel
```

In your ordinary Blade layout, load these once:

```html
<head>
    {{ DotBlaze.Components.ComponentAssets.Styles() }}
    {{ Live.Scripts() }}
    {{ DotBlaze.UI.UI.Scripts() }}
    {{ DotBlaze.Components.ComponentAssets.Scripts() }}
</head>
```

Keep your existing Live/UI tags instead of adding duplicates. UI assets must be published through the normal [UI installation](ui.md). Component assets are served from `/_components/components.css` and `/_components/components.js`, independently of admin routes. The scripts reuse the existing UI runtime; they do not load a second Alpine instance.

Wrap each component view in `.db-components`. Styles use native CSS `@scope`, requiring a browser that supports it, and do not change the surrounding page layout. `.dark` on an ancestor enables the dark palette. Each component must still have one root element.

## Declare components

Implement `IHasComponents` and its declaration method **explicitly**. Ordinary public Live methods are browser-callable; explicit implementation keeps declarations out of the action list.

```csharp
using DotBlaze;
using DotBlaze.Components;
using DotBlaze.Forms.Components;
using Schema = DotBlaze.Schemas.Schema;

public class ContactForm : LiveComponent<ContactForm>, IHasComponents
{
    public ComponentState Components { get; set; } = new();
    [Locked] public string Status { get; set; } = "";

    void IHasComponents.DefineComponents(ComponentHost host) =>
        host.Form("contact", Schema.Make().Components(
            TextInput.Make("Name").Required().MaxLength(100)));

    public async Task Save()
    {
        var data = await ComponentHost.For(this).GetState("contact");
        // Authorize and persist explicitly in a real application.
        Status = "Validated " + data["Name"];
    }
}
```

`resources/views/live/contact-form.blade.html`:

```html
@model ContactForm
@using DotBlaze.Components
<div class="db-components">
    <form live:submit="Save">
        {{ await ComponentViews.Form(Html, Model, "contact") }}
        <button type="submit" class="fi-btn fi-btn-primary">Save</button>
    </form>
    <p role="status">{{ Model.Status }}</p>
    {{ await ComponentViews.Modals(Html, Model) }}
</div>
```

Render it with `{{ await Live.Render<ContactForm>() }}`. Protect application routes using the usual authentication/verification middleware. Existing persistent Live middleware, signed snapshots, CSRF and locked properties still apply.

Definitions and callbacks are recreated per request, not serialized. `ComponentState` contains named state for each instance. Do not remove `[Locked]` from server-owned record identity or assume that hiding a button authorizes its handler.

## Guides

- [Actions](components-actions.md): authorized triggers and confirmation/form modals.
- [Forms](components-forms.md): fill, validation, state, uploads and repeaters.
- [Infolists](components-infolists.md): read-only record displays.
- [Tables](components-tables.md): scoped queries, search, sorting, filters and actions.
- [Widgets](components-widgets.md): stats, charts, polling and lazy loading.
- [Schemas](components-schemas.md): shared layout and display components.

## Runnable example

Sign in to SampleApp and open `/components` (the **Components** navigation link). This is outside `/admin` and uses the ordinary application layout.

- [Main Live component](../samples/SampleApp/app/Live/StandaloneComponents.cs) and [Blade view](../samples/SampleApp/resources/views/live/standalone-components.blade.html).
- [Independent notes component](../samples/SampleApp/app/Live/StandaloneNotes.cs) and [view](../samples/SampleApp/resources/views/live/standalone-notes.blade.html): toggle, repeater, validation, two instances including a lazy instance.
- [Advanced component](../samples/SampleApp/app/Live/StandaloneAdvanced.cs) and [view](../samples/SampleApp/resources/views/live/standalone-advanced.blade.html): server-validated wizard, modal uploads/checklist, grouped table with summaries and deferred filters, editable columns, cards.
- [Host page](../samples/SampleApp/resources/views/home/Components.blade.html).

These are builder-driven components, not the hand-authored `<x-ui.*>` form kit. Custom templates use logical Blade names such as `components.summary` or `components/summary`.
