# Global search

Enable `.GlobalSearch()` on a panel and opt in each searchable resource. Ctrl/Cmd+K opens the topbar dialog. Enter 2–100 characters, use the arrow keys to select a record and press Enter to follow the link. Escape returns focus to the opener.

The following excerpt belongs in a `Resource<Post>` with a view or edit page. See the [sample resource](../samples/SampleApp/app/Panel/Resources/Posts/PostResource.cs) and [panel provider](../samples/SampleApp/app/Providers/Panel/AdminPanelProvider.cs).

```csharp
protected override System.Linq.Expressions.Expression<Func<Post, bool>> GlobalSearch(string term) =>
    p => p.Title.Contains(term);
protected override string GlobalSearchTitle(Post post) => post.Title;
```

Panel applies this predicate to the scoped resource query. It checks resource access and each candidate's view permission. Edit-only destinations also require update permission. Choose searchable fields and titles suitable for every authorized reader. Nested resources are excluded. The query checks at most 25 candidates per resource and returns up to five allowed hits per resource, with 20 total. It can return fewer if policy filters exclude candidates. No external index is required. Existing [render hooks](panel-advanced-render-hooks.md) remain available.

Table search is configured separately.

```csharp
public override Table<Post> Table(Table<Post> table) => table.Columns(
    TextColumn.Make("Title").Searchable(),
    TextColumn.Make("Body").Searchable());
```

Open Posts and enter a word in the table search. Results come from this resource’s query.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="List page: Search, filters, column manager and record actions.">
</picture>
