# Global search

Search is implemented on resource tables. Panel exposes topbar render hooks for a custom search UI, but has no built-in index that searches across resources.

```csharp
public override Table<Post> Table(Table<Post> table) => table.Columns(
    TextColumn.Make("Title").Searchable(),
    TextColumn.Make("Body").Searchable());
```

Open Posts and enter a word in the table search. Results come from this resource’s query. If your app adds cross-resource search, scope each query to the current user and tenant and check view permission before returning a record. See [render hooks](panel-advanced-render-hooks.md).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="List page: Search, filters, column manager and record actions.">
</picture>
