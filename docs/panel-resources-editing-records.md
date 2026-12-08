# Editing records

The `edit` registration accepts a record key. Panel resolves it through the scoped query, checks update permission and fills the resource form.

```csharp
public sealed class EditPost : EditRecord<PostResource>
{
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
        [ViewAction.Make(), DeleteAction.Make()];
}
```

Register `Page.Route<EditPost>("/{record}/edit")` under `edit`. Open the row’s Edit action, change a field, and save. `BeforeSave` runs before validation. `AfterSave` runs inside the save transaction. See [form validation](panel-forms-validation.md) for rules shared with the create page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/edit-dark.png">
  <img src="images/panel/edit.png" alt="Edit page: The same schema filled with the record.">
</picture>
