# Standalone tables

Follow [standalone setup](components.md), then register an existing `Table<T>` with an explicit query scope, record key and read authorization:

```csharp
host.Table("posts", Table<Post>.Make()
    .Columns(TextColumn.Make("Title").Searchable().Sortable())
    .DefaultSort("Title").Paginated(10),
    () => Post.Where(p => p.UserId == (long)Auth.Id()!),
    post => post.Id.ToString(),
    post => Gate.Allows("view", post),
    authorizeUpdate: post => Gate.Allows("update", post));
```

```html
{{ await ComponentViews.Table(Html, Model, "posts") }}
{{ await ComponentViews.Modals(Html, Model) }}
```

Use `DotBlaze.Tables` and `DotBlaze.Tables.Columns`. Names distinguish state under `Components.Tables.posts`.

## Supported interactions

- Global search, declared sorting and default sort.
- Pagination and declared page-size options.
- Select and simple filters using the existing filter query validation.
- Existing column formatting and custom column views.
- Record/header actions, confirmation/modal forms and selected-record bulk handlers.
- Editable columns, with explicit `authorizeUpdate`; no update permission is inferred from read permission.

Queries must be scoped to the records the current user can read. Record action/update lookup repeats that declared scope; the key callback must return the model primary key for database-backed tables. Custom `Records(...)` sources use their explicit record keys. Provide a deterministic default sort for pagination.

The query scope and action authorization are independent: configure both. Editable cells use existing normalization, rules and conversion and run before/after callbacks only after authorization. Prefer `UpdateStateUsing` when saving needs application-specific transaction behavior.

## Boundaries

This standalone renderer is not the full Resource list-page shell. Relation managers, grouped/content-layout tables, summaries, deferred/filter-builder UI, resource page navigation and queued import/export workflows remain Panel features. Configure standalone tables with the supported options; do not assume a configuration option unsupported by the renderer adds its UI automatically.

[Sample table with authorized rename action](../samples/SampleApp/app/Live/StandaloneComponents.cs).
