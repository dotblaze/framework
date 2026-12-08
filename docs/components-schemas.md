# Standalone schemas

A schema composes layout and display components outside a panel. Follow [standalone setup](components.md), then declare it in the explicit host method:

```csharp
host.Schema("intro", Schema.Make().Components(
    Callout.Make("Account settings").Info()
        .Description("Update your details below.")));
```

```html
{{ await ComponentViews.Schema(Html, Model, "intro") }}
```

Import `DotBlaze.Schemas.Components` and alias `DotBlaze.Schemas.Schema` as `Schema`.

Existing sections, grids, tabs, wizards and custom component views are shared with Panel rendering. Use a named [form](components-forms.md) for editable fields and validation; use an [infolist](components-infolists.md) for record-bound entries. A display schema does not create persistence or editable state by itself.

Form validation runs on submission. Wizard Next validates the current step on the server before advancing. Its response is scoped to the owning Live instance and named form. Final submit still validates the entire form; step visibility is not an authorization boundary.

Component IDs include the Live instance prefix so tabs and collapsible sections in separate instances do not share browser state. Custom views use logical names, such as `.View("components.notice")`.

[Sample schema and forms](../samples/SampleApp/app/Live/StandaloneComponents.cs).
