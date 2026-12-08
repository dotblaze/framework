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
- Select/multiple/ternary/custom-schema/query-builder filters with validated state and deferred Apply/Reset.
- Per-column search, column visibility, grouping, summaries, and responsive Split/Stack/Panel card layouts.
- Existing column formatting and custom column views.
- Record/header actions, confirmation/modal forms and selected-record bulk handlers.
- Editable columns, with explicit `authorizeUpdate`; no update permission is inferred from read permission.

Queries must be scoped to the records the current user can read. Record action/update lookup repeats that declared scope; the key callback must return the model primary key for database-backed tables. Custom `Records(...)` sources use their explicit record keys. Provide a deterministic default sort for pagination.

The query scope and action authorization are independent: configure both. Editable cells use existing normalization, rules and conversion and run before/after callbacks only after authorization. Prefer `UpdateStateUsing` when saving needs application-specific transaction behavior.

## Boundaries

A standalone table does not register resource pages or relation-manager routes. Supply explicit authorized application handlers for persistence and import/export jobs. The reusable table query pipeline, grouping, summaries, column renderers and filters are shared with Panel.

Deferred filters use draft state until Apply; browser input cannot overwrite the server-applied filter snapshot. Query-builder constraints/operators and all selected record IDs are validated server-side.

[Sample table with authorized rename action](../samples/SampleApp/app/Live/StandaloneComponents.cs).

[Advanced sample](../samples/SampleApp/app/Live/StandaloneAdvanced.cs) demonstrates grouped summaries, multiple/query-builder filters, editable columns and card layout.
