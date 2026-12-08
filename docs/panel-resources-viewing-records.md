# Viewing records

Register `Page.Route<ViewPost>("/{record}")` under `view`. Define the read-only representation in the resource’s `Infolist()` method.

```csharp
public sealed class ViewPost : ViewRecord<PostResource>;

// In PostResource
public override Schema Infolist(Schema schema) => schema.Components(
    TextEntry.Make("Title").Weight("semibold"),
    TextEntry.Make("Body").ColumnSpanFull(),
    TextEntry.Make("CreatedAt").Label("Created").DateTime());
```

Add `ViewAction.Make()` to the table’s record actions. Panel checks the record’s view policy before rendering it. Use [infolist entries](panel-infolists.md) to format dates, images and structured values.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/view-dark.png">
  <img src="images/panel/view.png" alt="View page: Infolist entries for a read-only record.">
</picture>
