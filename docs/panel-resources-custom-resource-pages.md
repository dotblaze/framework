# Custom resource pages

Customize a registered CRUD page by subclassing its page type. For example, give the edit and view pages different header actions.

```csharp
public sealed class EditPost : EditRecord<PostResource>
{
    public override IReadOnlyList<Action> GetHeaderActions() => [ViewAction.Make(), ReplicateAction.Make(), DeleteAction.Make()];
}
public sealed class ViewPost : ViewRecord<PostResource>
{
    public override IReadOnlyList<Action> GetHeaderActions() => [EditAction.Make(), ActionGroup.Make(DeleteAction.Make())];
}
```

On edit and view pages header actions run on the page's record; deleting it returns to the list. List pages default to
`CreateAction`, edit pages to `DeleteAction`. Import and export actions placed in the table toolbar also show in the header.

Use the page classes in the resource’s `GetPages()` registrations. Register additional screens through [custom panel pages](panel-navigation-custom-pages.md).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/edit-dark.png">
  <img src="images/panel/edit.png" alt="Edit page: The same schema filled with the record.">
</picture>
