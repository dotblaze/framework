# Code quality tips

Keep field definitions, table configuration and query scope independently readable. The sample Post resource delegates the first two and keeps ownership in one place.

```csharp
public override Schema Form(Schema schema) => PostForm.Configure(schema);
public override Table<Post> Table(Table<Post> table) => PostsTable.Configure(table);
public override Query<Post> GetQuery() => Post.Where(post => post.UserId == (long)Auth.Id()!);
protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
```

Keep presentation rules in the schema and write permissions in policies. When testing a resource, exercise a valid create, a validation failure and a request for a record belonging to a different user. Repeat the ownership check for bulk and custom actions. See [Panel security](panel-advanced-security.md).
