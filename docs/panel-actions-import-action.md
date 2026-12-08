# Import action

- [Define the importer](#define-the-importer)

Import records from a CSV file using a column mapping that the reader can review before submitting.

```csharp
table.ToolbarActions(ImportAction.Make().Importer<PostImporter>().MaxRows(1000));
```

<a name="define-the-importer"></a>

## Define the importer

```csharp
public sealed class PostImporter : Importer<Post>
{
    public override IReadOnlyList<ImportColumn> GetColumns() => [
        ImportColumn.Make("Title").RequiredMapping(),
        ImportColumn.Make("Body").RequiredMapping()
    ];
    public override Task<Post?> ResolveRecord(Query<Post> query,
        IReadOnlyDictionary<string, string> data) =>
        query.Where(p => p.Title == data["Title"]).First();
}
```

Import `DotBlaze.Actions.Imports`. Map CSV headings to the declared columns. Returning null from `ResolveRecord` creates a new row. Existing records must pass the scoped query and update policy. Each row runs validation in its own transaction. Download the failed-row CSV to correct errors and retry those rows. See [queued transfers and storage](panel.md#import-and-export).

[View PostImporter.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Imports/PostImporter.cs)
