# Security

- [Actions and Live](#actions-and-live)

Grant panel access, scope the resource query and authorize the operation on the selected record. These checks protect different boundaries.

```csharp
public override Query<Post> GetQuery() => Post.Where(post => post.UserId == (long)Auth.Id()!);
protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
```

Resources use model policies for `viewAny`, `create`, `view`, `update`, and `delete`. Missing policy abilities deny access. Override `GetQuery()` to restrict records, and `NewModel()` to set trusted values such as the authenticated owner. The same scoped query is used for lists, reads, writes, custom actions, and bulk deletion. Hiding a column or action is not a replacement for authorization.

The model must have a single primary key. Keys are resolved through EF metadata; `long`, `Guid`, and other supported scalar keys do not require an explicit key expression. Composite keys are unsupported.

Only declared, visible, enabled fields are assigned. Disabled fields use server-owned state when evaluating conditions; forged disabled values are ignored on HTTP writes and rejected by individual Live updates. Scalar conversion uses the model property type and invariant culture; empty nullable fields become null. Invalid conversion or validation leaves the record unsaved. `.Rule(...)` adds a field validator. Declaring an editable field grants assignment permission independently of `[Fillable]`; never expose privileged model properties accidentally.

<a name="actions-and-live"></a>

## Actions and Live

`.Live()` re-renders on field changes. `.AfterStateUpdated((data, value) => ...)` can update another form value; `.Visible(data => ...)` controls conditional fields/sections. Requests carry signed Live snapshots. Panel, page, record identity, pending action and confirmed bulk selection are locked; panel access and record policies are checked again on actions. Live components in packages can declare a stable identity with `[LiveName("package::component-name")]`.

Built-in edit/view actions navigate to their registered pages. Delete opens a native dialog with focus containment, Escape/cancel support and explicit confirmation. Custom actions can declare `.Schema(...)`, `.RequiresConfirmation()`, `.Authorize(...)`, and `.Handle(...)`; unspecified custom authorization denies access. All custom action values are validated and only declared fields reach the handler. Bulk delete supports up to 100 distinct selected records and authorizes all of them before deletion, inside a transaction.

CRUD forms and delete confirmation pages also work through normal HTTP requests. Live-only conveniences such as modal custom actions and bulk selection require JavaScript. CSS, the small dialog script, compiled Blade views and the Live component ship with the package; no app-side Tailwind scan or Node build is required.

Use [required MFA](panel-users-multi-factor-authentication.md) for an additional sign-in check, and [multi-tenancy](panel-users-multi-tenancy.md) for team isolation.
