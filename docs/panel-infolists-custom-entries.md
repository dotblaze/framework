# Custom entries

- [Implementation](#implementation)

Supply a Blade view to control how a value appears on the record page.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
ProgressEntry.Make("Price").Label("Budget used").Maximum(1000);
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-progress-dark.png">
  <img src="images/panel/entry-progress.png" width="260" alt="Price entry rendered by SampleApp">
</picture>

<a name="implementation"></a>

## Implementation

Subclass `Entry<TSelf>` and give it a view. `SchemaViews.EntryStart/EntryEnd` render the label, hint, tooltip and
helper text like the built-in entries.

```csharp
public sealed class ProgressEntry : Entry<ProgressEntry>
{
    ProgressEntry(string name) : base(name) { this.View("panel.progress-entry"); }
    public static ProgressEntry Make(string name) => new(name);
}
```

```html
@model DotBlaze.Panel.ComponentView
@csharp var entry = (ProgressEntry)Model.Component; var value = entry.State(Model.Schema.Record!); @endcsharp
{{ DotBlaze.Panel.SchemaViews.EntryStart(Model, "progress") }}
<progress max="100" value="{{ value }}"></progress>
{{ DotBlaze.Panel.SchemaViews.EntryEnd(Model) }}
```

Without a view, a custom entry renders like the default `Entry` view (label and formatted value).

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
