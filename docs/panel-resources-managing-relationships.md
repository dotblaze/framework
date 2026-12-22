# Managing relationships

Use a relation manager when editors need a table of children on an owner’s view or edit page.

Create a manager under the resource's `RelationManagers` directory and return its type from `GetRelations()`. Managers appear on edit/view pages and use the same `Form(Schema)` and `Table(Table<T>)` builders as resources.

```csharp
public sealed class PostsRelationManager : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Schema Form(Schema schema) => schema.Components(
        TextInput.Make("Title").Required(), Textarea.Make("Body").Required());
    public override Table<Post> Table(Table<Post> table) => table
        .Columns(TextColumn.Make("Title").Searchable().Sortable());
}

// On the owner resource:
public override IReadOnlyList<Type> GetRelations() => [typeof(PostsRelationManager)];
```

Import `DotBlaze.Panel.Resources.RelationManagers`. Has-many managers apply the owner's foreign key to every query and save, including forged input. Many-to-many managers use mapped EF skip navigations and the core pivot API. Creating a related record creates its association in the same transaction. Parent access, parent update permission for writes, and child policies are checked on every request. (A manager with a `RelatedResource` needs only view permission on the parent record, also for writes, and otherwise uses the related resource's policies; see [nested resources](panel-resources-nested-resources.md#authorization-and-ownership).) Manager types and owner identity are locked in Live snapshots. Managers are excluded from `DiscoverResources()` so they do not become standalone, unscoped routes.

For many-to-many attach/detach, override `CanAttachRecords => true`, `RecordTitleAttribute`, and `GetAttachableQuery()`. The default candidate query is empty: explicitly restrict it to records the owner may associate. `CanAttach` and `CanDetach` default to the related record's update policy. Candidate selection is searchable and returns at most 50 choices. A forged candidate ID is checked against the same query again. Detach removes the pivot, preserving the related model. See the sample `TagsRelationManager` for a complete implementation.
