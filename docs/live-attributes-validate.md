# Validation Rules

**DotBlaze does not implement a `[Validate]` Live attribute.** Derive from `LiveComponent<TSelf>`, then either override `Rules(RuleSet<TSelf>)` and call `Validate()` or `ValidateOnly(property)`, or pass the rules inline: `Validate(r => ...)` or `ValidateOnly(property, r => ...)`.

- [Validate an Action](#validate-an-action)
- [Inline Rules](#inline-rules)
- [Validate on Update](#validate-on-update)
- [Error State and Limits](#error-state-and-limits)
- [Related Documentation](#related-documentation)

<a name="validate-an-action"></a>
## Validate an Action

```csharp
public class TitleEditor : LiveComponent<TitleEditor>
{
    public string Title { get; set; } = "";
    public bool Saved { get; set; }

    public override void Rules(RuleSet<TitleEditor> r) =>
        r.Field(x => x.Title).NotEmpty().MaximumLength(255);

    public async Task Save()
    {
        await Validate();
        Saved = true;
    }
}
```

This example only sets a success flag. In a real editor, authorize the target record and persist it after validation, before setting success.

```html
@model TitleEditor
<form live:submit="Save">
    <label>Title <input live:model.blur="Title" aria-describedby="title-error" /></label>
    <p id="title-error" role="status">{{ Model.Error("Title") }}</p>
    <button type="submit">Save</button>
    <p live:show="Saved" live:cloak>Saved.</p>
</form>
```

Use instance-unique IDs if this form can appear multiple times on one page.

<a name="inline-rules"></a>
## Inline Rules

The same component without a `Rules` override:

```csharp
public class TitleEditor : LiveComponent<TitleEditor>
{
    public string Title { get; set; } = "";
    public bool Saved { get; set; }

    public async Task Save()
    {
        await Validate(r => r.Field(x => x.Title).NotEmpty().MaximumLength(255));
        Saved = true;
    }

    public Task UpdatedTitle() => ValidateOnly(nameof(Title), r => r.Field(x => x.Title).MaximumLength(255));
}
```

Inline rules replace `Rules` for that call. Error handling is the same as with `Rules`.

<a name="validate-on-update"></a>
## Validate on Update

Add a named update hook:

```csharp
public Task UpdatedTitle() => ValidateOnly(nameof(Title));
```

`live:model.blur` sends an update when the field loses focus; `.live` sends while typing, and plain `live:model` waits for another request. `ValidateOnly` clears and replaces errors for the selected property while retaining other fields' errors.

<a name="error-state-and-limits"></a>
## Error State and Limits

`Validate()` clears the previous error bag, validates all rules, adds failures, and throws `LiveValidationException` when invalid. The Live pipeline catches that exception, stops the action/call sequence, and renders errors. Do not catch and ignore it before a write.

Use `Error`, `HasError`, `HasErrors`, `Errors`, `AddError`, and `ResetErrors` to display or manage errors. The bag is kept in the snapshot between requests. A failed property conversion also adds a field error, but business rules still need explicit validation.

Declaring rules alone does not validate every assignment. Direct server assignments do not call browser-update hooks. Validate the complete operation inside the action even when individual fields were validated earlier. Rules do not authorize access, and client-side input constraints are only usability aids.

<a name="related-documentation"></a>
## Related Documentation

[Forms and validation](live.md#forms-and-validation) · [Real-time validation](live.md#real-time-validation) · [Action security](live.md#action-security) · [Validation rules](validation.md)

## SampleApp screenshot

SampleApp PostForm showing server validation errors. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/validation-dark.png">
  <img src="images/live/validation.png" width="720" alt="SampleApp PostForm showing server validation errors">
</picture>
