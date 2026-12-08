# Repeatable entry

- [Options and behavior](#options-and-behavior)

Render one set of child entries per item in a list. The state path of each child is relative to that item.

Add this entry to `schema.Components(...)` in the resource’s `Infolist()` method.

```csharp
RepeatableEntry.Make("Milestones").Schema(
        TextEntry.Make("Title").Weight("medium"),
        TextEntry.Make("Date").Date(),
        IconEntry.Make("Done").Boolean()
    ).Columns(3).ColumnSpanFull();
```

<picture class="panel-example">
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/entry-repeatable-dark.png">
  <img src="images/panel/entry-repeatable.png" width="848" alt="Milestones entry rendered by SampleApp">
</picture>

<a name="options-and-behavior"></a>

## Options and behavior

Child entries are rendered for every item of a list property or a JSON array of objects; their names are read
from each item.

```csharp
RepeatableEntry.Make("Comments").Schema(
    TextEntry.Make("Author.Name"), TextEntry.Make("Body").ColumnSpan(2)).Columns(3).Grid(2)
RepeatableEntry.Make("Milestones").Table().Schema(TextEntry.Make("Title"), TextEntry.Make("Date").Date())
RepeatableEntry.Make("Comments").Contained(false)
```

[View SchemaDemoResource.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Schemas/SchemaDemoResource.cs)
