# Roles, permissions and activity history

- [Try the editorial workspace](#editorial)
- [Permissions without Panel](#permissions)
- [Activity without Panel](#activity)
- [Panel plugins](#plugins)
- [Deployment and verification](#verification)

The two domain packages depend on DotBlaze. Each Panel plugin adds Panel and its corresponding domain package. The package names below refer to this source tree. Use matching builds from a local feed until you have verified a published release.

<a name="editorial"></a>

## Try the editorial workspace

From [SampleApp](../samples/SampleApp), use a fresh local SQLite database. Run `dotnet run -- migrate` and start the application with `dotnet run`. Register and verify three users. In a second terminal in the same directory, pass their actual numeric IDs in the order administrator, author, reviewer. For example, with IDs 1, 2 and 3 run the following once.

```shell
dotnet run --no-build -- editorial:setup News 1 2 3
```

The command creates a team and a post titled **Shared headline**. Open the printed URL as the administrator. With the first team this is `/editorial/1/roles`.

1. Choose the author's email, select **editor**, review the change and confirm. The author can now find the post with Ctrl/Cmd+K, open it and edit its title. Try `/editorial/1/posts/1/edit` if the first post has ID 1.
2. Open the same record as the reviewer at `/editorial/1/posts/1`. Filter **Activity history** by action `updated`. The previous and new titles are shown. The author's view omits the history.
3. Leave the author's edit tab open. As administrator remove the editor role and confirm. A new save from the old tab is forbidden. A second run of the setup command creates another team with independent grants.
4. To try role creation, enter a unique lowercase name, choose permissions and review. Selecting an unassigned role also offers deletion. The manager rejects removal of the last active administrator.

The [team fixture](../samples/SampleApp/app/Editorial/EditorialTeam.cs) fixes membership to three existing accounts. Role changes affect their abilities within the team. The existing personal workspace still uses the current user as tenant.

<a name="permissions"></a>

## Permissions without Panel

Reference [DotBlaze.Permission](../src/DotBlaze.Permission), then migrate. Package discovery creates the scope, role, grant and assignment tables. Define the catalog of valid codes in application code. A role can grant only codes in that catalog. Keep scope, role and identity strings stable across deployments.

This method-body example uses an application scope and a single eligible account. In an application replace the callback with a current membership lookup. Only trusted bootstrap code or an authorized administrator should invoke the mutators.

```csharp
var subject = DotBlaze.Permission.Permissions.Identity("user", 42L);
var permissions = new DotBlaze.Permission.Permissions(
    "application", ["reports.view"], key => Task.FromResult(key == subject));
var directory = await permissions.Read();
await permissions.SetRole("reader", ["reports.view"], directory.Revision);
directory = await permissions.Read();
await permissions.AssignRole(subject, "reader", directory.Revision);
var allowed = await permissions.HasPermission(subject, "reports.view");
```

The result is true. Numeric 42, the string "42" and a GUID use distinct encodings. An alias identifies the principal type. Use `Identity("team", team.Id)` for a tenant scope and resolve membership independently. Never fall back to the application scope when a required tenant is missing.

Each successful mutation advances a scope-wide revision. Send the revision the operator reviewed. On `StaleRolesException`, reload the directory and repeat the review. `SyncRoles` replaces one subject's roles in this scope, `RevokeRole` removes one assignment and `DeleteRole` requires no assignments. The read-only GET cache is scoped to the request. Checks inside transactions and on writes read current grants. Change roles through the service to invalidate cached decisions.

Register named abilities with asynchronous `Gate.Define`. For record actions also check tenant and ownership in the policy. The [editorial policy and provider](../samples/SampleApp/app/Editorial/EditorialPanel.cs) demonstrate both. The standalone mutators enforce catalog, membership and revision rules. The calling application owns operator authorization, administrator continuity and audit requirements.

<a name="activity"></a>

## Activity without Panel

Reference [DotBlaze.ActivityLog](../src/DotBlaze.ActivityLog), then migrate. Use an explicit actor, subject and normalized scope. The following method-body example records a manual action and reads it back.

```csharp
var log = new DotBlaze.ActivityLog.Activity("application", "system");
await DotBlaze.DB.Transaction(async () =>
{
    // Make the corresponding business change on the same connection here.
    await log.Record("report", "42", "published",
        new Dictionary<string, DotBlaze.ActivityLog.Change>
        {
            ["Status"] = new("draft", "published")
        });
});
var history = await DotBlaze.ActivityLog.Activity.History("application", "report", "42");
```

The newest entry comes first, ordered by UTC time and ID. An optional correlation ID links related writes. Use normalized lowercase identifiers. Scope, type and record key allow at most 192, 60 and 128 characters respectively. Use distinct stable aliases across model types.

To audit model events, register `Activity.Observe<T>` once in provider boot. Supply the subject type, a key selector, a resolver returning an Activity for each write, and an explicit list of scalar property names. The example provider selects only Title. Register only properties safe to disclose. Hidden and common credential fields are excluded, and values are limited to 1,024 characters. Avoid credentials in actor names, action names, keys and free-form values.

Use an enclosing `DB.Transaction` on the default connection. Let failures propagate out of the transaction so both writes roll back. Observed creates, updates, deletes and restores require this boundary. Quiet saves, suppressed events, bulk updates and raw SQL bypass model listeners. Record those operations explicitly. A job should supply its own actor and scope. Keep the audit table out of its own event stream.

Retention is manual. Preview entries before midnight UTC on the given date. Applying deletes one bounded batch. Repeat after checking the remaining count.

```shell
dotblaze activity:prune application 2026-01-01
dotblaze activity:prune application 2026-01-01 --batch=100 --apply
```

<a name="plugins"></a>

## Panel plugins

Register either plugin through [Panel.Plugin](panel-advanced-modular-architecture-ddd.md). The [working provider](../samples/SampleApp/app/Editorial/EditorialPanel.cs) connects both.

- `DotBlaze.Panel.Permission.RoleManager` adds the roles page. Its resolver must return the scoped store, the authenticated operator key and the current eligible member directory. Use the same membership rules for both sources. Register all four abilities in `RoleManager.Abilities`. The operator needs `roles.view` to open the page, both `roles.manage` and `roles.grant` to edit definitions, and `roles.assign` for assignments. The operator must hold the affected permissions. The supplied audit callback runs inside the same transaction. Configure it to persist the change or throw.
- `DotBlaze.Panel.ActivityLog.Timeline` adds a section to authorized resource detail pages. Its callback must check history access independently and return null on denial. Supply a scoped subject and the field names this viewer can see. The section groups entries by UTC date, shows 20 per page and accepts actor and action filters.
- [Global search](panel-resources-global-search.md) runs independently of both plugins.

<a name="verification"></a>

## Deployment and verification

Apply additive migrations before enabling the plugins. Bootstrap the first administrator with all four management permissions. Verify tenant membership, a rejected write and a successful write before rollout. To disable the UI, remove the plugin registrations and keep the policy checks. Preserve audit data when rolling back application code. Migration rollback drops package tables.

See the [HTTP and Live tests](../tests/SampleApp.Tests/EditorialTest.cs), [search fixture](../tests/SampleApp.Tests/GlobalSearchTest.cs) and [Chromium scenario](../tests/Browser/panel.editorial.e2e.js). The browser test requires an isolated Testing server, its absolute SQLite database path and the same server log used for test email verification.
