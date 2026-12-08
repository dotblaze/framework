# Creating records

Register a `CreateRecord` page under the `create` key. The list header offers a create action to users with create permission.

```csharp
public sealed class CreatePost : CreateRecord<PostResource>;

// In PostResource
public override Schema Form(Schema schema) => schema.Components(
    TextInput.Make("Title").Required().MaxLength(255),
    Textarea.Make("Body").Required().Rows(8));

protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
```

Open `/admin/posts/create`, enter a title and body, then choose **Create record**. A required field left blank shows a validation error. Assign the owner in `NewModel()` so it comes from the signed-in user.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/create-dark.png">
  <img src="images/panel/create.png" alt="Create page: A form in sections with a sticky action bar.">
</picture>
