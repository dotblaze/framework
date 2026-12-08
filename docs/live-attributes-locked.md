# Locked Properties

`[Locked]` is a supported DotBlaze property attribute. It prevents browser-originated writes to a state property while still allowing your C# code to assign it.

- [Lock a Record Identity](#lock-a-record-identity)
- [Nested State and Models](#nested-state-and-models)
- [Security Boundaries](#security-boundaries)
- [Related Documentation](#related-documentation)

<a name="lock-a-record-identity"></a>
## Lock a Record Identity

```csharp
public class DeletePost : LiveComponent
{
    [Locked] public long PostId { get; set; }

    public async Task Delete()
    {
        var post = await Post.FindOrFail(PostId);
        await Gate.Authorize("delete", post);
        await post.Delete();
        Redirect("/posts");
    }
}
```

```html
{{ await Live.Render<DeletePost>(new { PostId = Model.Id }) }}
```

The server sets the initial value. A browser update through `live:model`, `$set`, or manually constructed update JSON is refused with `403`. Server assignments remain possible; locking does not make the property immutable in C#.

<a name="nested-state-and-models"></a>
## Nested State and Models

```csharp
public sealed class EditData
{
    [Locked] public long OwnerId { get; set; }
    public string Title { get; set; } = "";
}

public EditData Form { get; set; } = new();
```

`Form.Title` can be bound, but browser changes to `Form.OwnerId` are refused. Replacing a containing object does not bypass its protected nested fields. Components holding model references, including supported model collections, receive automatic locking so browser updates cannot swap model identities.

A locked property cannot also be URL-bound or serve as the component's modelable input. Use an editable DTO field for user input and a separate locked identity for the record being edited.

<a name="security-boundaries"></a>
## Security Boundaries

Locked values remain in readable snapshot state. `[Locked]` is not encryption, authorization, or validation. Never store a secret in a public property merely because it is locked.

Authorizing in `Mount()` alone is insufficient: permissions and record ownership can change between requests. Fetch and authorize the record in every action that operates on it. Action arguments are separate untrusted input; a locked `PostId` does not protect an unrelated `Delete(long id)` argument.

<a name="related-documentation"></a>
## Related Documentation

[Locked properties](live.md#locked-properties) · [Action security](live.md#action-security) · [Nested binding](live.md#data-binding) · [Security guide](live-advanced-security.md)
