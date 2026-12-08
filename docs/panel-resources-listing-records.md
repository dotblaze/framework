# Listing records

- [Scope the list](#scope-the-list)

Register the `index` page in `GetPages()`. Configure the columns, search and row actions in the resource’s `Table()` method.

```csharp
public sealed class ListPosts : ListRecords<PostResource>;

// In PostResource
public override Table<Post> Table(Table<Post> table) => table
    .Columns(TextColumn.Make("Title").Searchable().Sortable(),
             TextColumn.Make("CreatedAt").DateTime().Sortable())
    .RecordActions(ViewAction.Make(), EditAction.Make())
    .Paginated(25);
```

<a name="scope-the-list"></a>

## Scope the list

```csharp
public override Query<Post> GetQuery() => Post.Where(post => post.UserId == (long)Auth.Id()!);
```

The same query supplies list results and record lookups. To let readers narrow the list, add [filters](panel-tables-filters-overview.md).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="List page: Search, filters, column manager and record actions.">
</picture>
