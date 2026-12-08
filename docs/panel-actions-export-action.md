# Export action

- [Define the exporter](#define-the-exporter)

Export the filtered table or a bulk selection as CSV or XLSX. Declare exactly which model properties should appear in the file.

```csharp
table.ToolbarActions(ExportAction.Make().Exporter<PostExporter>().MaxRows(1000));
```

<a name="define-the-exporter"></a>

## Define the exporter

```csharp
public sealed class PostExporter : Exporter<Post>
{
    public override IReadOnlyList<ExportColumn> GetColumns() => [
        ExportColumn.Make("Title"), ExportColumn.Make("Body"),
        ExportColumn.Make("CreatedAt").Label("Created")
    ];
}
```

Import `DotBlaze.Actions.Exports`. The reader chooses columns and format in the export dialog. Panel applies the active search, filters, query scope and record view policy. Use `ExportBulkAction` for a selection or `.Queued(...)` for a worker-backed transfer. See [transfer limits](panel.md#import-and-export).

[View PostExporter.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Exports/PostExporter.cs)
